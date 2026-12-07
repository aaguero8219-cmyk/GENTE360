# Plan de implementación — Incremento 15: Asistencia y marcación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Que cada funcionario marque entrada/salida desde la web, que el sistema derive el estado de cada día contra un horario esperado, y que concilie las ausencias con permisos, incapacidades, vacaciones y feriados ya aprobados; con jefaturas resolviendo las excepciones de su equipo.

**Architecture:** Enfoque híbrido — marcas append-only, estado diario calculado en vivo (`CalculadoraAsistencia`), y correcciones/justificaciones como filas de primera clase (`SolicitudAsistencia`) que la jefatura aprueba. Jornada por día de la semana como entidad nueva por institución, asignada a cada persona con vigencia.

**Tech Stack:** .NET 10 Minimal API + EF Core (migraciones) + PostgreSQL con RLS; xUnit + Testcontainers; Angular 22 standalone + signals.

**Spec:** `docs/superpowers/specs/2026-12-06-asistencia-marcacion-design.md`

## Global Constraints

Aplican a **todas** las tareas (copiadas del diseño §3, valores exactos):

- **Multi-tenant estricto:** toda entidad lleva `long Id` + `long InstitucionId`; config EF en `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`; FKs a otras tablas del tenant son **compuestas** `(XId, InstitucionId)` con `HasPrincipalKey(new { Id, InstitucionId })`; `HasAlternateKey(new { Id, InstitucionId })` **solo si otra tabla la referencia**.
- **Migración de cada tabla nueva:** `ALTER TABLE <t> ENABLE ROW LEVEL SECURITY;` + `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);` + `GRANT ... TO gente360_app;`.
- **Toda tabla nueva con `institucion_id` se agrega a** `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs` (prueba de no-fuga y censo de tablas sembradas/no-sembradas).
- **Migraciones EF Core**, nunca `EnsureCreated`.
- **Encoding:** en `.cs` y templates Angular (backticks) sin tildes/ñ directas → entidades Unicode (`ó`, `ñ`, …). En `.md`/`.json` tildes reales.
- **`Marca` es append-only:** `GRANT SELECT, INSERT` únicamente (patrón `movimiento_plaza`). Nunca `UPDATE`/`DELETE`.
- **Reutilizar infraestructura:** seguridad `ActorHelper.CargarAsync`, `IAutorizacion.Puede(actor, recurso, accion)`, `AlcanceHelper.EnAlcanceAsync`; tiempo `IReloj.HoyCR()` (nunca `DateTime.Now`); fechas `DateOnly`/`TimeOnly`; institución de la petición vía `ContextoInstitucionPeticion`/`ctx.InstitucionId!.Value` + filtro explícito además de RLS.
- **Permisos funcionales** (sembrar en migración con `ON CONFLICT DO NOTHING`): `asistencia.marcar`, `asistencia.ver`, `asistencia.resolver`, `asistencia.configurar`.
- **Angular 22:** standalone + signals, OnPush; nunca `[(ngModel)]`; alias `@core/@shared/@features`; token `g360_token`, claim `institucion_id`.
- **Alcance de este incremento = web.** La app móvil consume el endpoint después (acepta `Origen=Movil`) — no se toca el repo móvil.

## Review Focus

Entradas/casos que el software encontrará y que hay que fijar con pruebas (cada uno asignado a la tarea que lo posee):

1. **Permiso retroactivo** aprobado después de que el día ya se veía `AusenteInjustificado` → al recalcular pasa a `AusenteJustificado` (cálculo en vivo, sin job). → *Tarea 4*.
2. **Permiso por horas** cuya franja (`HoraInicio`/`HoraFin`) toca el borde de entrada o de salida → el límite esperado se corre correctamente y el estado se calcula sobre el horario restante. → *Tarea 4*.
3. **Una jefatura presenta su propia solicitud** → no puede autoaprobarse; sale de su bandeja y se enruta a su superior o a RH. → *Tarea 6*.
4. **Fuga entre instituciones:** un actor nunca ve ni aprueba asistencia/solicitudes/marcas de otra institución. → *NoFugaTests en Tareas 1/2/3* + prueba de alcance en *Tarea 6*.
5. **Día en curso vs. marca incompleta:** hoy con entrada y sin salida todavía NO es `MarcaIncompleta` definitiva (usa `IReloj.HoyCR()`); un día pasado con entrada y sin salida sí lo es. → *Tarea 4*.

