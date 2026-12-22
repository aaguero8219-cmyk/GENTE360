# Inc 24 — Reporte histórico del expediente (XLS + PDF) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un reporte histórico por persona (hoja de servicios) con nombramientos, incapacidades, cursos reconocidos y vacaciones, descargable en XLS (ClosedXML) y PDF (QuestPDF).

**Architecture:** Consulta nueva por persona (`IExpedienteHistoricoConsulta`, Dominio + impl Infraestructura) que arma un DTO consolidado; dos generadores (XLS nuevo con ClosedXML, PDF con QuestPDF ya existente) con interfaz en Dominio e impl en Infraestructura; endpoints de descarga por persona gateados con `expediente.ver` + alcance de población; botones XLS/PDF en la pantalla del expediente.

**Tech Stack:** .NET 10 Minimal API, EF Core + Npgsql + PostgreSQL (RLS), QuestPDF 2026.8.0, ClosedXML (nuevo), Angular 22 standalone + signals. Tests: xUnit + Testcontainers (backend), Vitest/`ng test` (frontend).

**Spec:** `docs/superpowers/specs/2026-12-20-gente360-inc24-reporte-historico-design.md`

## Global Constraints

- Encoding: strings `.cs` y templates/strings con backticks `.ts` usan escapes `\uXXXX` (sin tildes ni ñ literales);
  `.md`/`.json` con tildes reales; templates `.html` externos de Angular permiten tildes literales.
- Multi-tenant: toda consulta EF filtra explícitamente `InstitucionId == inst` además de RLS (doble barrera).
- Sin migraciones ni columnas nuevas: este incremento solo lee datos existentes.
- ClosedXML se declara con `Version` inline en `Gente360.Infraestructura.csproj` (no hay Central Package Management).
- Permisos: NO crear permisos nuevos; usar `expediente.ver` + alcance de población (patrón `VacacionesEndpoints`).
- El histórico NO incluye diagnóstico de incapacidad (confidencial, Inc 18).
- Descarga de archivos vía `Results.File(bytes, contentType, fileDownloadName: ...)`; XLS content-type
  `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`, PDF `application/pdf`.
- Registro DI scoped en `Program.cs`, junto a los demás servicios de reportes/generadores.

## Review Focus

- **Persona de otra institución / fuera del alcance de población:** el endpoint debe devolver 403/404 (alcance) y la
  consulta no debe filtrar datos de otra institución (cubierto por tests de endpoint en T4).
- **Persona sin datos en una sección** (sin nombramientos, sin incapacidades, sin programa de vacaciones): el reporte
  se genera igual con secciones vacías y XLS/PDF válidos (cubierto en T1 y T2/T3).
- **Nombramiento con `VigenciaHasta` nulo (vigente):** la duración se calcula hasta la fecha de corte, no se rompe
  (cubierto en T1).
- **Confidencialidad:** el DTO y los archivos no exponen diagnóstico de incapacidad (cubierto en T1).
- **Archivos binarios válidos:** XLS empieza con firma ZIP `PK\x03\x04` y PDF con `%PDF`, tamaño > 0 (cubierto en T2/T3).

---

### Task 1: Consulta histórica por persona + DTO

**Files:**
- Create: `backend/src/Gente360.Dominio/Reportes/IExpedienteHistoricoConsulta.cs`
- Create: `backend/src/Gente360.Dominio/Reportes/ExpedienteHistoricoDtos.cs`
- Create: `backend/src/Gente360.Infraestructura/Reportes/ExpedienteHistoricoConsulta.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (registro DI scoped)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ExpedienteHistoricoConsultaTests.cs`

**Interfaces:**
- Produces: `IExpedienteHistoricoConsulta.ObtenerAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default) -> Task<ExpedienteHistorico>` y el record `ExpedienteHistorico` (encabezado + 4 secciones) descrito en el diseño.
- Consumes: `Gente360DbContext` (`Personas`, `Nombramientos`, `Incapacidades`, `TiposIncapacidad`, `GradosAcademicos`, `Capacitaciones`), `ISaldoVacacionesServicio.CalcularAsync`, `CalculadoraAntiguedad.Calcular`.

- [ ] **Step 1: Leer** `Nombramiento.cs`, `Incapacidad.cs`, `GradoAcademico.cs`, `Capacitacion.cs`, `SaldoVacaciones.cs`, `CalculadoraAntiguedad.cs`, `ReportesConsulta.IncapacidadesDetalleAsync` y la entidad `Persona` para confirmar campos exactos (identificación/nombre) y firmas.

