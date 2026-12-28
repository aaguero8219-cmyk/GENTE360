# Mejoras al módulo de Asistencia — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extender el módulo de asistencia (Inc 15) con geocerca suave + ubicación de la marca, un detector programado con notificaciones híbridas, justificaciones ampliadas con aprobación de una etapa (respetando delegación), y un rediseño de las pantallas.

**Architecture:** Se extiende el módulo existente, no se rehace. Backend .NET 10 (dominio + repos + Minimal API) con PostgreSQL y RLS nativa por institución; frontend Angular 22 standalone + signals. El detector se engancha al `NotificacionesWorker` existente (pase de eventos + pase diario) y persiste un snapshot del día (`dia_asistencia`) que ancla notificaciones y alimenta las lecturas. La `CalculadoraAsistencia` sigue siendo la única fuente de verdad del cálculo.

**Tech Stack:** C# .NET 10, EF Core 10, Npgsql/PostgreSQL (RLS), Minimal API; Angular 22 (signals, standalone); pruebas backend xUnit + Testcontainers, frontend `ng test` (Vitest).

**Spec:** `docs/superpowers/specs/2026-12-23-asistencia-mejoras-design.md`

## Global Constraints

- **RLS en toda tabla nueva:** columna `institucion_id`; en la migración, por cada tabla: `ALTER TABLE <t> ENABLE ROW LEVEL SECURITY;`, `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);`, `GRANT SELECT, INSERT, UPDATE, DELETE ON <t> TO gente360_app;`. Tabla append-only → GRANT solo `SELECT, INSERT`.
- **Toda tabla nueva con `institucion_id`** se agrega a `TablasSinSembrar` en `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs` (o se siembra en `DatosDosInstituciones`), o el test de aislamiento falla.
- **Doble barrera:** cada consulta de repositorio filtra `InstitucionId == inst` además de confiar en la RLS.
- **FK multi-tenant:** FK compuestas `HasForeignKey(new { x.XId, x.InstitucionId }).HasPrincipalKey(new { Id, InstitucionId }).OnDelete(Restrict)` (las FK no respetan RLS; se fuerza misma institución), igual que el resto de asistencia.
- **Encoding:** strings de C# sin tildes/ñ literales → `\uXXXX`. Plantillas `.html` y comentarios XML-doc pueden llevar tildes. `.md`/`.json` con tildes reales.
- **Hora de Costa Rica = UTC-6 fijo** (sin horario de verano), como `CalculadoraAsistencia` y el worker.
- **Marca append-only:** el rol de la app conserva solo `SELECT`/`INSERT` sobre `marca`; las columnas de ubicación se llenan al insertar.
- **Step-up** preservado en la aprobación (`IVerificadorStepUp`, entidad `"asistencia"`).
- **Worker:** todo trabajo de fondo nuevo se engancha al `NotificacionesWorker` existente (scope con tenant fijado por institución). No se crea otro `BackgroundService`.
- **Migraciones EF Core** en `backend/src/Gente360.Infraestructura/Migraciones/`, aplicables con `dotnet ef migrations script --idempotent` (nunca `--no-build`).
- **DI manual** en `backend/src/Gente360.Api/Program.cs` (una línea `AddScoped` por servicio, nombres calificados), siguiendo el patrón de las líneas 80-110.

## Review Focus

- **Marca sin permiso de ubicación** (lat/long nulos): la marca se registra igual como "sin ubicación" (`DentroDelSitio = null`), nunca falla ni se rechaza. → Tarea 3.
- **Persona sin sitio asignado:** la geocerca no se evalúa (`SitioTrabajoId = null`, `DentroDelSitio = null`); nunca se marca falsamente "fuera". → Tareas 1, 3.
- **Worker caído varios días / reproceso del mismo día:** el pase diario rellena los días cerrados sin snapshot y NO duplica notificaciones ni filas (dedup `ClaveDedup` + upsert por `(persona, fecha)`). → Tareas 8, 9, 10.
- **Aislamiento multiinstitución de las tablas nuevas** (`sitio_trabajo`, `asignacion_sitio`, `dia_asistencia`, `motivo_asistencia`): la RLS impide ver filas de otra institución sin filtro de aplicación. → Tareas 1, 4, 8 (NoFugaTests).
- **Aprobación — delegado fuera de ventana / jefe sobre su propia solicitud:** un delegado NO vigente no autoriza; la solicitud de una jefatura sobre sí misma escala a RH (no un 409 que la deje huérfana); unidad sin jefatura la resuelve RH. → Tarea 7.