---

## File Structure

**Dominio** (`backend/src/Gente360.Dominio/Asistencia/`): `Jornada.cs`, `JornadaDia.cs`, `AsignacionJornada.cs`, `Marca.cs`, `SolicitudAsistencia.cs`, `Enums.cs`, `CalculadoraAsistencia.cs`, `ResultadoDia.cs`, interfaces de repositorio (`IJornadaRepositorio`, `IAsignacionJornadaRepositorio`, `IMarcaRepositorio`, `ISolicitudAsistenciaRepositorio`, `ICoberturasAsistencia`).

**Infraestructura** (`backend/src/Gente360.Infraestructura/`): métodos `ConfigurarAsistencia(ModelBuilder)` en `Persistencia/Gente360DbContext.cs`; repositorios concretos en `Persistencia/Repositorios/`; migraciones en `Migraciones/`.

**API** (`backend/src/Gente360.Api/Endpoints/`): `MisAsistenciaEndpoints.cs`, `AsistenciaEndpoints.cs`, `AsistenciaConfigEndpoints.cs`; registro en `Program.cs`.

**Pruebas** (`backend/tests/Gente360.Pruebas/`): `Integracion/Asistencia/*`; actualización de `Integracion/NoFugaTests.cs`.

**Frontend** (`frontend/src/app/`): `features/asistencia/` (componentes) y `core/api/asistencia.api.ts`.

---

## Task 1: Jornada, horario por día y asignación

Funda la jornada como entidad: catálogo `Jornada` + `JornadaDia` (horario por día de la semana) + `AsignacionJornada` (jornada vigente de una persona).

**Files:**
- Create: `backend/src/Gente360.Dominio/Asistencia/Jornada.cs`, `JornadaDia.cs`, `AsignacionJornada.cs`, `Enums.cs` (solo `DiaSemana`), `IJornadaRepositorio.cs`, `IAsignacionJornadaRepositorio.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + `ConfigurarAsistencia`)
- Create: migración `..._AsistenciaJornada.cs`; repositorios concretos
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/Asistencia/JornadaTests.cs`

**Interfaces:**
- Produces: `Jornada { long Id; long InstitucionId; string Nombre; string Codigo; int ToleranciaEntradaMinutos; int ToleranciaSalidaMinutos; bool Activo; }`; `JornadaDia { long Id; long InstitucionId; long JornadaId; DiaSemana DiaSemana; bool EsLaborable; TimeOnly HoraEntrada; TimeOnly HoraSalida; TimeOnly? InicioAlmuerzo; TimeOnly? FinAlmuerzo; }`; `AsignacionJornada { long Id; long InstitucionId; long PersonaId; long JornadaId; DateOnly VigenciaDesde; DateOnly? VigenciaHasta; }`; `enum DiaSemana { Lunes=1, Martes, Miercoles, Jueves, Viernes, Sabado, Domingo }`.
- `IAsignacionJornadaRepositorio.VigenteAsync(long personaId, DateOnly fecha, CancellationToken)` → `AsignacionJornada?`.
- Consumes: patrón EF/RLS de `ConfigurarPlazas` (tiene AK + FK compuesta).

- [ ] **Step 1: Escribir las pruebas que fallan** en `JornadaTests.cs` (integración, PostgreSQL real vía fixture):
  - `Jornada_y_JornadaDia_respetan_RLS_entre_instituciones`: creadas en institución A no son visibles con contexto de institución B.
  - `AsignacionJornada_vigente_resuelve_por_fecha`: con una asignación `[2026-01-01, abierta)`, `VigenteAsync(persona, 2026-03-10)` la devuelve; para una fecha anterior devuelve null.
  - `AsignacionJornada_no_permite_dos_vigentes_el_mismo_dia`: crear una segunda que solapa lanza el error de validación esperado.
