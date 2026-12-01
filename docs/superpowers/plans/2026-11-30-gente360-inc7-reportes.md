# Reportes y tablero RH (Incremento 7) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un tablero RH y reportes exportables (CSV) de solo lectura: dotación, vacaciones (devengado vs consumido), permisos, incapacidades y atestados, calculados en vivo, alcance institución-completa gateado por `reportes.ver`.

**Architecture:** `IReportesConsulta` (interfaz en Dominio, impl en Infraestructura) con un método por reporte que devuelve un record-DTO agregado (GROUP BY/Sum + el motor puro de devengo con consultas batch). Endpoints `/reportes/*` finos (autorizan + serializan JSON o CSV). Sin tablas nuevas; una migración solo siembra el permiso. Frontend Angular 22: ReportesApi + descarga blob + tablero de tarjetas/tablas.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL + RLS, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-11-30-gente360-inc7-reportes-design.md`

## Global Constraints

- Solo lectura; **sin tablas nuevas**. La única migración es solo-SQL y siembra `('reportes','ver')` (precedente `20261128203430_SeguridadIntegridad.cs`); `Down` borra `rol_permiso` del permiso y luego `permiso`.
- Multiinstitución: **toda** consulta agregada filtra explícitamente `InstitucionId == inst` además de la RLS. Nunca un agregado sin ese filtro.
- Autorización: gate `IAutorizacion.Puede(actor, "reportes", "ver")` en **cada** endpoint (incluidos los `.csv`); 403 si no. Recurso `"reportes"`. Alcance institución-completa (sin sub-acotado por población en v1).
- Enums como string en DTOs (`.ToString()`); `anio` default = `IReloj.HoyCR().Year`; corte de devengo = `IReloj.HoyCR()`.
- CSV: `text/csv; charset=utf-8`, con **BOM UTF-8** y `Content-Disposition: attachment; filename="<reporte>-<fecha>.csv"`. Escapes correctos (comillas dobles, comas, saltos de línea).
- Encoding: en `.cs`/`.ts` **nunca** acentos/ñ literales — `\u00XX`; en CSV/strings de datos los acentos van (es contenido, no código). Verificar sobre el blob commiteado.
- Reutilizar el **motor puro** `CalculadoraAntiguedad` + `CalculadoraDevengo`; cargar programas una vez con `ProgramaVacacionesRepositorio.ListarAsync(inst)`.

## Review Focus

- **Aislamiento entre instituciones:** ningún endpoint/consulta de reportes agrega o filtra datos de otra institución; un actor de A nunca ve números de B. Suite en Task 4.
- **Gate `reportes.ver`:** cada endpoint (resumen y `.csv`) devuelve 403 sin el permiso. Task 4.
- **Devengo correcto y barato:** el agregado de vacaciones da, para una persona de muestra, el mismo `devengado`/`reservado`/`disponible` que `SaldoVacacionesServicio.CalcularAsync`, y usa O(≈5) consultas, no O(4·N) (sin llamar al servicio por persona en bucle). Task 3.
- **CSV correcto:** valores con coma/comilla/salto de línea se escapan (RFC 4180); hay BOM; `Content-Type` y `filename` correctos. Helper puro probado en Task 1; endpoints en Task 5.
- **"Consumido" bien definido:** días de solicitudes **Aprobadas** cuyo inicio cae en el año; no cuenta Rechazada/Cancelada ni otros años. Tasks 2/3.

---

## File Structure

- `backend/src/Gente360.Dominio/Reportes/` — `ReportesDtos.cs` (records de resumen + filas de detalle), `IReportesConsulta.cs`, `CsvEscribir.cs` (helper puro).
- `backend/src/Gente360.Infraestructura/Reportes/ReportesConsulta.cs` — impl (agregados).
- `backend/src/Gente360.Infraestructura/Migraciones/*_ReportesPermiso.cs` (solo-SQL; snapshot sin cambios de modelo).
- `backend/src/Gente360.Api/Endpoints/ReportesEndpoints.cs`; `Program.cs` DI + `MapReportes`.
- `backend/tests/.../Unidad/Reportes/CsvEscribirTests.cs`; `backend/tests/.../Integracion/Reportes*Tests.cs`.
- `frontend/src/app/core/api/reportes.api.ts`; extensión de `core/api/api.ts` (`ApiService.descargar`); `frontend/src/app/features/tablero/tablero.{ts,html,spec.ts}`; modificar `app.routes.ts`, `shared/layout/shell.ts`.
- `docs/despliegue-inc7.md`.

---

### Task 1: Dominio de reportes (DTOs, interfaz, CSV helper)

**Files:** Create `Gente360.Dominio/Reportes/{ReportesDtos,IReportesConsulta,CsvEscribir}.cs`; Test `backend/tests/.../Unidad/Reportes/CsvEscribirTests.cs`.

**Interfaces:**
- Produces: records de resumen y de fila para los 5 reportes (§6 del diseño); `IReportesConsulta` con un método por reporte, p. ej. `Task<DotacionReporte> DotacionAsync(long inst, CancellationToken ct)`, `Task<VacacionesReporte> VacacionesAsync(long inst, DateOnly corte, CancellationToken ct)`, `Task<PermisosReporte> PermisosAsync(long inst, int anio, ct)`, `Task<IncapacidadesReporte> IncapacidadesAsync(long inst, int anio, ct)`, `Task<AtestadosReporte> AtestadosAsync(long inst, ct)`, y los métodos de **detalle** que devuelven `IReadOnlyList<...Fila>` para el CSV. `CsvEscribir.Generar(IEnumerable<string> encabezados, IEnumerable<IReadOnlyList<string>> filas) -> string` (con BOM) y `CsvEscribir.Campo(string) -> string` (escape RFC 4180).

- [ ] **Step 1:** Write `CsvEscribirTests`: `Campo` envuelve en comillas y duplica comillas cuando hay `,`/`"`/`\n` (p. ej. `a,b` → `"a,b"`, `a"b` → `"a""b"`, `abc` → `abc`); `Generar` une encabezados + filas con `\r\n`, antepone el BOM `﻿`, y una celda con coma queda citada.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Define los records y `IReportesConsulta` (firmas del diseño §6/§7) e implementa `CsvEscribir` (puro). Sin acentos literales en `.cs` (`\u00XX`).
- [ ] **Step 4:** Run → PASS; build.
- [ ] **Step 5:** Commit `feat(reportes): dominio, contratos y helper CSV`.

### Task 2: Migración (permiso) + agregados baratos

**Files:** Create `Gente360.Infraestructura/Reportes/ReportesConsulta.cs` (dotación, permisos, incapacidades, atestados); new migration `*_ReportesPermiso` (solo-SQL). Modify `Program.cs` (AddScoped). Test `backend/tests/.../Integracion/ReportesAgregadosTests.cs` (Testcontainers).

**Interfaces:** Consumes Task 1. Produces impl de `DotacionAsync`, `PermisosAsync`, `IncapacidadesAsync`, `AtestadosAsync` (+ sus detalles).

- [ ] **Step 1:** Tests (Testcontainers, 2 instituciones sembradas): (a) `DotacionAsync` cuenta personas por Estado y por unidad correctamente; (b) `PermisosAsync` agrupa por tipo sumando solo Aprobadas del año (ignora Rechazada/Cancelada y otros años); (c) `IncapacidadesAsync` agrupa por tipo/emisora contando Registradas y sumando días; (d) `AtestadosAsync` cuenta por estado sobre los 5 tipos; (e) **aislamiento**: los agregados de la institución A no incluyen filas de B.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar los agregados con `.GroupBy(...).Select(...)` (o Count/Sum) **siempre** con `.Where(x => x.InstitucionId == inst)`. Crear la migración solo-SQL (`migrations add ReportesPermiso`; `Up` = INSERT permiso ON CONFLICT DO NOTHING; `Down` = DELETE rol_permiso + permiso; sin cambios de modelo en el snapshot). Registrar `AddScoped<IReportesConsulta, ReportesConsulta>()`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(reportes): permiso y agregados de dotacion/permisos/incapacidades/atestados`.

### Task 3: Agregado de vacaciones (devengado vs consumido)

**Files:** Modify `ReportesConsulta.cs` (+ `VacacionesAsync` y su detalle). Test `backend/tests/.../Integracion/ReportesVacacionesTests.cs`.

**Interfaces:** Consumes Task 1/2; `ProgramaVacacionesRepositorio.ListarAsync`, `IPeriodoNoComputableRepositorio`, `CalculadoraAntiguedad`, `CalculadoraDevengo`, `IPersonaRepositorio.BuscarAsync` (Activo), `ISolicitudVacacionesRepositorio`.

- [ ] **Step 1:** Tests: (a) para una persona de muestra con programa, el `devengado`/`reservado`/`disponible` del agregado **coincide** con `SaldoVacacionesServicio.CalcularAsync(inst, persona, hoy)`; (b) una persona **sin programa** no suma al devengado; (c) `consumido` suma días hábiles de solicitudes **Aprobadas** del año y excluye Solicitada/Rechazada/Cancelada y otros años; (d) el total por unidad agrega correctamente; (e) aislamiento entre instituciones.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `VacacionesAsync` con el enfoque batch (§5.2): 1 consulta de personas activas (paginando con `Tamano` grande o iterando páginas), 1 de programas+tramos, 1 de todos los `periodo_no_computable` de la institución (agrupar en memoria por persona), 1 `GROUP BY` de reservado por persona, 1 `GROUP BY` de consumido por persona; devengado por persona **en memoria** con el motor puro. Agregar por unidad y total. **No** llamar `SaldoVacacionesServicio` en bucle.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(reportes): devengado vs consumido de vacaciones (batch)`.

### Task 4: Endpoints `/reportes/*` (resumen JSON) + no-fuga

**Files:** Create `Gente360.Api/Endpoints/ReportesEndpoints.cs`; Modify `Program.cs` (`MapReportes`). Test `backend/tests/.../Integracion/ReportesEndpointsTests.cs`.

**Interfaces:** Consumes Task 2/3. Produces `GET /reportes/{dotacion|vacaciones|permisos|incapacidades|atestados}` (+ opcional `/reportes/resumen`), gated `reportes.ver`.

- [ ] **Step 1:** Tests: (a) cada endpoint con `reportes.ver` → 200 y el JSON esperado; (b) **sin** el permiso → 403 en todos; (c) **no-fuga**: un actor de A nunca ve números de B (sembrar datos en ambas; comparar); (d) `anio` default = año actual.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar el grupo `/reportes` con el gate en cada endpoint; `anio`/`corte` por `IReloj`; serializar los records.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar escapes. Commit `feat(reportes): endpoints de resumen`.

### Task 5: Exportación CSV (endpoints `.csv`)

**Files:** Modify `ReportesEndpoints.cs` (+ los `.csv`). Test `backend/tests/.../Integracion/ReportesCsvTests.cs`.

**Interfaces:** Consumes Task 1 (`CsvEscribir`) + los detalles de Task 2/3.

- [ ] **Step 1:** Tests: (a) `GET /reportes/dotacion.csv` con permiso → 200, `Content-Type` `text/csv`, cuerpo empieza con BOM y trae encabezados + filas de la institución; (b) sin permiso → 403; (c) un valor con coma/comilla aparece citado; (d) solo filas de la institución del actor (no-fuga).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar los `.csv` (dotacion, vacaciones, permisos, incapacidades, atestados) devolviendo `Results.Text(csv, "text/csv; charset=utf-8")` con `Content-Disposition` (o el equivalente que fije el header + filename). Reusar `CsvEscribir` y los métodos de detalle.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar escapes. Commit `feat(reportes): exportacion CSV`.

### Task 6: Frontend — ReportesApi + descarga + Tablero RH

**Files:** Create `core/api/reportes.api.ts`, `features/tablero/tablero.{ts,html,spec.ts}`; Modify `core/api/api.ts` (`descargar`), `app.routes.ts`, `shared/layout/shell.ts`.

**Interfaces:** Consumes Task 4/5.

- [ ] **Step 1:** Specs Vitest: (a) el tablero carga y muestra los KPIs de cabecera y las tablas (dotación por unidad, vacaciones por unidad, permisos por tipo, incapacidades por tipo/emisora, atestados por estado) desde los endpoints; (b) el botón **Exportar CSV** llama a `ApiService.descargar` con la URL correcta; (c) `descargar` arma un blob y dispara la descarga (mockear `URL.createObjectURL`/ancla).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `ApiService.descargar(url, archivo)` (HttpClient `responseType:'blob'` con el Bearer; ancla + `URL.createObjectURL`), `ReportesApi`, y el componente **Tablero** (signals, OnPush, `@if`/`@for`, tarjetas + tablas + botones CSV). Ruta `permisoGuard('reportes.ver')`; ítem de menú "Tablero". Sin `[(ngModel)]`; sin acentos literales en `.ts` (`\u00XX`).
- [ ] **Step 4:** Run specs → PASS; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar escapes en `.ts`. Commit `feat(reportes): tablero RH y descarga CSV`.

---

## Cierre (tras las 6 tareas)

- Revisión de rama completa en el modelo más capaz; una ola de fix; re-review.
- Merge fast-forward a `main` + push; aplicar la migración (siembra `reportes.ver`) a dev; otorgar el permiso al admin/rol demo; reiniciar el backend; demo en vivo (tablero con números reales + una descarga CSV).
- `docs/despliegue-inc7.md` (runbook) y actualizar la memoria del proyecto.
