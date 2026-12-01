# Despliegue — Incremento 6 (Incapacidades CCSS/INS)

Runbook para llevar el Incremento 6 a QA/producción. Complementa
[`despliegue-inc5.md`](despliegue-inc5.md).

## 1. Migración de base de datos

Inc 6 agrega **una** migración: `20261130210445_Incapacidades`.

- Crea **2 tablas** nuevas (por institución, con RLS y GRANT para `gente360_app`):
  `tipo_incapacidad` y `incapacidad`.
- Siembra los permisos **`incapacidades.configurar`** y **`incapacidades.registrar`**
  (`INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`).
- **Relaja un CHECK de una tabla compartida:** `periodo_no_computable` tenía un CHECK que
  limitaba `tipo` a `'licencia_sin_goce'`; la migración lo recrea como
  `tipo IN ('licencia_sin_goce','incapacidad')` para poder materializar los periodos de las
  incapacidades que no cuentan para antigüedad. El cálculo de antigüedad
  (`CalculadoraAntiguedad`) cuenta cualquier periodo sin importar el `tipo`, así que no hay
  cambio de comportamiento para las licencias sin goce ya existentes.
- **Reutiliza** `periodo_no_computable` (el descuento de antigüedad).

> **`Down()` es destructivo por diseño:** para restaurar el CHECK estricto, revierte primero
> borrando las filas `periodo_no_computable` con `tipo='incapacidad'` (derivadas de las
> incapacidades que también se eliminan). Es el camino correcto para un rollback; en
> producción, un rollback de esta migración borra esos periodos.

Aplicarla con el rol administrador, desde `backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

Aplicar antes las migraciones pendientes de Inc 1.1/1.2/2/3/4/5 si el ambiente venía atrás.

## 2. Otorgar los permisos

Dos permisos nuevos (SQL idempotente de
[`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql),
ajustando el bloque `IN`):

- **`incapacidades.configurar`** — administra el catálogo de **tipos de incapacidad**
  (emisora CCSS/INS, % de subsidio informativo, días de complemento informativos, si cuenta
  para antigüedad). Gatea los tres verbos de `/incapacidades/config/tipos` (el GET también).
  Dé este permiso al rol de RH que parametriza.
- **`incapacidades.registrar`** — **registrar, anular y consultar** incapacidades, acotado por
  **población** (`AlcancePoblacion`; alcance total con `personas.ver.todas`). También habilita
  el `GET /incapacidades/tipos` (tipos activos para el formulario de registro). La **pestaña
  Incapacidades** del expediente solo se muestra a quien tiene este permiso (el diagnóstico es
  dato sensible de salud; por eso la lectura NO se abre a `personas.ver`).

> Falla cerrado: sin `incapacidades.registrar` y sin población, el listado y las acciones dan
> 403/404.

## 3. Datos a sembrar (producción)

Con un usuario `incapacidades.configurar`, crear los **tipos** de la institución (pantalla
**Config. incapacidades**). Para cada tipo: nombre, código, **emisora** (CCSS o INS), **%
subsidio** (informativo), **días de complemento** (informativo), y **cuenta para antigüedad**
(déjelo activado salvo que la institución descuente la incapacidad). No hay datos demo fuera de
Development (posible extensión del Sembrador con un par de tipos CCSS/INS, como follow-up).

## 4. Comportamiento nuevo relevante

- **Tipos parametrizables.** Cada institución modela su reglamento. Desactivar un tipo impide
  nuevas incapacidades/listado en el selector; no borra el historial, y las incapacidades
  pasadas de ese tipo **siguen mostrando su nombre/emisora** (el tipo viaja en el DTO, también
  para tipos desactivados).
- **Registro (no aprobación).** RH registra la boleta (tipo, `fechaInicio`/`fechaFin`, número
  de **boleta**, **diagnóstico** opcional, y marcar **prórroga** de otra incapacidad de la
  persona). Estados **Registrada → Anulada**. Conteo en **días naturales** inclusivos.
  Validaciones: `fechaFin >= fechaInicio` y boleta no vacía (400); longitudes (diagnóstico
  ≤500, boleta ≤100, observación ≤1000 → 400); prórroga cuyo origen no existe o es de otra
  persona (400/404). Fuera de población → 404.
- **Anulación lógica.** `POST .../{id}/anular` con **motivo obligatorio** (400 si falta); solo
  una `Registrada` se anula (409 si ya `Anulada`); registra `AnuladaPor`/`FechaAnulacion`/
  `MotivoAnulacion` (no se borra la fila).
- **Efecto en antigüedad (condicional).** Por defecto la incapacidad **cuenta como trabajado**
  y no afecta la antigüedad. Solo un tipo con **`cuentaAntiguedad = false`** materializa (en la
  misma transacción) un `periodo_no_computable` (`tipo="incapacidad"`, rango = fechas de la
  boleta); **anular** esa incapacidad borra el periodo. Un periodo **futuro** no descuenta
  antigüedad hasta que ocurre (la antigüedad se calcula a la fecha de corte).
- **Autoservicio read-only.** El funcionario ve sus incapacidades en **Mi portal → Mis
  incapacidades** (`/mis-incapacidades`, `GET /me/incapacidades`); no registra ni anula; 409 si
  su usuario no está ligado a una persona.
- **Diagnóstico** es dato **sensible de salud**: se guarda opcional y solo lo ven quienes
  pueden ver la incapacidad (RH con `incapacidades.registrar` y el propio funcionario en
  `/me`).

> Nota de concurrencia (aceptada, como el resto): validar estado y guardar no son atómicos; dos
> anulaciones simultáneas de la misma incapacidad podrían pisarse (gana la última). Sin control
> de solape entre incapacidades ni contra vacaciones/permisos (prórrogas y boletas concurrentes
> son legítimas).

## 5. Verificación post-despliegue

1. `GET /salud` → `{ "estado": "ok" }`.
2. Config: crear un tipo CCSS que **cuenta** antigüedad y un tipo INS que **no cuenta**.
3. Registrar una incapacidad del tipo que **no cuenta** con fechas **pasadas** → la antigüedad
   del funcionario descuenta ese periodo; anularla → se recupera.
4. Registrar una del tipo que **cuenta** → la antigüedad no cambia.
5. Diagnóstico/boleta demasiado largos → 400 (no 500). `fechaFin < fechaInicio` → 400.
6. Anular sin motivo → 400; anular una ya anulada → 409.
7. **Aislamiento:** un usuario de la institución A no ve ni toca tipos/incapacidades de B.
8. Un usuario con `personas.ver` pero sin `incapacidades.registrar`: **no** ve la pestaña
   Incapacidades (a diferencia de Vacaciones/Permisos), por la sensibilidad del diagnóstico.