- [ ] **Step 2: Correr y ver fallar** (`dotnet test --filter JornadaTests`). Esperado: no compila / tablas inexistentes.
- [ ] **Step 3: Implementar** las entidades y `Enums.DiaSemana`; `ConfigurarAsistencia` en el DbContext con: `Jornada` con `HasAlternateKey(new { Id, InstitucionId })` (es referenciada por `JornadaDia` y `AsignacionJornada`), índice único `(InstitucionId, Codigo)`; `JornadaDia` FK compuesta a `Jornada`, único `(JornadaId, DiaSemana)`; `AsignacionJornada` FK compuesta a `Persona` y a `Jornada`, índice `(InstitucionId, PersonaId, VigenciaDesde)`. Repositorios concretos. Validación de "una vigente por persona" en el repositorio/servicio (y, si es barato, constraint de exclusión GiST en la migración como en `ex_nombramiento_plaza_ocupacion`).
- [ ] **Step 4: Crear la migración** `dotnet ef migrations add AsistenciaJornada --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`. Añadir a mano en la migración: RLS `aislamiento_institucion` + `GRANT SELECT, INSERT, UPDATE, DELETE` a `gente360_app` para las 3 tablas; AK de `jornada`; siembra de `asistencia.configurar` (`INSERT INTO permiso (recurso, accion) VALUES ('asistencia','configurar') ON CONFLICT DO NOTHING;`).
- [ ] **Step 5: Agregar las 3 tablas a `NoFugaTests.cs`** (`jornada`, `jornada_dia`, `asignacion_jornada`) — en el inventario de tablas con `institucion_id` y en el censo `TablasSinSembrar` (no se siembran en demo).
- [ ] **Step 6: Aplicar y correr** `dotnet ef database update --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura` + `dotnet test --filter "JornadaTests|NoFuga"`. Esperado: PASS.
- [ ] **Step 7: Commit** (`feat(asistencia): jornada, horario por dia y asignacion`).

## Task 2: Marca (fichaje append-only) y endpoint de marcación

**Files:**
- Create: `Dominio/Asistencia/Marca.cs`, `IMarcaRepositorio.cs`; añadir a `Asistencia/Enums.cs` `TipoMarca`, `OrigenMarca`
- Modify: `Gente360DbContext.cs` (`ConfigurarAsistencia`)
- Create: migración `..._AsistenciaMarca.cs`; repositorio concreto; `Api/Endpoints/MisAsistenciaEndpoints.cs` (solo marcar en esta tarea); registro en `Program.cs`
- Modify: `NoFugaTests.cs`
- Test: `Integracion/Asistencia/MarcaTests.cs`

**Interfaces:**
- Produces: `Marca { long Id; long InstitucionId; long PersonaId; DateOnly Fecha; DateTimeOffset Momento; TipoMarca Tipo; OrigenMarca Origen; string CreadoPor; }`; `enum TipoMarca { Entrada, Salida }`; `enum OrigenMarca { Web, Movil }`. `IMarcaRepositorio.DelDiaAsync(long personaId, DateOnly fecha, CancellationToken)` → `IReadOnlyList<Marca>`. Endpoint `POST /me/asistencia/marcas` body `{ TipoMarca Tipo; OrigenMarca Origen; }` → 200 con la marca creada.
- Consumes: `ActorHelper`, `ctx.InstitucionId`, `IReloj`, GRANT append-only patrón `movimiento_plaza`.

- [ ] **Step 1: Pruebas que fallan** (`MarcaTests.cs`): `Marcar_registra_entrada_del_actor` (persona derivada del actor, `Fecha`=HoyCR, `Momento` seteado, `Origen` guardado); `Marca_respeta_RLS_entre_instituciones`; `No_existe_camino_para_borrar_ni_editar_una_marca` (el `GRANT` concede solo SELECT/INSERT — verificar que el rol `gente360_app` no puede `UPDATE/DELETE` la tabla).
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** `Marca`, enums, repositorio; `ConfigurarAsistencia` para `marca` (FK compuesta a `Persona`, índice `(InstitucionId, PersonaId, Fecha)`, sin AK). Endpoint `MapMisAsistencia` con `POST /me/asistencia/marcas` que exige `asistencia.marcar`, deriva `PersonaId` del actor y hace insert append-only.
- [ ] **Step 4: Migración** `AsistenciaMarca`: tabla + RLS + **`GRANT SELECT, INSERT ON marca TO gente360_app;`** (NO update/delete) + siembra `asistencia.marcar`.
- [ ] **Step 5: `NoFugaTests.cs`** — añadir `marca` (inventario + `TablasSinSembrar`).
- [ ] **Step 6: Registrar `app.MapMisAsistencia();` en `Program.cs`**; aplicar migración; `dotnet test --filter "MarcaTests|NoFuga"`. PASS.
- [ ] **Step 7: Commit** (`feat(asistencia): marca append-only y endpoint de marcacion`).