---

## Task 1: Catálogo de sitios de trabajo + asignación (datos de geocerca)

**Files:**
- Create: `backend/src/Gente360.Dominio/Asistencia/SitioTrabajo.cs`, `AsignacionSitio.cs`, `ISitioTrabajoRepositorio.cs`, `IAsignacionSitioRepositorio.cs`, `IResolutorSitio.cs`
- Create: `backend/src/Gente360.Infraestructura/Asistencia/SitioTrabajoRepositorio.cs`, `AsignacionSitioRepositorio.cs`, `ResolutorSitio.cs`
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_AsistenciaSitioTrabajo.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + bloque fluent en `ConfigurarAsistencia`)
- Modify: `backend/src/Gente360.Api/Program.cs` (DI); `backend/src/Gente360.Api/Endpoints/AsistenciaConfigEndpoints.cs` (endpoints de sitios)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs` (`TablasSinSembrar` += `sitio_trabajo`, `asignacion_sitio`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/SitioTrabajoTests.cs`

**Interfaces:**
- Produces:
  - `class SitioTrabajo { long Id; long InstitucionId; string Nombre; double Latitud; double Longitud; int RadioMetros; bool Activo = true; }`
  - `class AsignacionSitio { long Id; long InstitucionId; long SitioTrabajoId; long? UnidadId; long? PersonaId; DateOnly VigenciaDesde; DateOnly? VigenciaHasta; }` (exactamente uno de `UnidadId`/`PersonaId` no nulo; vigencia semiabierta `[Desde, Hasta)`)
  - `ISitioTrabajoRepositorio`: `Task<IReadOnlyList<SitioTrabajo>> ListarAsync(long inst, ct)`, `Task<SitioTrabajo?> ObtenerAsync(long inst, long id, ct)`, `Task<SitioTrabajo> CrearAsync(long inst, SitioTrabajo s, ct)`, `Task<bool> ActualizarAsync(long inst, long id, string nombre, double lat, double lng, int radio, bool activo, ct)`
  - `IAsignacionSitioRepositorio`: `Task<AsignacionSitio?> VigentePorPersonaAsync(long inst, long personaId, DateOnly fecha, ct)`, `Task<AsignacionSitio?> VigentePorUnidadAsync(long inst, long unidadId, DateOnly fecha, ct)`, `Task<AsignacionSitio> AsignarAsync(long inst, AsignacionSitio datos, ct)`
  - `IResolutorSitio`: `Task<SitioTrabajo?> SitioEfectivoAsync(long inst, long personaId, long? unidadId, DateOnly fecha, ct)` — override de persona vigente si existe; si no, el de su unidad; si no, `null`.
- Consumes: `Gente360DbContext`; patrón de repos de asistencia.

- [ ] **Step 1: Escribir el test de aislamiento + CRUD + resolución**

```csharp
// SitioTrabajoTests.cs (IClassFixture<PostgresFixture>)
[Fact] public async Task Crea_y_lista_sitios_de_su_institucion();
[Fact] public async Task Resolutor_prefiere_override_de_persona_sobre_el_de_unidad();
[Fact] public async Task Resolutor_devuelve_null_cuando_no_hay_asignacion();
[Fact] public async Task Rls_no_deja_ver_sitios_de_otra_institucion();
```

- [ ] **Step 2: Ejecutar y ver fallar** — `dotnet test --filter SitioTrabajoTests` → FAIL (tipos no existen).
- [ ] **Step 3: Implementar entidades, DbContext (tablas `sitio_trabajo`, `asignacion_sitio`, ids `IdentityAlwaysColumn`, FK compuestas a institución/unidad/persona, índices por `(InstitucionId, …, VigenciaDesde)`), repos (doble barrera, vigencia semiabierta) y `ResolutorSitio`.**
- [ ] **Step 4: Migración `AsistenciaSitioTrabajo`** con el bloque RLS+GRANT (completo, ambas tablas) del patrón de Global Constraints. Sin siembra de permiso (reusa `asistencia.configurar`). Agregar ambas tablas a `TablasSinSembrar`.
- [ ] **Step 5: Endpoints de config** en `AsistenciaConfigEndpoints` (`GET/POST /asistencia/config/sitios`, `PUT /asistencia/config/sitios/{id}`, `POST /asistencia/config/sitios/{id}/asignar`), todos con `asistencia.configurar`. DI en `Program.cs`.
- [ ] **Step 6: Ejecutar tests** → PASS. **Commit:** `feat(asistencia): catalogo de sitios de trabajo y asignacion`

