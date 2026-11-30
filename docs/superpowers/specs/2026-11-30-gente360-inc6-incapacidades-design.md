# Gente 360 — Incremento 6: Incapacidades (CCSS/INS) (diseño)

**Fecha:** 2026-11-30
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan de implementación (`docs/superpowers/plans/2026-11-30-gente360-inc6-incapacidades.md`)

## 1. Intención y por qué

Registrar las **incapacidades** de los funcionarios (boletas de la CCSS o el INS) como hechos
del expediente: enfermedad común, maternidad, riesgo del trabajo. A diferencia de vacaciones
y permisos, una incapacidad **no se solicita ni se aprueba** — se **registra** a partir de la
boleta emitida por la entidad de salud. El módulo da a RH el registro, la consulta y la
anulación, con trazabilidad e integración al expediente 360 y (para los casos que el negocio
lo decida) a la antigüedad.

## 2. Objetivos

- **Tipos de incapacidad parametrizables por institución:** el admin define cada tipo
  (nombre, **emisora** CCSS/INS, % de subsidio informativo, **si cuenta para antigüedad**,
  días de complemento informativos). Igual que los catálogos de vacaciones/permisos.
- **Registro por RH (sin aprobación):** RH registra la boleta (tipo, fechas, número de
  boleta, diagnóstico opcional) como un hecho; estados **Registrada → Anulada**. Acotado por
  población (404 fuera de alcance); anulación lógica con motivo (nunca DELETE físico).
- **Conteo en días naturales:** una incapacidad se cuenta en **días naturales** inclusivos
  (criterio CCSS/INS), no en días hábiles.
- **Prórroga:** una incapacidad puede marcarse como **prórroga** de otra (enlace al origen),
  para encadenar boletas.
- **Efecto en antigüedad (condicional):** por defecto una incapacidad **cuenta como tiempo
  trabajado** y NO afecta la antigüedad. Solo si su tipo tiene `CuentaAntiguedad = false`,
  al registrarla se materializa un `periodo_no_computable` (y se revierte al anular).
- **Consulta:** pestaña **Incapacidades** en el expediente (RH) y vista **read-only** del
  funcionario en Mi portal.

## 3. No-objetivos (explícitos)

- **Cálculo de subsidio/complemento salarial.** El sistema **no** modela salarios
  (`Nombramiento` no tiene remuneración), así que solo **registra** los datos de subsidio
  que informa la boleta (% y días de complemento como texto/numérico informativo); no
  calcula montos. *Cálculo del complemento = follow-up cuando exista planilla.*
- **Aprobación/visado.** Es registro puro; no reutiliza el motor de aprobación jerárquica.
- **Control de solape.** No se bloquea el traslape entre incapacidades ni contra
  vacaciones/permisos (las prórrogas y las boletas concurrentes son legítimas); se registra
  como viene. Limitación conocida.
- **Autoservicio de escritura.** El funcionario no registra ni anula; solo consulta lo suyo.
- Reportes/IA/planilla: fuera de alcance.

## 4. Restricciones (heredadas del proyecto)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL; Angular 22 standalone + signals
  (zoneless, OnPush). Pruebas xUnit + Testcontainers / Vitest.
- **Multiinstitución:** toda tabla nueva lleva `institucion_id`, FKs compuestas
  `(x, institucion_id)`, RLS (`CREATE POLICY aislamiento_institucion`) + GRANT a
  `gente360_app`, patrón de la migración `20261130163952_Permisos`.
- **Autorización:** `IAutorizacion.Puede(usuario, recurso, accion)` (bypass admin); alcance de
  población con `AlcanceHelper.PersonaVisibleAsync` (403 por permiso, **404 fuera de
  alcance**, falla cerrada).
- Migraciones EF; permisos sembrados con `INSERT ... ON CONFLICT DO NOTHING`.
- Encoding: en `.cs`/`.ts` nunca acentos literales (usar `\u00XX`); en `.md`/`.json`/SQL sí.
  Verificar sobre el **blob commiteado**.
- Enums serializan como string (converter global); exponer `.ToString()` en DTOs.

## 5. Enfoques considerados

### 5.1 Efecto en antigüedad (elegido: el módulo materializa el periodo en su propia tx)

- **(A) El `IncapacidadRepositorio` crea/borra el `periodo_no_computable` dentro de su
  transacción** (patrón `SolicitudPermisoRepositorio.ResolverAsync` de Inc 5); la entidad
  `Incapacidad` lleva un `PeriodoNoComputableId` nullable. El `IPeriodoNoComputableRepositorio`
  sigue siendo **solo lectura**. **Elegido:** es el patrón ya establecido; mantiene la
  atomicidad (periodo + hecho + bitácora en una tx) y no fragmenta la escritura.