## Task 3: SolicitudAsistencia (entidad y persistencia)

Solo la entidad, su almacenamiento y RLS; los endpoints vienen en Tareas 5 y 6. Se crea antes de la `CalculadoraAsistencia` porque esta lee las solicitudes aprobadas.

**Files:**
- Create: `Dominio/Asistencia/SolicitudAsistencia.cs`, `ISolicitudAsistenciaRepositorio.cs`; añadir a `Enums.cs` `TipoSolicitudAsistencia`, `EstadoSolicitudAsistencia`
- Modify: `Gente360DbContext.cs`
- Create: migración `..._AsistenciaSolicitud.cs`; repositorio concreto
- Modify: `NoFugaTests.cs`
- Test: `Integracion/Asistencia/SolicitudAsistenciaPersistenciaTests.cs`

**Interfaces:**
- Produces: `SolicitudAsistencia { long Id; long InstitucionId; long PersonaId; DateOnly Fecha; TipoSolicitudAsistencia Tipo; TimeOnly? HoraEntradaPropuesta; TimeOnly? HoraSalidaPropuesta; string Motivo; EstadoSolicitudAsistencia Estado; string SolicitadoPor; string? ResueltoPor; DateTimeOffset? FechaResolucion; string? MotivoResolucion; }`; `enum TipoSolicitudAsistencia { CorreccionMarca, JustificacionAusencia }`; `enum EstadoSolicitudAsistencia { Solicitada, Aprobada, Rechazada, Cancelada }`. `ISolicitudAsistenciaRepositorio.AprobadasDelDiaAsync(long personaId, DateOnly fecha, CancellationToken)` → `IReadOnlyList<SolicitudAsistencia>`.
- Consumes: FK compuesta a `Persona`; GRANT completo (tabla con ciclo de vida).

- [ ] **Step 1: Pruebas que fallan** (`SolicitudAsistenciaPersistenciaTests.cs`): `Solicitud_se_guarda_y_lee_por_persona_y_dia`; `Solicitud_respeta_RLS_entre_instituciones`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** entidad, enums, repositorio; `ConfigurarAsistencia` para `solicitud_asistencia` (FK compuesta a `Persona`, índice `(InstitucionId, PersonaId, Fecha)` e índice `(InstitucionId, Estado)` para la bandeja, sin AK).
- [ ] **Step 4: Migración** `AsistenciaSolicitud`: tabla + RLS + `GRANT SELECT, INSERT, UPDATE, DELETE` + siembra `asistencia.ver` y `asistencia.resolver`.
- [ ] **Step 5: `NoFugaTests.cs`** — añadir `solicitud_asistencia`.
- [ ] **Step 6: Aplicar; `dotnet test --filter "SolicitudAsistenciaPersistencia|NoFuga"`.** PASS.
- [ ] **Step 7: Commit** (`feat(asistencia): entidad y persistencia de solicitudes`).

## Task 4: CalculadoraAsistencia (el estado diario)

Servicio de dominio que, para una persona y fecha, produce el `EstadoDia`. Es el corazón del incremento.

**Files:**
- Create: `Dominio/Asistencia/CalculadoraAsistencia.cs`, `ResultadoDia.cs`, `ICoberturasAsistencia.cs`; añadir a `Enums.cs` `EstadoDia`
- Create: `Infraestructura/Persistencia/Repositorios/CoberturasAsistencia.cs` (lee permisos/incapacidades/vacaciones/feriados existentes, solo lectura)
- Test: `Integracion/Asistencia/CalculadoraAsistenciaTests.cs`