---

## Task 2: Evaluador de geocerca (dominio puro)

**Files:**
- Create: `backend/src/Gente360.Dominio/Asistencia/EvaluadorGeocerca.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/Asistencia/EvaluadorGeocercaTests.cs`

**Interfaces:**
- Produces: `static class EvaluadorGeocerca` con
  `static double DistanciaMetros(double lat1, double lng1, double lat2, double lng2)` (Haversine) y
  `static bool? DentroDelSitio(double? lat, double? lng, SitioTrabajo? sitio)` → `null` si falta ubicación o sitio; si no, `DistanciaMetros <= sitio.RadioMetros`.

- [ ] **Step 1: Escribir tests unitarios** (sin DB): punto en el centro → dentro; a `radio+50 m` → fuera; lat/long nulos → `null`; sitio nulo → `null`; dos coordenadas conocidas de CR → distancia dentro de ±1%.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** Haversine (radio terrestre 6 371 000 m) y `DentroDelSitio`.
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): evaluador de geocerca (haversine)`

---

## Task 3: Ubicación en la marca

**Files:**
- Modify: `backend/src/Gente360.Dominio/Asistencia/Marca.cs` (+ `double? Latitud; double? Longitud; int? ExactitudMetros; long? SitioTrabajoId; bool? DentroDelSitio;`)
- Modify: `Gente360DbContext.cs` (mapear columnas nuevas de `marca`); `IMarcaRepositorio`/`MarcaRepositorio` (el `RegistrarAsync` ya recibe la `Marca` completa — sin cambio de firma)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_AsistenciaMarcaUbicacion.cs` (AddColumn, columnas nullable)
- Modify: `backend/src/Gente360.Api/Endpoints/MisAsistenciaEndpoints.cs` (DTO `MarcaAlta` += `Latitud/Longitud/ExactitudMetros`; resolver sitio efectivo + evaluar geocerca antes de insertar)
- Modify: `frontend/src/app/core/api/asistencia.api.ts` (`marcar(tipo, origen, ubicacion?)` envía lat/long/exactitud)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/MarcaTests.cs` (ampliar)

**Interfaces:**
- Consumes: `IResolutorSitio`, `EvaluadorGeocerca` (Tareas 1, 2); la unidad de la persona sale de `db.Personas` (patrón `ResolutorDestinatarios.UnidadDePersonaAsync`).

- [ ] **Step 1: Tests** — marca con ubicación dentro del sitio → `DentroDelSitio=true`, `SitioTrabajoId` fijado; a `radio+100 m` → `false`; sin lat/long → `DentroDelSitio=null`, marca igual creada; persona sin sitio asignado → `SitioTrabajoId=null`, `DentroDelSitio=null`.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Migración** `AsistenciaMarcaUbicacion` (5 columnas nullable en `marca`; sin re-emitir RLS). Mapear en el DbContext.
- [ ] **Step 4: Implementar** en el handler de `POST /me/asistencia/marcas`: resolver sitio efectivo (persona + su unidad, fecha de hoy CR), evaluar geocerca, poblar la `Marca` y persistir. La marca nunca se rechaza por ubicación.
- [ ] **Step 5: Frontend** — `marcar()` pide `navigator.geolocation` (si el usuario niega o falla, envía sin ubicación) y manda los campos al API.
- [ ] **Step 6: Ejecutar** backend tests → PASS. **Commit:** `feat(asistencia): la marca guarda ubicacion y evalua geocerca suave`

---

## Task 4: Justificaciones ampliadas — dominio y persistencia

**Files:**
- Modify: `backend/src/Gente360.Dominio/Asistencia/Enums.cs` (`TipoSolicitudAsistencia` += `JustificacionTardia, JustificacionSalidaTemprana`)
- Modify: `SolicitudAsistencia.cs` (+ `long? MotivoId`)
- Create: `backend/src/Gente360.Dominio/Asistencia/MotivoAsistencia.cs`, `IMotivoAsistenciaRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Asistencia/MotivoAsistenciaRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_AsistenciaMotivo.cs` (tabla `motivo_asistencia` con RLS + AddColumn `motivo_id` nullable en `solicitud_asistencia`)
- Modify: `Gente360DbContext.cs`, `Program.cs` (DI), `AsistenciaConfigEndpoints.cs` (CRUD motivos), `NoFugaTests.cs` (`TablasSinSembrar += motivo_asistencia`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/MotivoAsistenciaTests.cs`

