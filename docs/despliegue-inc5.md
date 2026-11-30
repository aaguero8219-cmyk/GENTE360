# Despliegue — Incremento 5 (Permisos y licencias)

Runbook para llevar el Incremento 5 a QA/producción. Complementa
[`despliegue-inc4.md`](despliegue-inc4.md).

## 1. Migración de base de datos

Inc 5 agrega **una** migración: `20261130163952_Permisos`.

- Crea **2 tablas** nuevas (por institución, con RLS y GRANT para `gente360_app`):
  `tipo_permiso` y `solicitud_permiso`.
- Siembra los permisos **`permisos.configurar`** y **`permisos.aprobar`** en el
  catálogo global (`INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`).
- **Reutiliza** tablas ya existentes: `feriado` (de Vacaciones), `aprobador_vacaciones`
  (designaciones de aprobador compartidas con Vacaciones) y `periodo_no_computable`
  (el descuento de antigüedad).

Ambas tablas quedan con `ENABLE ROW LEVEL SECURITY` + política `aislamiento_institucion`
y `GRANT SELECT, INSERT, UPDATE, DELETE ... TO gente360_app`. FKs compuestas
`(x, institucion_id)`. La única FK con cascada es N/A (todas `RESTRICT`).

Aplicarla con el rol administrador, desde `backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

Aplicar antes las migraciones pendientes de Inc 1.1/1.2/2/3/4 si el ambiente venía atrás.

> **Nota — refactor de Vacaciones.** Inc 5 extrajo el motor de aprobación jerárquica de
> Vacaciones a un servicio compartido (`IServicioAprobacionJerarquica`) y Vacaciones ahora
> lo usa. No hay cambio de esquema ni de comportamiento observable en Vacaciones; es solo
> código.

## 2. Otorgar los permisos

El módulo usa **dos** permisos nuevos. Otórguelos con el SQL idempotente de
[`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql)
(ajuste la lista del bloque `IN` para incluir `('permisos','configurar')` y/o
`('permisos','aprobar')` según el rol):

- **`permisos.configurar`** — administra los **tipos de permiso/licencia** (con/sin goce,
  unidad días u horas, tope anual, si exige justificación, si afecta antigüedad). Es
  configuración central. Dé este permiso al rol de RH que parametriza el módulo. **También
  gatea el GET** del catálogo de tipos (no es lectura pública); el funcionario obtiene sus
  tipos solicitables por `GET /me/permisos/saldos`.
- **`permisos.aprobar`** — **respaldo central** de RH: permite aprobar/rechazar cualquier
  solicitud **de su población**. No lo necesita un aprobador designado por unidad.

> **CRÍTICO — autoridad de aprobación (idéntica a Vacaciones).** Un usuario puede
> aprobar/rechazar la solicitud de un funcionario de la unidad `U` si:
> 1. su **persona ligada** es aprobadora de `U` o de **cualquier unidad ancestra** de `U`
>    (designación en la pantalla de Config. de **vacaciones** — las designaciones son
>    **compartidas** entre vacaciones y permisos); **o**
> 2. tiene **`permisos.aprobar`** **y** el funcionario está en su **población**
>    (`AlcancePoblacion`; alcance total con `personas.ver.todas`).
>
> La bandeja y las acciones **fallan cerrado**: sin autoridad, la bandeja sale vacía y las
> acciones dan 403/404. Un aprobador designado por unidad debe estar **ligado a una
> persona**.

## 3. Datos a sembrar (producción)

El módulo no trae datos por defecto en producción. En QA/producción, con un usuario
`permisos.configurar`:

1. **Tipos de permiso/licencia**: crear los tipos de la institución (pantalla **Config.
   permisos**). Para cada tipo: nombre, código, **con/sin goce**, **unidad** (Días u
   Horas), **tope anual** (opcional; en la unidad del tipo), **requiere justificación**,
   **afecta antigüedad** (solo habilitado para tipos **por días y sin goce**).
2. **Feriados**: los mismos de Vacaciones (determinan los días hábiles de los tipos por
   días). Si no se cargaron en Inc 4, cargarlos ahora.
3. **Aprobadores por unidad**: ya existen si se configuraron para Vacaciones (son
   compartidos). Si no, designarlos en la pantalla de Config. de vacaciones.