**Interfaces:**
- Produces: `enum EstadoDia { NoLaborable, Feriado, Completo, Tardia, SalidaTemprana, TardiaYSalidaTemprana, MarcaIncompleta, AusenteJustificado, AusenteInjustificado }`; `ResultadoDia { DateOnly Fecha; EstadoDia Estado; TimeOnly? HoraEntradaEfectiva; TimeOnly? HoraSalidaEfectiva; int? MinutosTarde; int? MinutosSalidaTemprana; string? Cobertura; }`; `CalculadoraAsistencia.CalcularAsync(long personaId, DateOnly desde, DateOnly hasta, CancellationToken)` → `IReadOnlyList<ResultadoDia>`.
- `ICoberturasAsistencia.DePersonaEnRangoAsync(long personaId, DateOnly desde, DateOnly hasta, CancellationToken)` → coberturas (vacación/incapacidad/permiso día/permiso horas con `HoraInicio`/`HoraFin`) + feriados.
- Consumes: `IAsignacionJornadaRepositorio.VigenteAsync` + `JornadaDia`; `IMarcaRepositorio.DelDiaAsync`; `ISolicitudAsistenciaRepositorio.AprobadasDelDiaAsync`; repos existentes de permisos (`HoraInicio`/`HoraFin`), incapacidades (días naturales), vacaciones (días hábiles), `Feriado`; `IReloj.HoyCR()`.

- [ ] **Step 1: Pruebas que fallan** (`CalculadoraAsistenciaTests.cs`, integración; una por caso, con jornada 7:30–16:00 lun-vie, tolerancia 10 min salvo indicación):
  - `Dia_sin_asignacion_o_no_laborable_es_NoLaborable`; `Feriado_es_Feriado`.
  - `Entrada_y_salida_dentro_de_tolerancia_es_Completo`.
  - `Entrada_pasada_la_tolerancia_es_Tardia` (con `MinutosTarde` correcto); `Salida_anticipada_es_SalidaTemprana`; ambas → `TardiaYSalidaTemprana`.
  - `Entrada_sin_salida_en_dia_pasado_es_MarcaIncompleta`; `Entrada_sin_salida_en_el_dia_en_curso_no_es_MarcaIncompleta` (Review Focus 5, usa `IReloj` inyectado).
  - `Vacacion_aprobada_cubre_el_dia_es_AusenteJustificado`; igual para incapacidad y permiso de día.
  - `Permiso_por_horas_al_inicio_corre_la_entrada_esperada` y `..._al_final_adelanta_la_salida_esperada` (Review Focus 2).
  - `Sin_marca_ni_cobertura_es_AusenteInjustificado`; `Justificacion_aprobada_lo_vuelve_AusenteJustificado`.
  - `Correccion_de_marca_aprobada_sustituye_las_marcas_en_el_calculo`.
  - `Permiso_retroactivo_aprobado_cambia_un_dia_de_injustificado_a_justificado_al_recalcular` (Review Focus 1).
  - `Primera_entrada_y_ultima_salida_cuando_hay_varias_marcas`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** `ICoberturasAsistencia`/`CoberturasAsistencia` (solo lectura sobre los repos existentes; agregar métodos de consulta de solo lectura a esos módulos si hace falta, sin cambiar su lógica) y `CalculadoraAsistencia.CalcularAsync` con el orden del diseño §6: jornada esperada → feriado → cobertura (permiso horas recorta borde) → marcas efectivas (con corrección aprobada) → comparación con tolerancia → ausente justificado/injustificado.
- [ ] **Step 4: Correr y ver pasar** (`dotnet test --filter CalculadoraAsistenciaTests`). PASS.
- [ ] **Step 5: Commit** (`feat(asistencia): calculadora del estado diario`).

## Task 5: Autoservicio del funcionario

Marcar ya existe (Tarea 2); aquí se agrega el estado diario propio y el ciclo de solicitudes del funcionario, con aviso al que debe resolver.

**Files:**
- Modify: `Api/Endpoints/MisAsistenciaEndpoints.cs`
- Create/Modify: servicio de solicitudes `Dominio/Asistencia/` o en el endpoint; reutilizar el notificador de permisos
- Test: `Integracion/Asistencia/MisAsistenciaEndpointsTests.cs`