**Interfaces:**
- Produces:
  - `class MotivoAsistencia { long Id; long InstitucionId; string Nombre; string AplicaA; bool Activo = true; }` (`AplicaA` = CSV de tipos a los que aplica, p. ej. `"JustificacionTardia,JustificacionAusencia"`)
  - `IMotivoAsistenciaRepositorio`: `ListarAsync(long inst, ct)`, `ObtenerAsync(long inst, long id, ct)`, `CrearAsync(long inst, MotivoAsistencia m, ct)`, `ActualizarAsync(long inst, long id, string nombre, string aplicaA, bool activo, ct)`
  - `TipoSolicitudAsistencia` ahora con 4 valores (persistido como string → agregar valores es seguro).

- [ ] **Step 1: Tests** — crea/lista motivos de la institución; RLS aísla `motivo_asistencia`; un `SolicitudAsistencia` persiste y recupera `MotivoId`.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** entidad + repo + enum + `MotivoId`; DbContext (tabla, enum `AplicaA` como string, FK a institución); migración (RLS/GRANT completo para `motivo_asistencia`; AddColumn `motivo_id`). Agregar a `TablasSinSembrar`.
- [ ] **Step 4: Endpoints** `GET/POST /asistencia/config/motivos`, `PUT /asistencia/config/motivos/{id}` (permiso `asistencia.configurar`). DI.
- [ ] **Step 5: Ejecutar** → PASS. **Commit:** `feat(asistencia): tipos de justificacion, catalogo de motivos y motivo en la solicitud`

---

## Task 5: La calculadora reconoce las nuevas justificaciones

**Files:**
- Modify: `backend/src/Gente360.Dominio/Asistencia/ResultadoDia.cs` (+ `bool Justificado = false`)
- Modify: `backend/src/Gente360.Dominio/Asistencia/CalculadoraAsistencia.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/CalculadoraAsistenciaTests.cs` (ampliar)

**Interfaces:**
- Consumes: `solicitudes.AprobadasDelDiaAsync` (ya existe); `TipoSolicitudAsistencia` ampliado (Tarea 4).
- Produces: `ResultadoDia.Justificado = true` cuando el día es `Tardia`/`TardiaYSalidaTemprana` y hay `JustificacionTardia` aprobada; o `SalidaTemprana`/`TardiaYSalidaTemprana` y hay `JustificacionSalidaTemprana` aprobada. El `Estado` NO cambia; solo se marca justificado. Fuente única de verdad: `/asistencia/equipo` y `/reportes/resumen` ya la llaman en vivo.