- [ ] **Step 2: Escribir el test que falla** `ExpedienteHistoricoConsultaTests` (xUnit + `PostgresFixture`). Sembrar una persona con: 2 nombramientos (uno cerrado con `VigenciaHasta`, uno abierto `VigenciaHasta = null`), 1 incapacidad, 1 grado y 1 capacitación con `FechaReconocimiento`/`FechaVencimiento`, y un programa de vacaciones con al menos un período. Llamar `ObtenerAsync(inst, personaId, corte)`. Afirmar: encabezado con identificación+nombre; 2 nombramientos con `Anios/Meses/Dias` > 0 y el abierto calculado hasta `corte`; 1 incapacidad SIN propiedad de diagnóstico en el DTO; cursos con `AnioReconocimiento == FechaReconocimiento.Year`; vacaciones con `Periodos` no vacío. Un segundo caso: persona de **otra institución** no aparece (sin fuga). Un tercer caso: persona sin datos → listas vacías y no lanza.

- [ ] **Step 3: Ejecutar el test y verificar que falla** (`dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~ExpedienteHistoricoConsultaTests"`). Esperado: FAIL (tipo/método no existen).

- [ ] **Step 4: Implementar** el DTO `ExpedienteHistorico` (records en `ExpedienteHistoricoDtos.cs`), la interfaz, y `ExpedienteHistoricoConsulta` según el diseño (doble barrera `InstitucionId == inst`; duración vía `CalculadoraAntiguedad.Calcular(desde, hasta ?? corte, [])`; incapacidad sin diagnóstico; vacaciones vía `ISaldoVacacionesServicio`). Registrar scoped en `Program.cs`.

- [ ] **Step 5: Ejecutar el test y verificar que pasa.**

- [ ] **Step 6: Commit** (`feat(inc24): consulta historica del expediente por persona`).

---

### Task 2: Generador XLS (ClosedXML)

**Files:**
- Modify: `backend/src/Gente360.Infraestructura/Gente360.Infraestructura.csproj` (agregar `<PackageReference Include="ClosedXML" Version="..." />` con una versión estable concreta)
- Create: `backend/src/Gente360.Dominio/Reportes/IGeneradorExpedienteHistoricoXls.cs`
- Create: `backend/src/Gente360.Infraestructura/Reportes/GeneradorExpedienteHistoricoXls.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (registro DI scoped)
- Test: `backend/tests/Gente360.Pruebas/Unidad/GeneradorExpedienteHistoricoXlsTests.cs`

**Interfaces:**
- Consumes: `ExpedienteHistorico` (T1).
- Produces: `IGeneradorExpedienteHistoricoXls.Generar(ExpedienteHistorico datos) -> byte[]`.

- [ ] **Step 1: Escribir el test que falla** (xUnit unitario, sin contenedor). Construir un `ExpedienteHistorico` en memoria con filas en las 4 secciones. Llamar `Generar(datos)`. Afirmar: `bytes.Length > 0`, firma ZIP `bytes[0..4] == [0x50,0x4B,0x03,0x04]`; abrir con `new XLWorkbook(new MemoryStream(bytes))` y afirmar que existen las hojas "Nombramientos", "Incapacidades", "Cursos reconocidos", "Vacaciones" y que una celda conocida (p. ej. el nombre en la portada) coincide. Caso extra: DTO con secciones vacías → genera XLS válido con solo encabezados.

- [ ] **Step 2: Ejecutar el test y verificar que falla.**

- [ ] **Step 3: Agregar ClosedXML** al `.csproj` de Infraestructura (versión estable concreta) e **implementar** `GeneradorExpedienteHistoricoXls` (un `XLWorkbook`, portada + 4 hojas con encabezados y filas; `SaveAs(MemoryStream).ToArray()`). Registrar scoped en `Program.cs`.

- [ ] **Step 4: Ejecutar el test y verificar que pasa.**

- [ ] **Step 5: Commit** (`feat(inc24): generador XLS del historico con ClosedXML`).

---

### Task 3: Generador PDF (QuestPDF)

**Files:**
- Create: `backend/src/Gente360.Dominio/Reportes/IGeneradorExpedienteHistoricoPdf.cs`
- Create: `backend/src/Gente360.Infraestructura/Reportes/GeneradorExpedienteHistoricoPdf.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (registro DI scoped)
- Test: `backend/tests/Gente360.Pruebas/Unidad/GeneradorExpedienteHistoricoPdfTests.cs`

**Interfaces:**
- Consumes: `ExpedienteHistorico` (T1).
- Produces: `IGeneradorExpedienteHistoricoPdf.Generar(ExpedienteHistorico datos) -> byte[]`.

- [ ] **Step 1: Escribir el test que falla** (xUnit unitario). Construir un `ExpedienteHistorico` con datos y uno con secciones vacías. Llamar `Generar(datos)`. Afirmar: `bytes.Length > 1024` y magic `%PDF` (`bytes[0..4] == [0x25,0x50,0x44,0x46]`), siguiendo el patrón de `GeneradorConstanciaPdfTests`.

- [ ] **Step 2: Ejecutar el test y verificar que falla.**

- [ ] **Step 3: Implementar** `GeneradorExpedienteHistoricoPdf` (QuestPDF `Document.Create(...).GeneratePdf()`, `LicenseType.Community` en static ctor, encabezado + 4 secciones como tablas). Registrar scoped en `Program.cs`.

- [ ] **Step 4: Ejecutar el test y verificar que pasa.**