**Interfaces:**
- Produces: `GET /me/asistencia?desde&hasta` → `IReadOnlyList<ResultadoDia>` + marcas del rango; `POST /me/asistencia/solicitudes` body `{ TipoSolicitudAsistencia Tipo; DateOnly Fecha; TimeOnly? HoraEntradaPropuesta; TimeOnly? HoraSalidaPropuesta; string Motivo; }` → crea `Solicitada`; `GET /me/asistencia/solicitudes`; `POST /me/asistencia/solicitudes/{id}/cancelar`.
- Consumes: `CalculadoraAsistencia`, `ISolicitudAsistenciaRepositorio`, el notificador existente de permisos (correo Graph + push FCM).

- [ ] **Step 1: Pruebas que fallan** (`MisAsistenciaEndpointsTests.cs`): `GET_me_asistencia_devuelve_el_estado_diario_del_actor`; `Funcionario_crea_correccion_y_queda_Solicitada`; `Funcionario_lista_solo_sus_solicitudes`; `Funcionario_cancela_su_solicitud`; `Crear_solicitud_notifica_a_quien_resuelve` (verificar que se invoca al notificador reusado); `Sin_token_da_401`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** los endpoints en `MapMisAsistencia`, derivando persona del actor; al crear una solicitud, disparar el aviso al resolutor reusando el notificador de permisos. Validaciones de forma del request (según el caso corrección vs justificación).
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): autoservicio del funcionario y avisos`).

## Task 6: Bandeja y resolución (jefatura/RH)

**Files:**
- Create: `Api/Endpoints/AsistenciaEndpoints.cs`; registro en `Program.cs`
- Test: `Integracion/Asistencia/ResolucionAsistenciaTests.cs`

**Interfaces:**
- Produces: `GET /asistencia/equipo?desde&hasta&unidadId?` (estado del equipo en el alcance); `GET /asistencia/solicitudes?estado?` (bandeja del alcance); `POST /asistencia/solicitudes/{id}/aprobar` body `{ string? MotivoResolucion; }`; `POST /asistencia/solicitudes/{id}/rechazar` body `{ string MotivoResolucion; }`.
- Consumes: `AlcanceHelper.EnAlcanceAsync`, `IAutorizacion` (`asistencia.ver`/`asistencia.resolver`), `CalculadoraAsistencia`, `ISolicitudAsistenciaRepositorio`, notificador de permisos.

- [ ] **Step 1: Pruebas que fallan** (`ResolucionAsistenciaTests.cs`): `Jefatura_ve_solo_solicitudes_de_su_alcance`; `Actor_de_otra_institucion_no_ve_ni_resuelve` (Review Focus 4); `Aprobar_cambia_estado_y_sella_ResueltoPor_y_fecha`; `Resolver_notifica_al_solicitante`; `Nadie_puede_resolver_su_propia_solicitud` (rechazo si `ResueltoPor == SolicitadoPor`; y la propia solicitud de una jefatura no aparece en su bandeja — Review Focus 3); `Rechazar_exige_motivo`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** `MapAsistencia` con los endpoints, filtrando por alcance, aplicando la regla de no-autoaprobación (exclusión en la bandeja + validación en aprobar/rechazar) y notificando al solicitante al resolver. Registrar `app.MapAsistencia();`.
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): bandeja y resolucion por jefatura`).

## Task 7: Configuración de jornadas (RH)

**Files:**
- Create: `Api/Endpoints/AsistenciaConfigEndpoints.cs`; registro en `Program.cs`
- Test: `Integracion/Asistencia/AsistenciaConfigEndpointsTests.cs`

**Interfaces:**
- Produces: CRUD de `Jornada` con sus `JornadaDia` (`GET/POST/PUT /asistencia/config/jornadas[/{id}]`); asignar/terminar `AsignacionJornada` (`POST /asistencia/config/personas/{personaId}/jornada`, `POST .../terminar`).
- Consumes: `IAutorizacion` (`asistencia.configurar`), `IJornadaRepositorio`, `IAsignacionJornadaRepositorio`.