- (B) Agregar `Agregar/Eliminar` a `IPeriodoNoComputableRepositorio` — descartado: rompe la
  atomicidad (dos repos, dos transacciones sobre el `DbContext` scoped compartido).

> **CHECK del periodo.** Hoy `periodo_no_computable` tiene un CHECK que restringe `tipo` a
> `'licencia_sin_goce'`. Para materializar incapacidades no computables hay que **añadir la
> constante `TipoPeriodoNoComputable.Incapacidad = "incapacidad"` y relajar el CHECK** a
> `tipo IN ('licencia_sin_goce','incapacidad')`, en la migración **y** en el
> `HasCheckConstraint` del `Gente360DbContext`. El cálculo de antigüedad
> (`CalculadoraAntiguedad`) cuenta cualquier periodo sin importar el `tipo`, así que no hay
> más cambios ahí.

### 5.2 Anulación (elegido: lógica, nunca DELETE)

- **(A) Anulación lógica** — estado `Anulada` + `AnuladaPor`/`FechaAnulacion`/`MotivoAnulacion`;
  la fila permanece (historial inmutable, como el resto del sistema). Al anular se borra el
  `periodo_no_computable` ligado (si lo había). **Elegido.**
- (B) DELETE físico — descartado: bitácora y antigüedad asumen historial inmutable.

## 6. Modelo de dominio

Namespace `Gente360.Dominio.Expediente.Incapacidades` (vive con el expediente). Dos tablas
nuevas (por institución, RLS + GRANT); **reutiliza** `periodo_no_computable`.

### 6.1 `TipoIncapacidad` (tabla `tipo_incapacidad`)
Catálogo parametrizable por institución.
- `long Id`, `long InstitucionId`
- `string Nombre` (único por institución), `string Codigo` (único por institución)
- `EmisoraIncapacidad Emisora` — enum `{ CCSS, INS }`
- `decimal? PorcentajeSubsidio` — informativo (0–100), null = no informado
- `int? DiasComplemento` — informativo (días que el patrono completa al 100%), null = n/a
- `bool CuentaAntiguedad` — default **true**; si `false`, registrar genera periodo no computable
- `bool Activo`

### 6.2 `Incapacidad` (tabla `incapacidad`)
- `long Id`, `long InstitucionId`, `long PersonaId`
- `long TipoIncapacidadId` (FK compuesta a `tipo_incapacidad(id, institucion_id)`)
- `string Boleta` — número de boleta de la CCSS/INS
- `DateOnly FechaInicio`, `DateOnly FechaFin` (inclusivos)
- `int Dias` — calculado y persistido al registrar = días naturales inclusivos
  (`FechaFin.DayNumber - FechaInicio.DayNumber + 1`)
- `string? Diagnostico` — opcional; **dato sensible de salud** (ver §9)
- `long? IncapacidadOrigenId` — si es **prórroga**, enlaza a la incapacidad original
- `string? Observacion`
- `EstadoIncapacidad Estado` — enum `{ Registrada, Anulada }`
- Auditoría: `long? CreadoPor`, `DateTimeOffset FechaCreacion`
- Anulación: `long? AnuladaPor`, `DateTimeOffset? FechaAnulacion`, `string? MotivoAnulacion`
- `long? PeriodoNoComputableId` — si el tipo no cuenta para antigüedad (para revertir)

### 6.3 Repositorios (interfaces en Dominio, impl en Infraestructura)
- `ITipoIncapacidadRepositorio`: `ListarAsync(inst, soloActivos, ct)`, `ObtenerAsync(inst, id, ct)`,
  `CrearAsync(tipo, usuarioId, ct)`, `ActualizarAsync(tipo, usuarioId, ct)` (desactiva, no borra).
- `IIncapacidadRepositorio`:
  - `AgregarAsync(Incapacidad inc, PeriodoNoComputable? periodoACrear, long usuarioId, ct) -> ResultadoIncapacidad`
    (valida persona existe; inserta incapacidad + (opcional) periodo enlazado + bitácora, en **una
    transacción**; patrón `ResolverAsync`). Enum `ResultadoIncapacidad { Creado, PersonaInexistente, TipoInvalido }`.
  - `ObtenerAsync(inst, id, ct)`, `ListarDePersonaAsync(inst, personaId, ct)`.
  - `AnularAsync(Incapacidad inc, long usuarioId, string motivo, ct)` (marca Anulada +
    auditoría; borra el `periodo_no_computable` ligado y limpia el id; + bitácora; en una tx).

## 7. API (endpoints)

Patrón `MapIncapacidadesConfig()` + `MapIncapacidades()` registrados en `Program.cs`. Recurso
de autorización `"incapacidades"`. Dos permisos nuevos sembrados:
`('incapacidades','configurar')` y `('incapacidades','registrar')`.