- [ ] **Step 5: Commit** (`feat(inc24): generador PDF del historico con QuestPDF`).

---

### Task 4: Endpoints de descarga por persona

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ExpedienteHistoricoEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (mapear `MapExpedienteHistorico`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ExpedienteHistoricoEndpointsTests.cs`

**Interfaces:**
- Consumes: `IExpedienteHistoricoConsulta` (T1), `IGeneradorExpedienteHistoricoXls` (T2), `IGeneradorExpedienteHistoricoPdf` (T3), `ActorConPermiso`, `AlcanceHelper.EnAlcanceAsync`, `ContextoInstitucionPeticion`, `IReloj`.

- [ ] **Step 1: Leer** `VacacionesEndpoints.cs` (L46-59) y `AlcanceHelper` para copiar el patrón exacto de gate `expediente.ver` + alcance.

- [ ] **Step 2: Escribir el test que falla** (xUnit + `PostgresFixture` + `FabricaApi`). Sembrar una persona con datos y un usuario con `expediente.ver` en alcance. Afirmar: `GET /personas/{id}/expediente/historico.xlsx` → 200, content-type XLSX, `Content-Disposition: attachment` con `.xlsx`, cuerpo con firma `PK`; `.pdf` → 200, `application/pdf`, `.pdf`, cuerpo `%PDF`; `GET .../historico` (JSON) → 200 con las 4 secciones. Gate: un usuario SIN `expediente.ver` → 403 en las tres rutas. Alcance: persona fuera del alcance de población del usuario → 403/404 (según el patrón de `VacacionesEndpoints`). Sin fuga entre instituciones.

- [ ] **Step 3: Ejecutar el test y verificar que falla.**

- [ ] **Step 4: Implementar** `ExpedienteHistoricoEndpoints` (tres `MapGet` con `.RequireAuthorization()`, `ActorConPermiso(http, ctx, "expediente", "ver", ct)` + `AlcanceHelper.EnAlcanceAsync`; institución desde `ContextoInstitucionPeticion`; corte por defecto `IReloj.HoyCR()`; `Results.File(...)` para xlsx/pdf, `Results.Ok(dto)` para JSON). Mapear en `Program.cs`.

- [ ] **Step 5: Ejecutar el test y verificar que pasa.**

- [ ] **Step 6: Commit** (`feat(inc24): endpoints de descarga del historico (xlsx/pdf/json)`).

---

### Task 5: Frontend — botones de descarga en el expediente

**Files:**
- Modify: `frontend/src/app/core/api/expediente.api.ts` (métodos `descargarHistoricoXls`/`descargarHistoricoPdf`)
- Modify: pantalla del expediente de la persona (`frontend/src/app/features/.../expediente.html` + `.ts`) para los botones
- Test: spec del api o del componente según exista (`ng test --watch=false --include <spec>`)

**Interfaces:**
- Consumes: endpoints de T4; `ApiService.descargar(ruta, archivo)`.

- [ ] **Step 1: Leer** `expediente.api.ts`, `api.ts` (`descargar`) y la pantalla del expediente para ubicar dónde van los botones y el id de la persona.

- [ ] **Step 2: Escribir/actualizar el test** que verifique que `descargarHistoricoXls(id)` llama `api.descargar` con `/personas/${id}/expediente/historico.xlsx` y el nombre de archivo esperado (y lo análogo para PDF). (Si el patrón del repo no prueba el api, agregar el caso mínimo siguiendo `reportes.api`/`tablero.spec`.)

- [ ] **Step 3: Implementar** los dos métodos en `expediente.api.ts` usando `ApiService.descargar`, y agregar los botones "Descargar hoja de servicios · XLS / PDF" en la pantalla del expediente (plantilla `.html` externa: tildes literales permitidas; si fuera string con backticks, usar `\uXXXX`).

- [ ] **Step 4: Verificar** `ng test --watch=false --include <spec>` del archivo tocado (verde) y `ng build --configuration development` (OK).

- [ ] **Step 5: Commit** (`feat(inc24): botones de descarga del historico en el expediente`).

---

## Self-Review

- Cobertura del spec: nombramientos (todos los períodos + tiempo) → T1 + T2/T3/T4; incapacidades → T1 (sin diagnóstico);
  cursos reconocidos (año + vencimiento) → T1 (usa campos del Inc 23); vacaciones completo → T1 (vía SaldoVacaciones);
  XLS → T2; PDF → T3; descarga gateada → T4; botones → T5.
- Tipos consistentes: `ExpedienteHistorico` definido en T1 se consume por nombre idéntico en T2/T3/T4.
- Review Focus: cada línea tiene test dueño (otra institución/alcance → T4; secciones vacías → T1/T2/T3; vigencia
  abierta → T1; confidencialidad → T1; archivos binarios válidos → T2/T3).
- Proporción: el plan define interfaces, firmas y los tests que fijan el comportamiento; los cuerpos (layout XLS/PDF,
  consultas EF) quedan al implementador.