- [ ] **Step 1: Tests de la calculadora** — tardía con `JustificacionTardia` aprobada → `Estado=Tardia`, `Justificado=true`; salida temprana con su justificación → `Justificado=true`; sin justificación → `Justificado=false`; `TardiaYSalidaTemprana` con solo una de las dos → `Justificado=false` (ambas excepciones deben estar justificadas).
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** la marca `Justificado` al final de `CalcularDiaAsync`, leyendo las aprobadas del día que ya se consultan.
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): la calculadora marca el dia como justificado por tardia o salida temprana`

---

## Task 6: Crear justificaciones (autoservicio) + adjuntos

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/MisAsistenciaEndpoints.cs` (DTO `SolicitudAlta` += `Tipo` (4 valores), `MotivoId?`; validar combinación tipo/horas; adjuntos vía Documentos)
- Modify: `frontend/src/app/features/asistencia/mis-solicitudes/mis-solicitudes.ts` (+ `.html`) y `core/api/asistencia.api.ts` (`crearSolicitud` con tipo + motivo; subir adjunto)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/MisAsistenciaEndpointsTests.cs` (ampliar); `frontend/.../mis-solicitudes.spec.ts`

**Interfaces:**
- Consumes: mecanismo de **Documentos** existente (`EntidadTipo="solicitudasistencia"`, `EntidadId=<id>`) — reusar el servicio/endpoint de adjuntos del expediente (confirmar su firma al implementar y seguir su patrón).

- [ ] **Step 1: Tests** — crear `JustificacionTardia` con `MotivoId` → 200, persiste tipo y motivo (sin horas propuestas); `CorreccionMarca` sin `HoraEntradaPropuesta` ni `HoraSalidaPropuesta` → 400; `JustificacionTardia`/`JustificacionSalidaTemprana`/`JustificacionAusencia` sin `MotivoId` → 400; motivo cuyo `AplicaA` no incluye el tipo → 400; adjuntar un documento a la solicitud → queda ligado por entidad.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** validación por tipo en el endpoint: `CorreccionMarca` exige al menos una hora propuesta (`HoraEntradaPropuesta`/`HoraSalidaPropuesta`); `JustificacionTardia`, `JustificacionSalidaTemprana` y `JustificacionAusencia` exigen `MotivoId` (no horas); `MotivoId` validado contra `AplicaA`; enlazar adjuntos.
- [ ] **Step 4: Frontend** — formulario con los 4 tipos, selector de motivo (filtrado por `AplicaA`), carga de adjunto; `.spec.ts` del componente.
- [ ] **Step 5: Ejecutar** backend + `ng test` del componente → PASS. **Commit:** `feat(asistencia): justificaciones de tardia/salida/ausencia/correccion con motivo y adjunto`

---

## Task 7: Aprobación aditiva con delegación

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/AsistenciaEndpoints.cs` (handler de resolver: tras el gate actual de alcance/permiso, aceptar también al delegado vigente de la jefatura inmediata)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/ResolucionAsistenciaTests.cs` (ampliar)

**Interfaces:**
- Consumes: `IJefaturaUnidadRepositorio.VigenteAsync(inst, unidadId, fecha, ct)` (jefatura inmediata de la unidad del solicitante) e `IDelegacionRepositorio.VigentesDeDeleganteAsync(inst, deleganteId, fecha, ct)` (delegados vigentes de esa jefatura; filtrar `Alcance=Todos` o `PorTramite` con `TipoTramite="asistencia"`). Ambos repos ya registrados en DI; inyectar en el endpoint.
- **Decisión (aditiva):** se conserva TODO el gate actual (`asistencia.resolver` + `IAlcancePoblacion` + RH resuelve unidad sin jefatura + la auto-solicitud de la jefatura escala a RH + separación de deberes 409). La delegación solo AMPLÍA quién puede resolver; no quita reglas.

- [ ] **Step 1: Tests** — el delegado vigente de la jefatura de la unidad del solicitante PUEDE aprobar; un delegado con vigencia fuera de la fecha NO (404/403); se conserva: unidad sin jefatura la resuelve RH; jefe sobre su propia solicitud escala a RH (no 409); separación de deberes sigue dando 409; step-up sigue exigido al aprobar.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** la ampliación: si el actor no pasa el gate actual, verificar si es delegado vigente de la jefatura inmediata del solicitante y, de serlo, autorizar (sin tocar step-up ni separación de deberes).
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): el delegado vigente de la jefatura puede resolver, conservando el gate actual`

---

## Task 8: Día de asistencia persistido (snapshot)