### 7.1 Configuración — `incapacidades.configurar`
- `GET /incapacidades/config/tipos` (gateado) · `POST` · `PUT /{id}`.
  Validaciones: nombre/código únicos por institución (409); `PorcentajeSubsidio` en 0–100 y
  `DiasComplemento >= 0` si vienen (400); `Emisora` válida. (Igual que Config. de permisos, el
  GET también va gateado por `incapacidades.configurar`.)

### 7.2 Registro — `incapacidades.registrar` + población
- `GET /personas/{id}/incapacidades` → lista de la persona (gate `incapacidades.registrar` o
  `personas.ver`; 404 fuera de población). *Ruling: lectura por RH con `incapacidades.registrar`.*
- `POST /personas/{id}/incapacidades` → registra (gate `incapacidades.registrar` + población).
  Valida: tipo existe y activo (409/400); `FechaFin >= FechaInicio` (400); `Boleta` no vacío
  (400); si `IncapacidadOrigenId` viene, que exista y sea de la misma persona (400/404).
  Calcula `Dias` (naturales). Si el tipo tiene `CuentaAntiguedad = false`, construye el
  `PeriodoNoComputable` (`Tipo = "incapacidad"`, `Desde = FechaInicio`, `Hasta = FechaFin`) y lo
  pasa a `AgregarAsync` para materializarlo atómicamente. → 201.
- `POST /personas/{id}/incapacidades/{iid}/anular` → `AnularAsync` con **motivo obligatorio**
  (400 si falta); solo una `Registrada` puede anularse (409 si ya Anulada); borra el periodo
  ligado. Población 404.

### 7.3 Autoservicio (read-only) — `/me/incapacidades`
- `GET /me/incapacidades` → las incapacidades de la persona ligada al usuario (resuelve la
  persona del `sub`; 409 si no está ligado). **Solo lectura**; el funcionario no registra ni
  anula.

> Nota de concurrencia (aceptada, como el resto): validar estado y guardar no son atómicos;
> dos anulaciones simultáneas de la misma incapacidad podrían pisarse (gana la última).

## 8. Frontend (Angular 22)

- `core/api/incapacidades.api.ts`.
- **Config. de incapacidades** (`permisoGuard('incapacidades.configurar')`): tipos
  master-detail (nombre, código, emisora CCSS/INS, % subsidio, días complemento, cuenta
  antigüedad, activo).
- **Pestaña Incapacidades** en el Expediente 360 (RH): lista (tipo, emisora, fechas, días,
  boleta, estado), **registrar** (formulario: tipo, fechas, boleta, diagnóstico opcional,
  marcar prórroga) y **anular** (reusa el `MotivoForm`). Al registrar/anular refresca la
  pestaña (y la de antigüedad/resumen si aplica).
- **Mis incapacidades** en Mi portal: lista **read-only** de lo propio (aviso si el usuario no
  está ligado a persona).
- Ítems de menú: **Config. incapacidades** (gateado). (La pestaña del expediente no necesita
  ruta/menú propios; "Mis incapacidades" es una tarjeta del portal.)

## 9. Rulings y notas

Decisiones tomadas (parámetros derivados; sin pérdida de datos si cambian):
1. **Días naturales** inclusivos para `Dias`.
2. **CuentaAntiguedad por tipo**, default true (la incapacidad cuenta como trabajado). Solo
   los tipos marcados `false` materializan `periodo_no_computable` (`tipo="incapacidad"`), lo
   que **exige relajar el CHECK** del periodo (migración + DbContext).
3. **Anulación lógica** (no DELETE); anular revierte el periodo ligado.
4. **Sin control de solape** (prórrogas/concurrentes legítimas).
5. **Subsidio solo informativo** (sin cálculo salarial; no hay base de salarios).
6. **Diagnóstico** es opcional y **dato sensible**: se guarda como texto; se muestra a quien
   puede ver la incapacidad (RH con `incapacidades.registrar` y el propio funcionario en
   `/me`). No se expone en listados fuera de ese alcance. *Si el IFAM prefiere no almacenar
   diagnóstico, se omite el campo.*
7. **Permisos:** `incapacidades.configurar` (catálogo) y `incapacidades.registrar`
   (registrar/anular/ver, acotado por población). El respaldo central de lectura amplia se
   logra con `personas.ver.todas` como en el resto.

## 10. Despliegue

- **Una migración** `*_Incapacidades`: 2 tablas (`tipo_incapacidad`, `incapacidad`) + RLS +
  GRANT + siembra de permisos `('incapacidades','configurar'), ('incapacidades','registrar')`;
  **ALTER del CHECK** de `periodo_no_computable` para admitir `'incapacidad'`.
- Otorgar `incapacidades.configurar` al rol de RH que parametriza y `incapacidades.registrar`
  a quien registra (acotado por población). Runbook `docs/despliegue-inc6.md`.
- Sin datos demo fuera de Development (posible extensión del Sembrador con un par de tipos
  CCSS/INS, como follow-up).
