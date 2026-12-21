# Inc 24 — Reporte histórico del expediente (XLS + PDF) · Diseño

**Fecha:** 2026-12-20
**Programa:** Expediente 360 (último incremento del roadmap `docs/estudios/2026-12-19-expediente-360-programa-roadmap.md`, vacío V4).
**Rama base:** `feat/inc23-formacion-respaldos` (tip `a58db8b`), porque el reporte de cursos reconocidos usa las fechas de reconocimiento/vencimiento que agregó el Inc 23 (aún no mergeadas a `main`).

## Intención y por qué

El usuario pidió (solicitud #2 del roadmap): un **reporte exportable a XLS y PDF** con los históricos de una persona:
nombramientos (todos los períodos + cantidad de tiempo), incapacidades, cursos reconocidos (año de reconocimiento
+ período de vencimiento) y vacaciones completo. Es la **"hoja de servicios"** del funcionario: un documento único,
por persona, que consolida su historia en esos cuatro dominios y se puede descargar para trámites del sector público.

## Objetivos

- Una consulta nueva **por persona** que arme el histórico consolidado (4 secciones) a una fecha de corte.
- Dos generadores que produzcan el mismo contenido en **XLS** (ClosedXML, nuevo) y **PDF** (QuestPDF, ya existente).
- Endpoints de descarga por persona, gateados y con alcance de población, más un `.json` para previsualización.
- Botones de descarga (XLS/PDF) en la pantalla del expediente de la persona en el frontend.

## No-objetivos / anti-objetivos

- NO reporte institución-wide (ese ya existe parcialmente vía `IReportesConsulta` + `/reportes/*`); este es por persona.
- NO incluir el **diagnóstico** de incapacidad (dato médico confidencial, Inc 18): el histórico lista tipo/emisora/
  fechas/días/boleta/estado, no diagnóstico.
- NO nuevos permisos: se reutiliza `expediente.ver` + alcance de población.
- NO tocar los reportes institucionales existentes ni el tablero.

## Restricciones

- .NET 10 Minimal API, EF Core + Npgsql + PostgreSQL con RLS multi-tenant (doble barrera: toda consulta filtra
  `InstitucionId == inst` además de RLS). Migraciones por EF (no `EnsureCreated`). — Este incremento **no agrega
  columnas ni migraciones**: solo lee datos existentes.
- Encoding: strings `.cs` y backticks `.ts` con escapes `\uXXXX` (sin tildes literales); `.md`/`.json` con tildes
  reales; templates `.html` externos de Angular permiten tildes literales.
- No hay Central Package Management: ClosedXML se declara con `Version` inline en
  `backend/src/Gente360.Infraestructura/Gente360.Infraestructura.csproj` (donde ya vive QuestPDF 2026.8.0).

## Enfoques considerados

1. **Extender `IReportesConsulta` (institución-wide) con un método por persona.** Rechazado: esa interfaz es por
   institución/año y su implementación arma agregados; mezclar un histórico por persona ensucia su responsabilidad.
2. **Generar XLS/PDF en el endpoint a partir de las consultas por-persona existentes dispersas**
   (`INombramientoRepositorio`, `IAtestadoRepositorio`, `ISaldoVacacionesServicio`, `db.Incapacidades`). Rechazado:
   el endpoint quedaría con lógica de negocio (cálculo de duración, consolidación) difícil de probar aislada.
3. **(Elegido) Consulta nueva `IExpedienteHistoricoConsulta` por persona + dos generadores con interfaz en Dominio.**
   Sigue el patrón establecido (repo/consulta en Infraestructura devolviendo DTOs de Dominio; generador con interfaz
   en Dominio, impl en Infraestructura, registro scoped en `Program.cs`; endpoint bajo un `*Endpoints.cs`). La
   consulta es testeable aislada; los generadores se prueban con el patrón magic-number+tamaño ya usado para PDF.

## Diseño (lo decidido)

### Consulta por persona (Dominio + Infraestructura)
- `backend/src/Gente360.Dominio/Reportes/IExpedienteHistoricoConsulta.cs`:
  `Task<ExpedienteHistorico> ObtenerAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)`.
- DTO `ExpedienteHistorico` en `backend/src/Gente360.Dominio/Reportes/ExpedienteHistoricoDtos.cs`:
  - Encabezado: `Identificacion`, `NombreCompleto`, `DateOnly Corte`.
  - `IReadOnlyList<NombramientoHistorico>`: `Puesto, Clase, Especialidad?, Unidad?, Jornada, Condicion (string),
    NumeroAccionPersonal?, VigenciaDesde, VigenciaHasta? (null = vigente a la fecha de corte), int Anios, int Meses,
    int Dias` (duración del tramo). Más un total `DuracionTotal (Anios/Meses/Dias)`.
  - `IReadOnlyList<IncapacidadHistorica>`: `Tipo, Emisora, FechaInicio, FechaFin, int Dias, Boleta, Estado`
    (misma forma que `IncapacidadesFila`, **sin** diagnóstico).
  - `IReadOnlyList<CursoReconocidoHistorico>`: `TipoAtestado ("Grado"|"Capacitacion"), Descripcion (título/nombre),
    Entidad?, FechaReconocimiento?, int? AnioReconocimiento, FechaVencimiento?, EstadoVerificacion (string)`.
  - Vacaciones: `IReadOnlyList<PeriodoVacacionesHistorico>` (`AnioOrdinal, FechaInicio, FechaFin?, Devengado,
    Consumido, Reintegrado, Disponible, bool Cerrado`) + `decimal TotalDisponible` + `bool TienePrograma`.
- Impl `backend/src/Gente360.Infraestructura/Reportes/ExpedienteHistoricoConsulta.cs`
  (`sealed class ExpedienteHistoricoConsulta(Gente360DbContext db, ISaldoVacacionesServicio saldos) : IExpedienteHistoricoConsulta`):
  - Encabezado desde `db.Personas` (identificación + nombre), filtrando `InstitucionId == inst`.
  - Nombramientos desde `db.Nombramientos` (filtrados por persona+institución, `OrderBy VigenciaDesde ThenBy Id`);
    duración de cada tramo con `CalculadoraAntiguedad.Calcular(VigenciaDesde, VigenciaHasta ?? corte, [])`
    (años/meses/días); total = suma de días naturales de los tramos convertida a años/meses/días (ver R-24-5).
  - Incapacidades desde `db.Incapacidades` join `db.TiposIncapacidad` (todas, por persona, orden por `FechaInicio`),
    mapeando a `IncapacidadHistorica` (sin diagnóstico).
  - Cursos reconocidos desde `db.GradosAcademicos` y `db.Capacitaciones` (por persona); `AnioReconocimiento =
    FechaReconocimiento?.Year`. Se incluyen todos (verificados y no) marcando `EstadoVerificacion`.
  - Vacaciones via `saldos.CalcularAsync(inst, personaId, corte, ct)` → `SaldoVacaciones` (reusa la lógica de devengo).
  - Registro DI scoped en `Program.cs` (junto a `IReportesConsulta`).

### Generador XLS (ClosedXML)
- Paquete **ClosedXML** (Version inline) en `Gente360.Infraestructura.csproj`.
- `backend/src/Gente360.Dominio/Reportes/IGeneradorExpedienteHistoricoXls.cs`:
  `byte[] Generar(ExpedienteHistorico datos)`.
- Impl `backend/src/Gente360.Infraestructura/Reportes/GeneradorExpedienteHistoricoXls.cs`: un `XLWorkbook` con una
  hoja de portada (encabezado + corte) y cuatro hojas: "Nombramientos", "Incapacidades", "Cursos reconocidos",
  "Vacaciones", cada una con encabezados y filas. Devuelve `byte[]` (`wb.SaveAs(stream); stream.ToArray()`).
  ClosedXML no requiere licencia.
- Registro DI scoped.

### Generador PDF (QuestPDF)
- `backend/src/Gente360.Dominio/Reportes/IGeneradorExpedienteHistoricoPdf.cs`: `byte[] Generar(ExpedienteHistorico datos)`.
- Impl `backend/src/Gente360.Infraestructura/Reportes/GeneradorExpedienteHistoricoPdf.cs`: documento QuestPDF con
  encabezado institucional + cuatro secciones como tablas. `QuestPDF.Settings.License = LicenseType.Community` en
  static ctor (patrón de los generadores existentes). Devuelve `byte[]` (`.GeneratePdf()`).
- Registro DI scoped.

### Endpoints (por persona, gateados)
- `backend/src/Gente360.Api/Endpoints/ExpedienteHistoricoEndpoints.cs` (`MapExpedienteHistorico`):
  - `GET /personas/{id}/expediente/historico` → JSON (preview del DTO).
  - `GET /personas/{id}/expediente/historico.xlsx` → `Results.File(bytes,
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileDownloadName: "expediente-historico-{id}.xlsx")`.
  - `GET /personas/{id}/expediente/historico.pdf` → `Results.File(bytes, "application/pdf",
    fileDownloadName: "expediente-historico-{id}.pdf")`.
  - Gate (patrón `VacacionesEndpoints`): `.RequireAuthorization()`, `ActorConPermiso(http, ctx, "expediente", "ver", ct)`
    + `AlcanceHelper.EnAlcanceAsync(...)` (alcance de población); institución desde `ContextoInstitucionPeticion`,
    corte por defecto `IReloj.HoyCR()`.
  - Mapear en `Program.cs` donde se mapean los demás endpoints.

### Frontend
- `frontend/src/app/core/api/expediente.api.ts`: dos métodos que usan `ApiService.descargar`:
  `descargarHistoricoXls(personaId)` → `/personas/{id}/expediente/historico.xlsx`, y `descargarHistoricoPdf(personaId)`.
- Botones "Descargar hoja de servicios · XLS / PDF" en la pantalla del expediente
  (`frontend/src/app/features/.../expediente.html` + `.ts`), visibles donde ya se muestra el expediente de la persona.

## Rulings

- **R-24-1** El reporte es **por persona** (hoja de servicios), no institución-wide. *Costo si mal:* habría que añadir
  una variante institucional; reversible (el reporte institucional ya existe en parte).
- **R-24-2** Gate `expediente.ver` + alcance de población (patrón `VacacionesEndpoints`), **no** `reportes.ver`.
  *Costo si mal:* un rol con `reportes.ver` pero sin `expediente.ver` no podría bajarlo; ajustable.
- **R-24-3** El histórico **no** incluye diagnóstico de incapacidad (confidencial, Inc 18). *Costo si mal:* faltaría un
  dato; se puede agregar detrás del gate de confidencialidad después.
- **R-24-4** ClosedXML en `Gente360.Infraestructura.csproj` con `Version` inline (no hay CPM); el implementador fija
  una versión estable concreta. *Costo si mal:* dependencia nueva; MIT, estándar.
- **R-24-5** "Cantidad de tiempo" por nombramiento = duración de `VigenciaDesde` a `VigenciaHasta ?? corte` vía
  `CalculadoraAntiguedad.Calcular(desde, hasta, [])` (años/meses/días); tramo abierto hasta la fecha de corte.
  El total suma los días naturales de los tramos. *Costo si mal:* otra definición de "tiempo"; ajustable.
- **R-24-6** Se waivea el hard-gate de brainstorming: el alcance V4 está aprobado en el roadmap y el usuario pidió
  "desarrolle sin detenerse". *Costo si mal:* una decisión de alcance podría no ser la deseada; el usuario revisa el PR.

## Lo que queda al implementador

- Firmas exactas de `AlcanceHelper.EnAlcanceAsync`, `ActorConPermiso` y los campos reales de `Persona`
  (identificación/nombre) — leerlas del código y seguir el patrón de `VacacionesEndpoints`.
- Versión concreta y estable de ClosedXML.
- Estilo visual del PDF/XLS (encabezados, anchos de columna) — coherente con los generadores existentes.