**Files:**
- Create: `backend/src/Gente360.Dominio/Asistencia/DiaAsistencia.cs`, `IDiaAsistenciaRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Asistencia/DiaAsistenciaRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_AsistenciaDiaSnapshot.cs` (tabla `dia_asistencia` con RLS)
- Modify: `Gente360DbContext.cs`, `Program.cs` (DI), `NoFugaTests.cs` (`TablasSinSembrar += dia_asistencia`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/DiaAsistenciaTests.cs`

**Interfaces:**
- Produces:
  - `class DiaAsistencia { long Id; long InstitucionId; long PersonaId; DateOnly Fecha; EstadoDia Estado; TimeOnly? HoraEntradaEfectiva; TimeOnly? HoraSalidaEfectiva; int? MinutosTarde; int? MinutosSalidaTemprana; bool Justificado; string? Cobertura; DateTimeOffset Procesado; }` (único por `(InstitucionId, PersonaId, Fecha)`)
  - `IDiaAsistenciaRepositorio`: `Task UpsertAsync(long inst, DiaAsistencia d, ct)` (inserta o actualiza por la clave única), `Task<DiaAsistencia?> ObtenerAsync(long inst, long personaId, DateOnly fecha, ct)`, `Task<IReadOnlyList<DiaAsistencia>> DeRangoAsync(long inst, IReadOnlyCollection<long> personaIds, DateOnly desde, DateOnly hasta, ct)`.

- [ ] **Step 1: Tests** — upsert crea y luego actualiza la misma fila (no duplica); RLS aísla `dia_asistencia`; `DeRangoAsync` trae solo de la institución y rango.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** entidad + repo (upsert con índice único `(InstitucionId, PersonaId, Fecha)`; `Estado` y enum como string) + DbContext + migración RLS/GRANT. Agregar a `TablasSinSembrar`.
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): snapshot persistido del dia de asistencia`

---

## Task 9: Detector + notificaciones al funcionario (pase de eventos)

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorAsistencia.cs`
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (tipos nuevos del funcionario), `GeneradorEventos.cs` (fix ruta `/asistencia/bandeja` → `/asistencia/solicitudes`)
- Modify: `backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs` (invocar `GeneradorAsistencia.GenerarEventosAsync` en el pase de eventos)
- Modify: `Program.cs` (DI del generador); puede requerir un método repo para enumerar personas activas con jornada vigente en una fecha (agregar a `IAsignacionJornadaRepositorio`: `Task<IReadOnlyList<long>> PersonasConJornadaAsync(long inst, DateOnly fecha, ct)`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/DetectorAsistenciaTests.cs`

**Interfaces:**
- Consumes: `CalculadoraAsistencia` (fuente de verdad), `IDiaAsistenciaRepositorio.UpsertAsync`, `INotificacionRepositorio.CrearSiAusenteAsync`, `IEntregaRepositorio.EncolarAsync`, `ResolutorDestinatarios` (reglas `PersonaDeLaEntidad`). Jornada esperada + tolerancia para "entrada vencida" desde `asignaciones.VigenteAsync` + `jornadas.DiasAsync`/`ObtenerAsync`.
- Produces: tipos nuevos en el catálogo, destino `[Persona]`, canales `[Push]` (in-app implícito):
  - `asistencia_marca_entrada_faltante` (hoy, tras hora de entrada + tolerancia sin marca), `asistencia_marca_salida_faltante` (día cerrado sin salida), `asistencia_tardia`, `asistencia_salida_temprana`, `asistencia_ausencia_injustificada`. Dedup `asist:<tipo>:<personaId>:<fecha>`.
- **Alcance del pase de eventos:** evalúa el día de HOY de las personas activas con jornada vigente, persiste su `DiaAsistencia` y emite los tipos del funcionario que correspondan. `EntidadTipo="diaasistencia"` / `EntidadId=<id del snapshot>` para que `ResolutorDestinatarios` resuelva `PersonaDeLaEntidad` (agregar el caso `"diaasistencia"` en `ResolutorDestinatarios.SujetoAsync`).

- [ ] **Step 1: Tests** (invocando `GeneradorAsistencia.GenerarEventosAsync` directo, como los tests del worker) — persona que marcó tarde hoy → se crea `asistencia_tardia` al funcionario y se persiste el snapshot; correr dos veces NO duplica (dedup); persona sin marca tras la hora de entrada + tolerancia → `asistencia_marca_entrada_faltante`; antes de esa hora → no se emite; aislamiento por institución.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** el generador + el caso `"diaasistencia"` en el resolutor + los tipos del catálogo + `PersonasConJornadaAsync`; enganchar en el pase de eventos del worker; corregir la ruta rota.
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): detector de excepciones y avisos al funcionario casi en tiempo real`

---

## Task 10: Resumen diario a la jefatura (pase diario)

**Files:**
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorAsistencia.cs` (+ `GenerarResumenJefaturaAsync(long inst, DateOnly hoy, DateTimeOffset ahora, ct)` y el relleno de días cerrados sin snapshot)
- Modify: `CatalogoTiposNotificacion.cs` (tipo `asistencia_resumen_jefatura`, destino `[Jefe]`, canal `[Correo]`); `NotificacionesWorker.cs` (invocar en el pase diario, junto a `GeneradorDigest`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/ResumenJefaturaTests.cs`

**Interfaces:**
- Consumes: `IDiaAsistenciaRepositorio.DeRangoAsync`, el árbol de unidades (`db.Unidades`, patrón de `GeneradorDigest`), `ResolutorDestinatarios` (regla `JefaturaUnidad`).
- Produces: **UNA** notificación por jefe por día, `Tipo="asistencia_resumen_jefatura"`, que cuenta las excepciones **no justificadas** del equipo (tardías, ausencias injustificadas, salidas tempranas, marcas fuera de sitio; un día con `Justificado=true` para su excepción no se cuenta), `Ruta="/asistencia/equipo"`, dedup `asistdigest:<jefeUsuario>:<fecha>` (misma forma que `GeneradorDigest`). NO una por persona ni por tipo.
- **Relleno:** el pase diario procesa el día recién cerrado y, por cada persona activa con jornada, hace upsert del snapshot de los días cerrados que aún no lo tengan (ventana acotada, p. ej. últimos 7 días), disparando avisos pendientes sin duplicar (dedup).

- [ ] **Step 1: Tests** — un equipo con 2 tardías y 1 ausencia → el jefe recibe UNA notificación que cuenta 3 excepciones; correr dos veces el mismo día NO duplica; un día cerrado sin snapshot se rellena en el pase diario; aislamiento por institución; jefatura sin excepciones en su equipo → no recibe notificación.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** la agregación por jefe + el relleno acotado; enganchar en el pase diario del worker.
- [ ] **Step 4: Ejecutar** → PASS. **Commit:** `feat(asistencia): resumen diario de excepciones a la jefatura`

---

## Task 11: Rediseño — Marcar

**Files:**
- Modify: `frontend/src/app/features/asistencia/marcar/marcar-pagina.ts`, `marcar/marcar.ts` (+ plantillas), `marcar/marcar.spec.ts`
- Modify: `core/api/asistencia.api.ts` si hace falta exponer el estado del día de hoy (reusa `miAsistencia(hoy, hoy)`)

**Interfaces:**
- Consumes: `miAsistencia()` (estado del día + marcas), `marcar()` con ubicación (Tarea 3).

- [ ] **Step 1: Tests de componente** — sin `PersonaId` ligado, los botones quedan deshabilitados y se muestra el mensaje; con jornada, se muestra el horario esperado y el estado del día; tras marcar entrada, el botón de entrada se bloquea (anti-doble-marca); el estado de ubicación refleja dentro/fuera/sin ubicación.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** reloj en vivo (signal), horario esperado + tolerancia, tarjeta de estado del día, estado de ubicación, deshabilitar sin persona, responsive (listo para móvil), prevención de doble marca. Identidad Gente 360; quitar estilos en línea.
- [ ] **Step 4: Ejecutar `ng test`** del componente → PASS. **Commit:** `feat(asistencia): rediseno de la pantalla de marcar`

---

## Task 12: Rediseño — Asistencia del equipo

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/AsistenciaEndpoints.cs` (`/asistencia/equipo` sirve desde el snapshot `dia_asistencia` + incluye ubicación y `Justificado`)
- Modify: `frontend/src/app/features/asistencia/equipo/equipo-asistencia.ts` (+ plantilla, `.spec.ts`); `core/api/asistencia.api.ts` (tipos ampliados)
- Test: backend `ReporteAsistenciaTests.cs` (ampliar) + `equipo-asistencia.spec.ts`

**Interfaces:**
- Consumes: `IDiaAsistenciaRepositorio.DeRangoAsync`; marcas del día con ubicación para el drill-down.

- [ ] **Step 1: Tests** — backend: `/asistencia/equipo` devuelve el estado desde el snapshot con día de semana, `Justificado` y totales; front: se pinta la leyenda de colores, los totales por persona, el estado vacío guía cuando no hay jornadas, y una celda abre el detalle (marcas + ubicación + estado + justificación).
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** endpoint (lee snapshot; cae a la calculadora en vivo solo para el día de hoy aún no procesado) + rediseño del componente (columnas con día de semana, leyenda, totales, drill-down, estado vacío).
- [ ] **Step 4: Ejecutar** backend + `ng test` → PASS. **Commit:** `feat(asistencia): rediseno de la asistencia del equipo con snapshot, totales y detalle`

---

## Task 13: Rediseño — Bandeja de solicitudes

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/AsistenciaEndpoints.cs` (`/asistencia/solicitudes` devuelve pendientes + histórico y el contexto del día: marcas reales, estado calculado, jornada, ubicación + distancia, adjuntos)
- Modify: `frontend/src/app/features/asistencia/bandeja/bandeja-asistencia.ts` (+ plantilla, `.spec.ts`); `core/api/asistencia.api.ts`
- Test: backend `ResolucionAsistenciaTests.cs`/bandeja (ampliar) + `bandeja-asistencia.spec.ts`

**Interfaces:**
- Consumes: `CalculadoraAsistencia`/snapshot para el estado del día de la solicitud; marcas con ubicación (Tarea 3); adjuntos (Tarea 6).

- [ ] **Step 1: Tests** — la bandeja lista pendientes y, con filtro, histórico (resueltas); al abrir una solicitud se ve el contexto (marcas reales del día, estado, jornada, ubicación + distancia, adjuntos); aprobar/rechazar sigue funcionando con step-up.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** el endpoint ampliado (contexto por solicitud) + rediseño del componente con la tarjeta de contexto, diferenciado de la vista del funcionario.
- [ ] **Step 4: Ejecutar** backend + `ng test` → PASS. **Commit:** `feat(asistencia): bandeja con historico y contexto real al resolver`

---

## Task 14: Rediseño — Jornadas, config de sitios y navegación

**Files:**
- Modify: `frontend/src/app/features/parametrizacion/jornadas/jornadas.ts` (+ `jornadas.html`, `jornadas.spec.ts`) — "aplicar a L–V"/copiar, aclarar/ocultar almuerzo, y sección nueva de **sitios de trabajo** (CRUD + asignación por unidad/persona) contra los endpoints de la Tarea 1
- Modify: `frontend/src/app/shared/layout/shell.ts` (diferenciar las dos entradas "Solicitudes de asistencia" → "Solicitudes del equipo" vs "Mis solicitudes"; gating por permiso en autoservicio)
- Modify: `frontend/src/app/app.routes.ts` (guards faltantes donde aplique)
- Modify: `core/api/asistencia.api.ts` (métodos de sitios: listar/crear/actualizar/asignar)
- Test: `jornadas.spec.ts`

**Interfaces:**
- Consumes: endpoints de sitios (Tarea 1).

- [ ] **Step 1: Tests de componente** — "aplicar a L–V" copia el horario a los días hábiles; se puede crear un sitio (nombre, centro, radio) y asignarlo a una unidad/persona; el menú muestra etiquetas distintas para las dos bandejas.
- [ ] **Step 2: Ejecutar y ver fallar** → FAIL.
- [ ] **Step 3: Implementar** las mejoras de jornadas + la sección de sitios + los cambios de `shell.ts`/`app.routes.ts`. Identidad Gente 360.
- [ ] **Step 4: Ejecutar `ng test`** → PASS. **Commit:** `feat(asistencia): jornadas con atajos, configuracion de sitios y navegacion diferenciada`

---

## Notas de cierre

- Permisos: todo reusa `asistencia.marcar/ver/resolver/configurar`. No se crean recursos nuevos. El otorgamiento a roles reales por institución es configuración de negocio (no fabricar en producción).
- Al desplegar: aplicar las migraciones nuevas con `dotnet ef migrations script --idempotent` (compilando, sin `--no-build`) a QA (`gente360-pg-qa` :5433) y prod (`gente360-pg-prod` :5434), y verificar RLS + política + GRANT en las tablas nuevas, igual que en incrementos anteriores.
