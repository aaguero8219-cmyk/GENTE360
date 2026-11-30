# Incapacidades (Incremento 6) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Registrar incapacidades (CCSS/INS) como hechos del expediente: tipos parametrizables, registro por RH (sin aprobación) en días naturales, anulación lógica, efecto condicional en antigüedad, y consulta en expediente + Mi portal.

**Architecture:** Dominio `Gente360.Dominio.Expediente.Incapacidades` con dos tablas nuevas (`tipo_incapacidad`, `incapacidad`); reutiliza `periodo_no_computable` (relajando su CHECK de `tipo` para admitir `'incapacidad'`). El `IncapacidadRepositorio` materializa/revierte el periodo en su propia transacción (patrón `SolicitudPermisoRepositorio.ResolverAsync` de Inc 5). Registro por RH acotado por población; anulación lógica. Frontend Angular 22 espejo de los módulos de expediente.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL + RLS, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-11-30-gente360-inc6-incapacidades-design.md`

## Global Constraints

- Multiinstitución: toda tabla nueva lleva `institucion_id`, FKs compuestas `(x, institucion_id)` a `persona`/`tipo_incapacidad`, snake_case.
- RLS: cada tabla nueva `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT SELECT, INSERT, UPDATE, DELETE ON <t> TO gente360_app` (patrón de `20261130163952_Permisos.cs`).
- Permisos sembrados: `INSERT INTO permiso (recurso, accion) VALUES ('incapacidades','configurar'),('incapacidades','registrar') ON CONFLICT (recurso, accion) DO NOTHING;`. `Down()` revierte `rol_permiso` → `permiso`.
- Recurso de autorización: `"incapacidades"`. Config = `("incapacidades","configurar")`; registrar/anular/ver = `("incapacidades","registrar")`.
- Alcance de población: `AlcanceHelper.PersonaVisibleAsync` (403 por permiso, **404 fuera de alcance**) en registrar, anular y listar por persona.
- Efecto antigüedad vía `periodo_no_computable` (reutilizado); el repo de periodos sigue solo-lectura; el módulo escribe el periodo en su transacción. Enlace `Incapacidad.PeriodoNoComputableId` nullable.
- Encoding: en `.cs`/`.ts` **nunca** acentos/ñ literales — `\u00XX`. Verificar sobre el blob commiteado (`git show <commit>:<ruta> | LC_ALL=C grep -nP "[^\x00-\x7f]"` vacío) tras cada tarea con strings.
- Enums serializan como string (converter global); DTOs exponen `.ToString()`.

## Review Focus

- **CHECK del periodo:** tras la migración, `periodo_no_computable.tipo` admite `'licencia_sin_goce'` **y** `'incapacidad'`, y sigue **rechazando** cualquier otro valor. Prueba en Task 2.
- **Antigüedad condicional:** registrar una incapacidad de un tipo `CuentaAntiguedad=false` crea **exactamente un** `periodo_no_computable` (`tipo="incapacidad"`, rango = fechas de la boleta) enlazado; un tipo `CuentaAntiguedad=true` crea **ninguno**; **anular** borra el periodo ligado. Pruebas en Task 2 (repo) y Task 4 (endpoint).
- **Días naturales:** `Dias` = días naturales inclusivos (`FechaFin - FechaInicio + 1`), no hábiles. Prueba en Task 1.
- **Anulación:** solo una `Registrada` se anula (409 si ya `Anulada`); motivo obligatorio (400). Prueba en Task 4.
- **Aislamiento entre instituciones:** ningún endpoint de incapacidades (tipos, registro, anular, listar, `/me`) revela ni toca datos de otra institución. Suite en Task 5.

---

## File Structure

- `backend/src/Gente360.Dominio/Expediente/Incapacidades/` — `TipoIncapacidad.cs`, `Incapacidad.cs`, `Enums.cs` (`EmisoraIncapacidad{CCSS,INS}`, `EstadoIncapacidad{Registrada,Anulada}`), `ResultadoIncapacidad.cs`, `ITipoIncapacidadRepositorio.cs`, `IIncapacidadRepositorio.cs`, `CalculoIncapacidad.cs` (pure Dias).
- `backend/src/Gente360.Dominio/Expediente/Antiguedad/PeriodoNoComputable.cs` — añadir constante `TipoPeriodoNoComputable.Incapacidad = "incapacidad"`.
- `backend/src/Gente360.Infraestructura/Expediente/Incapacidades/` — `TipoIncapacidadRepositorio.cs`, `IncapacidadRepositorio.cs`.
- `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` — `DbSet`s + `ConfigurarIncapacidades`; **relajar** el `HasCheckConstraint` de `periodo_no_computable` a `tipo IN ('licencia_sin_goce','incapacidad')`.
- `backend/src/Gente360.Infraestructura/Migraciones/*_Incapacidades.cs` + snapshot.
- `backend/src/Gente360.Api/Endpoints/` — `IncapacidadesConfigEndpoints.cs`, `IncapacidadesEndpoints.cs`. `Program.cs` DI + `MapIncapacidadesConfig/MapIncapacidades`.
- `backend/tests/...` — espejo de los tests de atestados/permisos.
- `frontend/src/app/core/api/incapacidades.api.ts`; `frontend/src/app/features/incapacidades/{configuracion-incapacidades,mis-incapacidades}.{ts,html,spec.ts}`; modificar `expediente/expediente.{ts,html}`, `portal/portal.html`, `app.routes.ts`, `shared/layout/shell.ts`.
- `docs/despliegue-inc6.md`.

---

### Task 1: Dominio de incapacidades

**Files:** Create the domain files above + the `TipoPeriodoNoComputable.Incapacidad` constant; Test `backend/tests/.../Unidad/Incapacidades/CalculoIncapacidadTests.cs`.

**Interfaces:**
- Produces: `TipoIncapacidad`, `Incapacidad` (fields per design §6.1/§6.2), enums, `ResultadoIncapacidad { Creado, PersonaInexistente, TipoInvalido }`, `ITipoIncapacidadRepositorio`, `IIncapacidadRepositorio` (signatures per §6.3), `CalculoIncapacidad.DiasNaturales(DateOnly inicio, DateOnly fin) -> int`.

- [ ] **Step 1:** Write `DiasNaturales_cuenta_inclusivo`: `DiasNaturales(2026-11-03, 2026-11-07) == 5`; same day == 1; `fin < inicio` throws ArgumentException.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Define entities/enums/interfaces (exact fields §6) and `CalculoIncapacidad.DiasNaturales`. Add `public const string Incapacidad = "incapacidad";` to `TipoPeriodoNoComputable`. No literal accents (`\u00XX`).
- [ ] **Step 4:** Run → PASS; build the solution.
- [ ] **Step 5:** Commit `feat(incapacidades): dominio`.

### Task 2: Migración, DbContext y repositorios

**Files:** Create the two infra repos; modify `Gente360DbContext.cs` (DbSets + `ConfigurarIncapacidades` + **relax periodo CHECK**); new migration `*_Incapacidades` + snapshot. Test `backend/tests/.../Integracion/IncapacidadesRepositorioTests.cs` (Testcontainers).

**Interfaces:** Consumes Task 1. Produces impls of `ITipoIncapacidadRepositorio`, `IIncapacidadRepositorio` (`AgregarAsync(inc, periodoACrear, usuarioId, ct)`, `AnularAsync(inc, usuarioId, motivo, ct)`, `ListarDePersonaAsync`, `ObtenerAsync`).

- [ ] **Step 1:** Tests (Testcontainers): (a) tipo CRUD, desactivar no borra; (b) `AgregarAsync` con `periodoACrear` inserta la incapacidad **y** una fila `periodo_no_computable` (`tipo="incapacidad"`) y enlaza `PeriodoNoComputableId`, en una tx; sin periodo → solo la incapacidad; (c) `AnularAsync` marca `Anulada` + auditoría y **borra** el periodo ligado, limpiando el id; (d) `ListarDePersonaAsync` filtra por inst+persona; (e) **CHECK**: insertar un `periodo_no_computable` con `tipo` fuera de `('licencia_sin_goce','incapacidad')` falla; ambos valores válidos pasan; (f) **aislamiento** RLS de `tipo_incapacidad`/`incapacidad`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Map `ConfigurarIncapacidades` (claves, FKs compuestas, enums string, snapshot) y **relaja** el `HasCheckConstraint` del periodo. `dotnet ef migrations add Incapacidades ...`; **editar Up()**: crear tablas, loop RLS+GRANT sobre las 2 nuevas, `ALTER TABLE periodo_no_computable DROP CONSTRAINT ck_periodo_no_computable_tipo` + recrear con `tipo IN ('licencia_sin_goce','incapacidad')`, y la siembra de permisos; `Down()` revierte (permisos, CHECK original, tablas). Implementar los dos repos (el de incapacidades con el patrón transaccional `ResolverAsync`: insertar/enlazar o borrar periodo + bitácora en una tx; incluir la validación `PersonaInexistente`/`TipoInvalido`).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(incapacidades): migracion, esquema RLS y repositorios`.

### Task 3: Endpoints de configuración de tipos

**Files:** Create `IncapacidadesConfigEndpoints.cs`; modify `Program.cs`. Test `backend/tests/.../Integracion/IncapacidadesConfigEndpointsTests.cs`.

**Interfaces:** Consumes Task 1/2. Produces `GET/POST/PUT /incapacidades/config/tipos` gated `("incapacidades","configurar")` (GET también gateado).

- [ ] **Step 1:** Tests: (a) crear tipo → 201; (b) nombre/código duplicado → 409; (c) `PorcentajeSubsidio` fuera de 0–100 o `DiasComplemento < 0` → 400; (d) `PUT` desactiva; (e) sin permiso (incl. GET) → 403; (f) tipo de otra institución en `PUT` → 404.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar (mirror `PermisosConfigEndpoints`: grupo con el filtro que gatea todos los verbos). DTO enum `Emisora` como string. Registrar `MapIncapacidadesConfig`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar escapes. Commit `feat(incapacidades): configuracion de tipos`.

### Task 4: Registro, anulación y autoservicio read-only

**Files:** Create `IncapacidadesEndpoints.cs`; modify `Program.cs`. Test `backend/tests/.../Integracion/IncapacidadesRegistroTests.cs`.

**Interfaces:** Consumes Task 1/2; `AlcanceHelper`, `IReloj`. Produces `GET/POST /personas/{id}/incapacidades`, `POST /personas/{id}/incapacidades/{iid}/anular`, `GET /me/incapacidades`.

- [ ] **Step 1:** Tests: (a) registrar tipo `CuentaAntiguedad=false` → 201, `Dias` naturales correcto, y se crea **un** `periodo_no_computable`; registrar tipo `CuentaAntiguedad=true` → **ningún** periodo; (b) `FechaFin < FechaInicio` → 400; `Boleta` vacío → 400; (c) `IncapacidadOrigenId` de otra persona/inexistente → 400/404; (d) **anular**: sin motivo → 400; una ya `Anulada` → 409; anular una con periodo → borra el periodo (antigüedad se recupera); (e) fuera de población (registrar/listar/anular) → 404; (f) `/me/incapacidades` lista lo propio; usuario no ligado → 409; no ve lo de otra persona.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar: en el POST, cargar persona + `PersonaVisibleAsync`→404; validar; construir `PeriodoNoComputable` (`tipo=Incapacidad`, fechas de la boleta) solo si el tipo `CuentaAntiguedad==false`; `AgregarAsync`. `anular` → `AnularAsync` (motivo obligatorio, solo `Registrada`). `/me/incapacidades` resuelve persona del `sub` (409 si no ligado), solo lectura. Registrar `MapIncapacidades`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar escapes. Commit `feat(incapacidades): registro, anulacion y autoservicio`.

### Task 5: Suite de no-fuga entre instituciones

**Files:** Test `backend/tests/.../Integracion/IncapacidadesNoFugaTests.cs`.

- [ ] **Step 1:** Dos instituciones; un actor de A con `incapacidades.*` no ve ni toca tipos, incapacidades ni `/me` de B (ids reales de B, aserciones de dos lados: la fila de B queda intacta) → 404/empty. Controles positivos (A ve/registra lo suyo).
- [ ] **Step 2:** Run → FAIL donde haya hueco; si pasa, confirmar que usa ids reales de B.
- [ ] **Step 3:** Cerrar cualquier hueco.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `test(incapacidades): suite de no-fuga entre instituciones`.

### Task 6: Frontend — API y Config. de incapacidades

**Files:** Create `core/api/incapacidades.api.ts`, `features/incapacidades/configuracion-incapacidades.{ts,html,spec.ts}`; modify `app.routes.ts`, `shell.ts` (menú `Config. incapacidades` gateado).

**Interfaces:** Consumes Task 3. Produces `IncapacidadesApi`.

- [ ] **Step 1:** Spec Vitest: listar/crear/editar/desactivar llaman al API correcto; la emisora se envía como string "CCSS"/"INS"; validación de % y días en el formulario.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `IncapacidadesApi` y la pantalla master-detail de tipos (signals, OnPush, `[ngModel]`+`(ngModelChange)`, nunca `[(ngModel)]`); ruta `permisoGuard('incapacidades.configurar')`; ítem de menú. `.ts` sin acentos literales (`\u00XX`).
- [ ] **Step 4:** Run → PASS; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar escapes en `.ts`. Commit `feat(incapacidades): frontend de configuracion`.

### Task 7: Frontend — Pestaña expediente y Mis incapacidades

**Files:** Create `features/incapacidades/mis-incapacidades.{ts,html,spec.ts}`; modify `expediente/expediente.{ts,html}` (pestaña 'incapacidades'), `portal/portal.html`, `app.routes.ts`, `shell.ts`.

**Interfaces:** Consumes Task 4 (listar, registrar, anular, `/me`).

- [ ] **Step 1:** Specs: (a) pestaña **Incapacidades** del expediente lista y permite **registrar** (form: tipo, fechas, boleta, diagnóstico opcional, marcar prórroga) y **anular** (pide motivo); (b) **Mis incapacidades** read-only muestra lo propio y el aviso si el usuario no está ligado a persona.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar la pestaña (añadir `'incapacidades'` al tipo `Pestana`, al array, señal, `cargarPestana`, `@case`), el `MotivoForm` para anular, y la tarjeta/ruta de Mis incapacidades. Guards correctos; ítems de menú. Nunca `[(ngModel)]`.
- [ ] **Step 4:** Run → PASS; `ng build` OK.
- [ ] **Step 5:** Verificar escapes. Commit `feat(incapacidades): frontend de expediente y autoservicio`.

---

## Cierre (tras las 7 tareas)

- Revisión de rama completa en el modelo más capaz; una ola de fix; re-review.
- Merge fast-forward a `main` + push; aplicar la migración a dev y reiniciar el backend; demo en vivo (crear un tipo CCSS que cuenta antigüedad y uno INS que no; registrar ambas; ver la que no computa descontar antigüedad; anular → se recupera).
- `docs/despliegue-inc6.md` (runbook) y actualizar la memoria del proyecto.
