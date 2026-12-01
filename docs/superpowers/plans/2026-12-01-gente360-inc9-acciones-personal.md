# Acciones de personal (Incremento 9) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Movimientos de personal (traslado/ascenso/reasignación/jornada/condición/prórroga) como solicitud con **cadena de aprobación ordenada y parametrizable** que, al aprobarse el último nivel, **auto-aplica** cerrando el nombramiento vigente y creando el resultante.

**Architecture:** Config (`TipoAprobacion` + `PasoAprobacionTipo` ordenados; `TipoAccionPersonal` = clase de movimiento + tipo de aprobación). Transaccional (`SolicitudAccionPersonal` + `AprobacionAccion` snapshot de la cadena). Proponer gateado por **población** (jefatura); aprobar gateado por ser **aprobador-persona del nivel actual** (secuencial, separación de deberes); auto-aplica en una transacción mirror de Permisos `ResolverAsync` + `CesarAsync` (el EXCLUDE de Postgres valida el no-solape). Config gateada por `acciones-personal.configurar`. Frontend: config + proponer + bandeja.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL + RLS, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-01-gente360-inc9-acciones-personal-design.md`

## Global Constraints

- Multiinstitución: TODA consulta (config + transaccional) filtra `InstitucionId == inst` + RLS. Tablas nuevas con el patrón RLS (ENABLE ROW LEVEL SECURITY + POLICY aislamiento_institucion + GRANT) y **clave alterna compuesta `(id, institucion_id)` + FKs compuestas** (las FK no respetan RLS; join por institucion_id). Precedente exacto: `20261130163952_Permisos.cs`.
- **Proponer**: la jefatura solo puede proponer sobre una persona de **su población** (`AlcanceHelper.EnAlcanceAsync`/`AlcancePoblacion`); fuera de población → 404. Admin institución: bypass.
- **Aprobar/rechazar**: solo un **aprobador del nivel actual** (su `usuario.PersonaId` figura en un `AprobacionAccion` del `NivelActual` en estado Pendiente) y **no el proponente** (SoD). Secuencial: no se aprueba un nivel que no es el actual. Admin institución: bypass (puede aprobar para destrabar).
- **Auto-aplicar** (último nivel): UNA transacción que (a) cierra el nombramiento vigente fijando `VigenciaHasta = FechaEfectiva` con un **conditional `ExecuteUpdate`** (patrón `CesarAsync`), (b) inserta el nuevo `Nombramiento` con `NumeroAccionPersonal` (el EXCLUDE gist rechaza solape → si choca, 409 y la solicitud queda `EnAprobacion`, NO Aprobada), (c) enlaza `NombramientoResultanteId`, marca `Aprobada`, escribe bitácora. **No** cambia `Persona.Estado`.
- **La cadena se congela** al crear la solicitud (snapshot de `PasoAprobacionTipo` → `AprobacionAccion`). Un nivel con varias personas se satisface con que **cualquiera** apruebe.
- Enums como string en DTOs. `IReloj.HoyCR()`. Permiso nuevo: `('acciones-personal','configurar')` (seed en migración, `ON CONFLICT DO NOTHING`; Down borra rol_permiso + permiso). Proponer/aprobar NO usan permiso (población / aprobador-persona).
- Encoding: en `.cs`/`.ts` nunca acentos/ñ literales (`\u00XX`). Verificar sobre el blob commiteado con AMBOS greps: `grep -nP "[^\x00-\x7F]"` vacío, y `grep -nE "00(e1|e9|f3|f1|ed|fa|da)"` con todo precedido de `\u`.
- Reutilizar: `INombramientoRepositorio` (CrearAsync/CesarAsync/VigenteEnAsync), el patrón transaccional `ResolverAsync` de Permisos, el patrón bandeja/aprobar de Vacaciones/Permisos, `AlcanceHelper`, bitácora.

## Review Focus

- **Aislamiento multi-tenant:** ninguna consulta config/transaccional cruza institución; FKs compuestas; un actor de A nunca ve/afecta datos de B. Suites en T2/T3/T4.
- **Población al proponer:** la jefatura NO puede proponer para una persona fuera de su población (404). T3.
- **Eligibilidad + secuencia + SoD al aprobar:** solo el aprobador del nivel actual aprueba; no se salta un nivel; el proponente no puede aprobar; rechazar corta. T4.
- **Auto-aplica correcto y atómico:** cierra el vigente exactamente a FechaEfectiva y crea el nombramiento en una transacción; el EXCLUDE rechaza solape (409, solicitud no queda Aprobada); no cambia Estado; `NombramientoResultanteId` enlazado. Coincide con lo que haría `CesarAsync` + `CrearAsync`. T4.
- **Snapshot de la cadena:** reconfigurar el tipo de aprobación no altera solicitudes en curso. T3.

---

## File Structure

- `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/` — enums (`ClaseMovimiento`, `EstadoSolicitudAccion`, `EstadoPasoAprobacion`), entities (`TipoAprobacion`, `PasoAprobacionTipo`, `TipoAccionPersonal`, `SolicitudAccionPersonal`, `AprobacionAccion`), repos interfaces, `ReglasMovimiento` (validación por clase, puro).
- `backend/src/Gente360.Infraestructura/Expediente/AccionesPersonal/` — repos impl (incl. el transaccional `AplicarAprobacionAsync`).
- `backend/src/Gente360.Infraestructura/Migraciones/*_AccionesPersonal.cs` (tablas + RLS + composite AK/FK + seed permiso).
- `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs` (+ config) ; `Program.cs` registra DI + Map.
- `backend/tests/.../Integracion/AccionesPersonal*Tests.cs`.
- `frontend/src/app/core/api/acciones-personal.api.ts`; `features/acciones-personal/*` (configuración, proponer, bandeja, seguimiento); `app.routes.ts`, `shared/layout/shell.ts`.
- `docs/despliegue-inc9.md`.

---

### Task 1: Dominio + migración (entidades, enums, repos, RLS, permiso)

**Files:** Create los enums + entidades + interfaces de repo en `Dominio/Expediente/AccionesPersonal/` + `ReglasMovimiento` (puro) con sus tests unitarios; la migración `*_AccionesPersonal`; registrar DbSets en `Gente360DbContext`. Modify `Program.cs` (DI de repos). Test unit `ReglasMovimientoTests.cs`.

**Interfaces (Produces):** los records/clases del §5 del diseño; `ITipoAprobacionRepositorio`, `ITipoAccionPersonalRepositorio`, `ISolicitudAccionPersonalRepositorio` (firmas que T2/T3/T4 consumen; el transaccional `Aplicar... / ResolverAsync` se detalla en T4). `ReglasMovimiento.Validar(ClaseMovimiento, destino, vigente) -> (bool ok, string? error)` (puro).

- [ ] **Step 1:** `ReglasMovimientoTests` (puro): traslado exige unidad distinta; cambio de jornada exige jornada distinta; condición distinta; prórroga exige vigente PlazoFijo + extiende; FechaEfectiva>vigente.VigenciaDesde; sin vigente → error.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Definir enums+entidades+interfaces (sin impl de repos todavía, o impls mínimas que compilen) + `ReglasMovimiento`. Crear la migración (tablas con RLS + **composite AK `(id, institucion_id)` + FKs compuestas** siguiendo `20261130163952_Permisos.cs`; seed `('acciones-personal','configurar') ON CONFLICT DO NOTHING`; Down borra rol_permiso + permiso + tablas). Registrar DbSets. Compilar.
- [ ] **Step 4:** Run → PASS; build.
- [ ] **Step 5:** Verificar encoding. Commit `feat(acciones-personal): dominio, reglas, migracion`.

### Task 2: Configuración (tipos de aprobación + pasos + tipos de acción)

**Files:** Create `AccionesPersonalConfigEndpoints.cs` (o dentro de `AccionesPersonalEndpoints.cs`); impl de `ITipoAprobacionRepositorio`/`ITipoAccionPersonalRepositorio`. Modify `Program.cs` (Map + DI). Test `AccionesPersonalConfigTests.cs` (Testcontainers).

**Interfaces:** Consumes T1. Produces endpoints `GET/POST/PUT /acciones-personal/config/tipos-aprobacion` (+ pasos ordenados) y `.../tipos-accion`, todos gated `acciones-personal.configurar`.

- [ ] **Step 1:** Tests: (a) CRUD de tipo de aprobación con pasos ordenados (orden respetado; varias personas por orden permitido); (b) CRUD de tipo de acción (clase + tipo de aprobación); (c) sin `acciones-personal.configurar` → 403; (d) aislamiento A/B.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar (gate `RequierePermiso("acciones-personal","configurar")`; filtro `InstitucionId`). DTOs con enums string.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(acciones-personal): configuracion de tipos`.

### Task 3: Proponer + listar + cancelar

**Files:** Modify `AccionesPersonalEndpoints.cs`; impl de `ISolicitudAccionPersonalRepositorio` (crear con snapshot de cadena; listar; cancelar). Test `AccionesPersonalSolicitudTests.cs`.

**Interfaces:** Consumes T1/T2, `AlcanceHelper`, `INombramientoRepositorio.VigenteEnAsync`, `ReglasMovimiento`. Produces `POST /acciones-personal`, `GET /acciones-personal` (seguimiento), `GET /acciones-personal/{id}` (detalle+cadena), `POST /acciones-personal/{id}/cancelar`, `GET /acciones-personal/tipos-accion` (activos).

- [ ] **Step 1:** Tests: (a) la jefatura propone sobre su población → 201, estado EnAprobacion (o Aprobada+aplica si el tipo no tiene pasos — ver T4), NivelActual=1, y se **snapshotearon** los pasos del tipo de aprobación en `AprobacionAccion`; (b) proponer para una persona **fuera de población** → 404; (c) clase inválida (p.ej. traslado a la misma unidad, o sin nombramiento vigente) → 400/409; (d) **snapshot congelado**: cambiar el tipo de aprobación después NO altera la solicitud creada; (e) cancelar (proponente) mientras EnAprobacion; (f) aislamiento.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar. El snapshot copia `PasoAprobacionTipo` (orden+persona) a `AprobacionAccion` Pendiente. Validación por `ReglasMovimiento` contra el nombramiento vigente.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(acciones-personal): proponer, listar, cancelar`.

### Task 4: Bandeja + aprobar/rechazar en cadena + auto-aplica (núcleo transaccional)

**Files:** Modify `AccionesPersonalEndpoints.cs` (bandeja + aprobar/rechazar); `ISolicitudAccionPersonalRepositorio` impl (el transaccional `ResolverAsync`/`AplicarAsync`). Test `AccionesPersonalAprobacionTests.cs`.

**Interfaces:** Consumes T3, `INombramientoRepositorio` (el patrón de cierre de `CesarAsync` + alta de `CrearAsync`), bitácora. Produces `GET /acciones-personal/bandeja`, `POST /acciones-personal/{id}/aprobar`, `/rechazar`.

- [ ] **Step 1:** Tests: (a) bandeja muestra al aprobador del nivel actual (por su `usuario.PersonaId`) las solicitudes EnAprobacion; a quien no es del nivel no se las muestra; (b) aprobar por quien NO es del nivel actual, o por el **proponente**, o saltando nivel → 403/409; (c) cadena secuencial: aprobar nivel 1 avanza a nivel 2; (d) **auto-aplica** al aprobar el último nivel: cierra el vigente a FechaEfectiva y crea el nombramiento con el N° de acción, en una transacción, `NombramientoResultanteId` enlazado, estado Aprobada, Estado de la persona SIN cambiar; (e) si el nuevo nombramiento **solapa** (EXCLUDE) → 409 y la solicitud queda EnAprobacion (no Aprobada); (f) rechazar en cualquier nivel → Rechazada con motivo, se detiene; (g) aislamiento.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar la elegibilidad (nivel actual, SoD), el avance de nivel (cualquiera del nivel satisface), y el transaccional `AplicarAsync` (conditional `ExecuteUpdate` del `VigenciaHasta` del vigente + `Nombramientos.Add` + enlazar + bitácora, capturando `ExclusionViolation`→409). Mirror `ResolverAsync` de Permisos.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(acciones-personal): bandeja, aprobacion en cadena y auto-aplicacion`.

### Task 5: Frontend — API + configuración

**Files:** Create `core/api/acciones-personal.api.ts`, `features/acciones-personal/configuracion-tipos-aprobacion.*` + `configuracion-tipos-accion.*`; Modify `app.routes.ts`, `shared/layout/shell.ts`. Test specs.

**Interfaces:** Consumes T2.

- [ ] **Step 1:** Specs Vitest: (a) editor de tipo de aprobación agrega/reordena pasos (personas) y guarda; (b) CRUD de tipo de acción (clase + tipo de aprobación); (c) gate por `acciones-personal.configurar`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `AccionesPersonalApi` + las 2 pantallas de config (signals, OnPush, `@if`/`@for`, nunca `[(ngModel)]`). Rutas `permisoGuard('acciones-personal.configurar')`; ítems de menú en Gestión Humana / Administración.
- [ ] **Step 4:** Run specs → PASS; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(acciones-personal): frontend configuracion`.

### Task 6: Frontend — proponer + bandeja + seguimiento

**Files:** Create `features/acciones-personal/proponer.*` (o panel en el Expediente), `features/acciones-personal/bandeja.*`, `features/acciones-personal/seguimiento.*`; Modify `app.routes.ts`, `shared/layout/shell.ts`. Test specs.

**Interfaces:** Consumes T3/T4.

- [ ] **Step 1:** Specs Vitest: (a) proponer: elige tipo de acción, captura destino + fecha efectiva + N° + justificación, llama `proponer`; (b) bandeja: lista mis pendientes, aprobar/rechazar (reusa `MotivoFormComponent`); (c) seguimiento: la jefatura ve el estado/nivel de las suyas.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar (mirror `bandeja-vacaciones`). Rutas: bandeja sin permiso (API filtra); proponer/seguimiento auth. Ítem de menú.
- [ ] **Step 4:** Run specs → PASS; `ng build` OK.
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(acciones-personal): frontend proponer, bandeja y seguimiento`.

---

## Cierre (tras las 6 tareas)

- Revisión de rama completa en el modelo más capaz (OJO el núcleo transaccional de T4); una ola de fix; re-review.
- Merge fast-forward a `main` + push; aplicar la migración a dev; otorgar `acciones-personal.configurar`; parametrizar un tipo de aprobación + tipos de acción; reiniciar backend; demo en vivo (proponer → aprobar en cadena → nombramiento aplicado).
- `docs/despliegue-inc9.md` + actualizar memoria.

## Self-review (hecha)

- **Cobertura:** config (T1/T2), proponer+snapshot+población (T3), cadena+SoD+auto-aplica (T4), frontend (T5/T6). Las 4 decisiones del usuario (tipado+reglas, aprobación parametrizable ordenada, jefatura propone, auto-aplica) están cubiertas.
- **Review Focus → dueño:** aislamiento (T2/T3/T4), población (T3), eligibilidad/secuencia/SoD (T4), auto-aplica atómico (T4), snapshot (T3). Cada uno con test.
- **Tipos consistentes:** repos de T1 consumidos por T2–T4; `AccionesPersonalApi` (T5) consumido por T6.
- **Riesgo mayor:** el transaccional de T4 (cierre del vigente + alta + EXCLUDE). Por eso su revisión va en el modelo más capaz y tiene tests de solape/atómico.
