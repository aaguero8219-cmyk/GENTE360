# Vista de jefatura / Mi equipo (Incremento 10) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Un tablero "Mi equipo" para una jefatura (acotado por su población): roster, indicadores (dotación + vacaciones), próximos vencimientos, bandeja consolidada de pendientes, y drill read-only a cada expediente.

**Architecture:** Grupo de endpoints `/equipo/*` (auth + `personas.ver`) que resuelven la población del PROPIO actor (`IAlcancePoblacion.ResolverAsync` → `AlcanceVisible.UnidadIds`; `Vacío`→403; admin→total) y acotan todo por `UnidadId ∈ UnidadIds`. `IEquipoConsulta` NUEVO para los agregados acotados (reusa el motor puro y el patrón batch; NO toca `IReportesConsulta`). La bandeja consolidada FUSIONA (lectura) las 3 bandejas existentes con sus propios contextos de aprobador; aprobar/rechazar delega a los endpoints por tipo. Frontend: EquipoApi + tablero "Mi equipo" + bandeja consolidada; el drill reusa `ExpedienteComponent`. SIN tabla/migración/permiso nuevo.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL + RLS, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-01-gente360-inc10-vista-jefatura-design.md`

## Global Constraints

- **Alcance propio:** cada `/equipo/*` resuelve `alcance = IAlcancePoblacion.ResolverAsync(actor, inst)` y acota por `alcance.UnidadIds`. NUNCA recibe un id de unidad/persona del cliente que amplíe el alcance (el filtro opcional `unidadId` del roster debe ser un SUBCONJUNTO de `UnidadIds`). `alcance` `Vacío` → **403**; admin (`EsTotal`) → total. Multiinstitución: además `InstitucionId == inst` + RLS.
- **Agregados acotados:** `IEquipoConsulta` (nuevo) cuenta/suma SOLO personas cuya `UnidadId ∈ UnidadIds` (o todas si `EsTotal`). Reusar `CalculadoraDevengo`/`CalculadoraAntiguedad` + `ProgramaVacacionesRepositorio.ListarAsync` + patrón batch (como `ReportesConsulta.FilasVacaciones`). NO modificar `IReportesConsulta`/`ReportesConsulta` (Inc 7 intacto).
- **Bandeja consolidada = fusión de lectura.** Llamar las 3 `BandejaAsync` con SUS contextos: vacaciones/permisos con `IServicioAprobacionJerarquica.UnidadesAprobablesAsync` + respaldo central (`X.aprobar`? → `alcance`), igual que `VacacionesEndpoints`/`PermisosEndpoints`; acciones con `actor.PersonaId` (cadena) + admin. NO ampliar la elegibilidad. Las aprobaciones delegan a los endpoints por tipo (no se re-implementan).
- **Vencimientos:** nombramientos `Condicion==PlazoFijo && VigenciaHasta in [hoy, hoy+dias]` acotados por `UnidadId ∈ UnidadIds`; incapacidades `Estado==Registrada && FechaFin in [hoy, hoy+dias]` acotadas por la `UnidadId` de la persona. `dias` default 30. `hoy = IReloj.HoyCR()`.
- **Sin tabla, sin migración, sin permiso nuevo.** Enums como string en DTOs. Encoding: en `.cs`/`.ts` nunca acentos/ñ literales (`\u00XX`); verificar sobre el blob commiteado con AMBOS greps (`[^\x00-\x7F]` vacío; `00(e1|e9|f3|f1|ed|fa|da)` todo con `\u`).

## Review Focus

- **Aislamiento por población:** ninguna vista (roster/agregados/vencimientos/pendientes) muestra a nadie fuera de `alcance.UnidadIds`; una jefatura de la unidad A nunca ve gente/números de la unidad B (ni de otra institución). Suites en T1/T2/T3.
- **No ampliar alcance por parámetro:** un `unidadId` o `personaId` del cliente no permite salir de `UnidadIds` (se intersecta / 404). T1.
- **Vacío → 403** (no 500, no lista que filtra de más) cuando el actor no tiene población. T1.
- **Consolidado honesto:** el `/equipo/pendientes` muestra exactamente lo que cada bandeja por tipo le mostraría al actor (misma elegibilidad), ni más ni menos; no unifica autoridad. T3.
- **Agregados correctos:** los totales/§por-unidad cuadran con la población (solo mi subárbol). T1.

---

## File Structure

- `backend/src/Gente360.Dominio/Equipo/` — `IEquipoConsulta.cs` + DTOs (`EquipoResumen`, `VencimientoNombramiento`, `VencimientoIncapacidad`, `PendienteConsolidado`...).
- `backend/src/Gente360.Infraestructura/Equipo/EquipoConsulta.cs` — impl (agregados acotados + vencimientos).
- `backend/src/Gente360.Api/Endpoints/EquipoEndpoints.cs`; `Program.cs` (DI + `MapEquipo`).
- `backend/tests/.../Integracion/Equipo*Tests.cs`.
- `frontend/src/app/core/api/equipo.api.ts`; `features/equipo/mi-equipo.{ts,html,spec.ts}` (+ pendientes); `app.routes.ts`, `shared/layout/shell.ts`.
- `docs/despliegue-inc10.md`.

---

### Task 1: Backend — alcance propio + roster + agregados del equipo

**Files:** Create `Gente360.Dominio/Equipo/IEquipoConsulta.cs` + DTOs; `Gente360.Infraestructura/Equipo/EquipoConsulta.cs` (dotación + vacaciones acotadas); `Gente360.Api/Endpoints/EquipoEndpoints.cs` (`GET /equipo/resumen`, `GET /equipo/roster`); Modify `Program.cs`. Test `EquipoResumenRosterTests.cs`.

**Interfaces (Produces):** `IEquipoConsulta.DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, ct)` y `VacacionesAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, ct)` (null = total) devolviendo DTOs tipo los de reportes pero propios; el endpoint resuelve `alcance` y pasa `alcance.UnidadIds`. `GET /equipo/roster` reusa `IPersonaRepositorio.BuscarAsync` con `UnidadesPermitidas = alcance.UnidadIds` (y si viene `?unidadId`, lo intersecta con el alcance).

- [ ] **Step 1:** Tests (Testcontainers, 2 instituciones + jefatura con subárbol): (a) `/equipo/roster` como jefatura devuelve solo su población (unidad + descendientes), no otras unidades ni otra institución; (b) un `?unidadId` fuera del alcance no amplía (intersección vacía → 0, o 404); (c) `/equipo/resumen` dotación/vacaciones cuentan solo la población; (d) actor sin población (`Vacío`) → **403**; (e) admin → total.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar. Agregados acotados con `.Where(UnidadId in unidades)` cuando no es total; vacaciones por el motor puro batch (mirror `ReportesConsulta.FilasVacaciones`, acotado). Gate del grupo: auth + `personas.ver`; resolver alcance; `Vacío`→403.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding (ambos greps). Commit `feat(equipo): alcance propio, roster y agregados del equipo`.

### Task 2: Backend — próximos vencimientos (acotados)

**Files:** Modify `EquipoConsulta.cs` (+ vencimientos) o nuevas consultas en los repos; `EquipoEndpoints.cs` (`GET /equipo/vencimientos`). Test `EquipoVencimientosTests.cs`.

**Interfaces:** Consumes T1. Produces `VencimientosAsync(long inst, IReadOnlySet<long>? unidades, DateOnly hoy, int dias, ct)` → `{ Nombramientos: [...], Incapacidades: [...] }`.

- [ ] **Step 1:** Tests: (a) nombramientos `PlazoFijo` con `VigenciaHasta` dentro de [hoy, hoy+dias] y en la población aparecen; fuera del rango o fuera de la población, no; (b) incapacidades `Registrada` con `FechaFin` en el rango y de personas de la población aparecen; (c) `dias` respeta el parámetro; (d) aislamiento.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar las 2 consultas acotadas (`PlazoFijo`/`VigenciaHasta`; `FechaFin`/`Registrada` uniendo `Persona.UnidadId`).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(equipo): proximos vencimientos del equipo`.

### Task 3: Backend — bandeja consolidada de pendientes

**Files:** Modify `EquipoEndpoints.cs` (`GET /equipo/pendientes`) + helper de fusión. Test `EquipoPendientesTests.cs`.

**Interfaces:** Consumes las 3 `BandejaAsync` (vacaciones/permisos con `IServicioAprobacionJerarquica`+central; acciones con `actor.PersonaId`/admin). Produces `PendienteConsolidado(string Tipo, long Id, long PersonaId, string PersonaNombre, long? UnidadId, string Resumen, DateTimeOffset FechaCreacion)`.

- [ ] **Step 1:** Tests: (a) un actor que es aprobador designado de vacaciones/permisos ve esos items en el consolidado; (b) un actor en la cadena de una acción ve ese item; (c) el consolidado muestra EXACTAMENTE lo que cada bandeja por tipo le mostraría (compararlo con llamar las 3 por separado) — ni amplía ni oculta; (d) aislamiento (no ve pendientes de personas fuera de su autoridad/institución); (e) orden por `fechaCreacion`.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar: construir los 3 contextos como lo hacen `VacacionesEndpoints`/`PermisosEndpoints`/`AccionesPersonalEndpoints`, llamar las 3 `BandejaAsync`, mapear a `PendienteConsolidado` (con un `Resumen` legible por tipo) y concatenar ordenado. Paginación simple sobre la lista fusionada (o por-tipo + merge; documenta).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(equipo): bandeja consolidada de pendientes`.

### Task 4: Frontend — EquipoApi + tablero "Mi equipo"

**Files:** Create `core/api/equipo.api.ts`, `features/equipo/mi-equipo.{ts,html,spec.ts}`; Modify `app.routes.ts`, `shared/layout/shell.ts`. Test spec.

**Interfaces:** Consumes T1/T2.

- [ ] **Step 1:** Specs Vitest: (a) el tablero carga `resumen()` y muestra KPIs (activos, vacaciones del equipo, # pendientes, # vencimientos) + la tabla de roster (con enlace a `personas/:id`) + la sección de vencimientos; (b) 403 (sin equipo) muestra un aviso y no rompe.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `EquipoApi` (`resumen`, `roster`, `vencimientos`, `pendientes`) y el componente `MiEquipo` (mirror de `TableroComponent`): signals, OnPush, `@if`/`@for`, nunca `[(ngModel)]`. Ruta `mi-equipo` (`permisoGuard('personas.ver')`); nav: convertir el placeholder `Mi bandeja` (`/bandeja`, `pronto`) del grupo **Trabajo** en **"Mi equipo"** (`/mi-equipo`, `permiso:'personas.ver'`), o agregar un item nuevo en ese grupo.
- [ ] **Step 4:** Run specs → PASS; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(equipo): API y tablero Mi equipo`.

### Task 5: Frontend — bandeja consolidada + wiring del drill

**Files:** Modify/Create `features/equipo/mi-equipo.*` (sección/pestaña de pendientes) o `features/equipo/pendientes.{ts,html}`; Modify `app.routes.ts` si es ruta propia. Test spec.

**Interfaces:** Consumes T3 + los API por tipo (`VacacionesApi`/`PermisosApi`/`AccionesPersonalApi`) para aprobar/rechazar.

- [ ] **Step 1:** Specs Vitest: (a) la bandeja consolidada lista los pendientes (con su `tipo` y `resumen`) desde `equipo.pendientes()`; (b) aprobar un item llama al API del tipo correcto (vacaciones→`VacacionesApi.aprobar`, permiso→`PermisosApi.aprobar`, accion→`AccionesPersonalApi.aprobar`); rechazar usa `MotivoFormComponent` → `rechazar` del tipo; (c) recarga tras la acción.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar la bandeja consolidada (tabla con columna Tipo; aprobar/rechazar delegando por `tipo`; reusa `MotivoFormComponent`). Enlazar el roster al expediente (`personas/:id`, read-only, ya existe). Manejar 403/409 por ítem.
- [ ] **Step 4:** Run specs → PASS; `ng build` OK.
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(equipo): bandeja consolidada y navegacion del equipo`.

---

## Cierre (tras las 5 tareas)

- Revisión de rama completa (modelo más capaz); una ola de fix; re-review.
- Merge fast-forward a `main` + push; **sin migración**; reiniciar backend; demo en vivo (como jefatura: roster de la población, indicadores, vencimientos, bandeja consolidada, drill a un expediente; como admin: total; sin población: 403).
- `docs/despliegue-inc10.md` + actualizar memoria.

## Self-review (hecha)

- **Cobertura:** alcance+roster+agregados (T1), vencimientos (T2), bandeja consolidada (T3), tablero (T4), bandeja+drill (T5). Las 4 decisiones del usuario (tablero completo, por población, consolidada, agregados) cubiertas.
- **Review Focus → dueño:** aislamiento (T1/T2/T3), no-ampliar-por-parámetro (T1), Vacío→403 (T1), consolidado honesto (T3), agregados correctos (T1). Cada uno con test.
- **Tipos consistentes:** `IEquipoConsulta` (T1) consumido por T2; `EquipoApi` (T4) por T5.
- **Riesgo:** el consolidado (T3) debe reflejar la elegibilidad real de cada bandeja (no ampliar) — su test compara contra llamar las 3 por separado.