- [ ] **Step 1: Pruebas que fallan**: `RH_crea_jornada_con_horario_por_dia`; `RH_asigna_jornada_a_persona_con_vigencia`; `Asignar_segunda_vigente_que_solapa_es_rechazado`; `Sin_permiso_configurar_da_403`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** `MapAsistenciaConfig`; registrar.
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): configuracion de jornadas`).

## Task 8: Reporte de resumen

**Files:**
- Modify: `Api/Endpoints/AsistenciaEndpoints.cs`
- Test: `Integracion/Asistencia/ReporteAsistenciaTests.cs`

**Interfaces:**
- Produces: `GET /asistencia/reportes/resumen?desde&hasta&unidadId?` → por persona (y agregable por unidad): conteo de tardías, salidas tempranas, ausencias justificadas e injustificadas, marcas incompletas, en el rango y dentro del alcance.
- Consumes: `CalculadoraAsistencia`, `AlcanceHelper`.

- [ ] **Step 1: Prueba que falla**: `Resumen_cuenta_estados_por_persona_en_el_rango` (con un set de datos de varios días y estados conocidos, los conteos cuadran) y `Resumen_respeta_el_alcance_del_actor`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** el endpoint de resumen.
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): reporte de resumen`).

## Task 9: Frontend del funcionario

**Files:**
- Create: `frontend/src/app/core/api/asistencia.api.ts`; `frontend/src/app/features/asistencia/marcar/`, `mi-asistencia/`, `mis-solicitudes/`; ruta en el router
- Test: specs Vitest de los componentes/servicio

**Interfaces:**
- Consumes: endpoints `/me/asistencia*` de Tareas 2 y 5. Produce las vistas de marcar, mi asistencia y mis solicitudes.

- [ ] **Step 1: Specs que fallan** (Vitest): el servicio `asistencia.api` llama a los endpoints correctos; el componente de marcar emite `Entrada`/`Salida` y refleja el estado del día; mi-asistencia renderiza los estados del mes con signals/OnPush.
- [ ] **Step 2: Correr y ver fallar** (`ng test`).
- [ ] **Step 3: Implementar** el cliente API y los componentes standalone con signals (nunca `[(ngModel)]`), estándar visual del sistema; el componente de marcar pensado para reuso posterior por la móvil.
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): frontend del funcionario`).

## Task 10: Frontend de jefatura y RH

**Files:**
- Modify: `core/api/asistencia.api.ts`; Create: `features/asistencia/equipo/`, `bandeja/`; `features/parametrizacion/jornadas/` (catálogo + asignación); rutas
- Test: specs Vitest

**Interfaces:**
- Consumes: endpoints `/asistencia/equipo`, `/asistencia/solicitudes*`, `/asistencia/reportes/resumen`, `/asistencia/config/*` de Tareas 6, 7, 8.

- [ ] **Step 1: Specs que fallan**: la bandeja lista solicitudes y dispara aprobar/rechazar; la vista de equipo muestra la grilla del rango; el editor de jornadas crea/edita horario por día y asigna a personas.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** las vistas con signals/OnPush y el estándar visual.
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** (`feat(asistencia): frontend de jefatura y RH`).

---

## Self-review (hecho)

- **Cobertura del spec:** jornada/horario (T1), marcación (T2), estado diario y conciliación (T4), solicitudes y resolución por jefatura con no-autoaprobación (T3/T5/T6), config RH (T7), reportes (T8), frontend web (T9/T10), notificaciones espejando permisos (T5/T6), multi-tenant+NoFugaTests (T1/T2/T3). Móvil queda fuera por decisión (solo el endpoint, T2).
- **Consistencia de tipos:** `EstadoDia`, `ResultadoDia`, firmas de repos y `CalcularAsync` usados igual en las tareas que los consumen.
- **Orden de dependencias:** `SolicitudAsistencia` (T3) antes de la `CalculadoraAsistencia` (T4) porque esta lee solicitudes aprobadas; marcar (T2) antes de los demás endpoints.
- **Review Focus:** los 5 casos tienen prueba en su tarea dueña (T4 x3, T6 x2 + NoFugaTests).