## 4. Comportamiento nuevo relevante

- **Tipos parametrizables.** Cada institución modela su reglamento. `afectaAntiguedad`
  solo es válido en tipos **por días y sin goce** (invariante validada en crear/editar;
  400 si no). Desactivar un tipo impide nuevas solicitudes/listado; no borra el historial.
- **Unidad de medida.**
  - **Por días**: rango `fechaDesde..fechaHasta`, contado en **días hábiles** (excluye
    fines de semana y feriados activos). `fechaHasta >= fechaDesde` y días hábiles > 0,
    si no 400.
  - **Por horas**: una **fecha** + `horaInicio`/`horaFin` (`horaFin > horaInicio`, si no
    400); la cantidad son las horas decimales.
- **Topes y saldo.** Si el tipo tiene `topeAnual`, el sistema lleva el saldo por
  (persona, tipo, **año calendario**) y bloquea al excederlo (409). La reserva cuenta las
  solicitudes **Solicitada + Aprobada**; cancelar/rechazar libera. La solicitud se imputa
  íntegra al año de su fecha de inicio.
- **Justificación.** Si el tipo la exige y falta el texto → 400 (máx. 1000 caracteres).
  *No* hay adjunto de archivo por solicitud en este incremento (el respaldo documental se
  sube al expediente de la persona por el flujo documental existente).
- **Flujo.** Solicitada → Aprobada | Rechazada | Cancelada. Rechazar exige **motivo**.
  **Separación de deberes:** nadie aprueba su propia solicitud (409). Solape con otra
  solicitud vigente de la persona → 409 (solo intra-permisos; no se valida contra
  vacaciones).
- **Efecto en antigüedad.** Aprobar una **licencia por días sin goce** marcada
  `afectaAntiguedad` inserta (en la misma transacción) una fila `periodo_no_computable`
  (`tipo = "licencia_sin_goce"`), que el cálculo de antigüedad ya descuenta. Cancelar o
  rechazar esa solicitud **elimina** el periodo y libera el saldo. Un permiso con goce o
  por horas no afecta la antigüedad.
- **Autoservicio.** El funcionario ve su saldo, solicita y cancela lo suyo en **Mi portal →
  Mis permisos** (`/mis-permisos`); requiere que su usuario esté **ligado a una persona**
  (si no, un aviso lo indica). RH/jefatura gestiona por el funcionario desde la **pestaña
  Permisos** del expediente (`expediente.editar` + población).
  > **Rutas (ojo):** la lista propia de solicitudes está en **`GET /me/permisos/solicitudes`**
  > — `GET /me/permisos` ya devuelve los permisos de seguridad del usuario.
- **Bandeja de aprobación** (`/permisos/bandeja`, menú Permisos): muestra solo las
  solicitudes que el usuario puede aprobar (designado por unidad/ancestra, o población si
  tiene `permisos.aprobar`).

> Nota de concurrencia (aceptada, igual que atestados/vacaciones): validar el estado y
> guardar no son atómicos; dos resoluciones simultáneas de la misma solicitud podrían
> pisarse (gana la última). El tope no se re-valida al aprobar (igual que Vacaciones).

## 5. Verificación post-despliegue

1. `GET /salud` → `{ "estado": "ok" }`.
2. Config: crear un tipo por días (ej. "Permiso con goce", tope 3) y uno por horas (ej.
   "Cita médica", unidad Horas); asignar feriados si faltan.
3. Solicitar un periodo por días (autoservicio o por RH) → los días hábiles excluyen fines
   de semana y feriados; exceder el tope → 409.
4. Solicitar un permiso por horas → cuenta las horas; `horaFin <= horaInicio` → 400.
5. Designar/confirmar un aprobador en la unidad (o ancestra) → ve la solicitud en su
   bandeja, la aprueba → el saldo baja; rechaza con motivo → vuelve el saldo.
6. **Separación de deberes:** el propio solicitante no puede aprobar su solicitud (409).
7. **Antigüedad:** crear un tipo por días **sin goce** con `afectaAntiguedad`, solicitar y
   aprobar → la antigüedad del funcionario descuenta ese periodo; cancelar → se recupera.
8. **Aislamiento:** un aprobador de la institución A no ve ni toca solicitudes/tipos de B.
