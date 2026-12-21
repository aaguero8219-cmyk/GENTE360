# Inc 21 — Organigrama funcional Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Construir el organigrama funcional de Gente 360: tipo/nivel de unidad, jefatura con vigencia e historia, delegacion/suplencia manual, una API de resolucion de la cadena de aprobadores, snapshot de cadena para auditoria y deteccion de huecos, con admin y arbol visual en el front.

**Architecture:** Aditivo y no disruptivo (R-21-2): el motor `EsElegibleAsync` y la familia B (acciones/HE) quedan intactos. El nodo `Unidad` es estable (R-21-1); se versiona la jefatura y la autoridad encima. Effective-dating fuerte (rango `[desde,hasta)` + EXCLUDE gist) copiado de `Nombramiento`. API de resolucion de solo lectura que compone jefatura vigente + designados existentes (`aprobador_vacaciones`) + overlay de delegacion.

**Tech Stack:** .NET 10 Minimal API, EF Core/Npgsql, PostgreSQL (RLS multi-tenant, btree_gist EXCLUDE), Angular 22 standalone/signals/OnPush, xUnit + Testcontainers.

**Spec:** docs/superpowers/specs/2026-12-21-gente360-inc21-organigrama-funcional-design.md

## Global Constraints

- Encoding: en `.cs` y templates Angular inline (backticks/HTML en `.ts`) sin tildes/ñ literales -> entidades `\uXXXX` (C#) / `&oacute;` (HTML). En `.md`/`.json`/`templateUrl` externos, tildes reales.
- Migraciones EF en `backend/src/Gente360.Infraestructura/Migraciones/`, prefijo `Inc21`. Comando: `dotnet ef migrations add Inc21<Nombre> --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura` (desde `backend/`).
- Toda tabla nueva por institucion: columna `institucion_id`; `HasAlternateKey(Id, InstitucionId)`; FKs compuestas `(xxx_id, institucion_id)` contra la AK, `OnDelete Restrict`; `HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId)`. Nombres de columna en snake_case via `HasColumnName`.
- RLS por tabla nueva (copiar literal): `foreach` con `ALTER TABLE {t} ENABLE ROW LEVEL SECURITY;` + `CREATE POLICY aislamiento_institucion ON {t} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);` + `GRANT SELECT, INSERT, UPDATE, DELETE ON {t} TO gente360_app;`. Tabla append-only: solo `GRANT SELECT, INSERT`.
- Effective-dating: `DateOnly VigenciaDesde`, `DateOnly? VigenciaHasta`; `ToTable(t => t.HasCheckConstraint("ck_<tabla>_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde"))`; EXCLUDE en SQL crudo con `CREATE EXTENSION IF NOT EXISTS btree_gist;` + `EXCLUDE USING gist (institucion_id WITH =, <clave> WITH =, daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)`. Vigente a fecha: `desde <= fecha && (hasta == null || hasta > fecha)`. Hoy = `IReloj.HoyCR()`.
- Doble barrera multi-tenant: todo query EF filtra `InstitucionId == inst` ademas del RLS.
- Permisos nuevos sembrados en la migracion de T1: `INSERT INTO permiso (recurso, accion) VALUES ('organigrama','ver'),('organigrama','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;`. `Down` limpia `rol_permiso` y luego `permiso` de esas filas.
- Permiso en endpoints: lectura libre autenticada (como `/catalogos`), escritura `RequierePermiso("organigrama","gestionar")`; `/aprobadores` y `/organigrama/huecos` requieren `organigrama.ver` o alcance sobre la persona. Admin de institucion hace bypass (patron `ActorHelper.EsAdminInstitucion`).
- Pruebas: `PostgresFixture` (IClassFixture) aplica migraciones con `MigrateAsync`; `FabricaApi` con `EsquemaPrueba` (cabeceras `X-Usuario`/`X-Institucion`/`X-Roles`). Correr subconjunto: `dotnet test backend/tests/Gente360.Pruebas --filter <Clase>` (requiere Docker). Seguir TDD: escribir prueba, verla fallar, implementar, verla pasar, commit.
- No tocar: `IServicioAprobacionJerarquica.EsElegibleAsync`, bandejas de vacaciones/permisos, familia B (acciones/HE). La API nueva es aditiva.

## Review Focus

- Aislamiento multi-tenant en cada tabla/endpoint nuevo: una institucion no ve ni resuelve aprobadores/jefaturas/delegaciones de otra (doble barrera + FK compuesta). Prueba de no-fuga por institucion en T2/T3/T4.
- Solape de vigencias: dos jefaturas vigentes simultaneas en una unidad deben ser imposibles (EXCLUDE) -> T2 prueba el 409 por solape.
- Auto-aprobacion: la cadena nunca debe incluir al propio solicitante como aprobador -> T4 prueba el salto registrado.
- Huecos nunca silenciosos: una cadena que no resuelve a nadie marca `SinAprobador`, no devuelve lista vacia como si estuviera OK -> T4 prueba `TieneHuecos=true`.
- Cache de jefatura: asignar/cerrar jefatura debe dejar `Unidad.JefaturaPersonaId` consistente con la vigente a hoy, sin romper a `ResolutorDestinatarios`/`GeneradorVencimientos` -> T2 prueba el cache.

---

## File Structure

- `backend/src/Gente360.Dominio/Organigrama/` — entidades nuevas (`TipoUnidad`, `JefaturaUnidad`, `DelegacionAprobacion`, `SnapshotCadenaAprobacion`, enums), interfaces de repos y del resolutor, DTOs de cadena.
- `backend/src/Gente360.Dominio/Catalogos/Unidad.cs` — +`TipoUnidadId`, +`NivelJerarquico`.
- `backend/src/Gente360.Infraestructura/Organigrama/` — repos e impl del resolutor.
- `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` — config EF (metodo `ConfigurarOrganigrama(ModelBuilder)` nuevo, llamado desde `OnModelCreating`).
- `backend/src/Gente360.Infraestructura/Migraciones/Inc21*.cs` — migraciones.
- `backend/src/Gente360.Infraestructura/Semilla/Sembrador.cs` — tipos de unidad demo + jefaturas demo.
- `backend/src/Gente360.Api/Endpoints/OrganigramaEndpoints.cs` — grupo `/organigrama` + `/aprobadores`.
- `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs`, `PermisosEndpoints.cs` — persistir snapshot tras aprobar (T5).
- `backend/src/Gente360.Api/Program.cs` — DI + `MapOrganigrama`.
- `frontend/src/app/core/api/organigrama.api.ts`; `frontend/src/app/features/organigrama/`; ajuste en `features/parametrizacion/catalogos.*`; ruta en `app.routes.ts`; menu en `shared/layout/shell.ts`.
- Pruebas backend en `backend/tests/Gente360.Pruebas/Integracion/` y `/Unidad/`.

---

### Task 1: Tipo de unidad + metadatos de unidad + permisos

**Files:**
- Create: `Dominio/Organigrama/TipoUnidad.cs`, `Dominio/Organigrama/ITipoUnidadRepositorio.cs`, `Infraestructura/Organigrama/TipoUnidadRepositorio.cs`, `Api/Endpoints/OrganigramaEndpoints.cs` (grupo base + tipos), `Infraestructura/Migraciones/Inc21TipoUnidad.cs`
- Modify: `Dominio/Catalogos/Unidad.cs` (+`long? TipoUnidadId`, +`int NivelJerarquico`), `Infraestructura/Persistencia/Gente360DbContext.cs` (`ConfigurarOrganigrama` + columnas nuevas en `unidad`), `Api/Program.cs` (DI + `MapOrganigrama`), `Infraestructura/Semilla/Sembrador.cs` (tipos demo)
- Test: `backend/tests/Gente360.Pruebas/Integracion/OrganigramaTipoUnidadTests.cs`

**Interfaces:**
- Produces: `TipoUnidad { long Id; long InstitucionId; string Codigo; string Nombre; int NivelDefault; int Orden; bool Activo; }`. `ITipoUnidadRepositorio { Task<IReadOnlyList<TipoUnidad>> ListarAsync(long inst, CancellationToken ct); Task<TipoUnidad?> ObtenerAsync(long inst, long id, CancellationToken ct); }`. Records de endpoint `TipoUnidadAlta(string? Codigo, string? Nombre, int? NivelDefault, int? Orden, bool? Activo)`, `TipoUnidadDto(long Id, string Codigo, string Nombre, int NivelDefault, int Orden, bool Activo)`. Grupo `/organigrama` (constante de recurso `"organigrama"`). `Unidad` ahora con `TipoUnidadId`/`NivelJerarquico`.
- Consumes: `IReloj`, `ActorHelper`/`RequierePermiso`, `Gente360DbContext`, patron de `CatalogosEndpoints`.

- [ ] **Step 1: Escribir prueba que falla** `OrganigramaTipoUnidadTests` con casos: (a) `POST /organigrama/tipos-unidad` con `organigrama.gestionar` crea y `GET` lo lista; (b) `POST` sin permiso -> 403; (c) `PUT` actualiza nombre/orden; (d) `DELETE` hace baja logica (`activo=false`); (e) codigo duplicado -> 409. Usar `FabricaApi` + `DatosTenant`. Asserts sobre `TipoUnidadDto`.
- [ ] **Step 2: Correr y ver fallar** `dotnet test backend/tests/Gente360.Pruebas --filter OrganigramaTipoUnidadTests` -> FAIL (endpoint/tabla inexistente).
- [ ] **Step 3: Entidad + config + migracion.** Crear `TipoUnidad`; agregar `TipoUnidadId`/`NivelJerarquico` a `Unidad`. En `ConfigurarOrganigrama`: tabla `tipo_unidad` (AK `(Id,InstitucionId)`, unico `(institucion_id,codigo)`, FK institucion), y en `unidad` columnas `tipo_unidad_id` (FK compuesta a `tipo_unidad`, Restrict) y `nivel_jerarquico` (default 0). Migracion `Inc21TipoUnidad`: crea `tipo_unidad` + RLS foreach + agrega columnas a `unidad` + siembra permisos `organigrama.ver`/`organigrama.gestionar` (`Down` las limpia).
- [ ] **Step 4: Repo + endpoints.** `TipoUnidadRepositorio`; en `OrganigramaEndpoints.MapOrganigrama(RouteGroupBuilder)` el grupo `/organigrama` con lectura libre autenticada y `RequierePermiso("organigrama","gestionar")` en escritura; CRUD de tipos (patron `CatalogosEndpoints`, UniqueViolation->409). DI en `Program.cs`, `MapOrganigrama` tras los otros grupos.
- [ ] **Step 5: Seed demo** en `Sembrador`: tipos Junta Directiva/Direccion/Departamento/Unidad/Proceso con `NivelDefault` 0..4.
- [ ] **Step 6: Correr y ver pasar** el filtro anterior -> PASS. Verificar build Api.
- [ ] **Step 7: Commit** `feat(inc21): tipo de unidad + metadatos de unidad + permisos organigrama`.

### Task 2: Jefatura efectivo-fechada

**Files:**
- Create: `Dominio/Organigrama/JefaturaUnidad.cs`, `Dominio/Organigrama/IJefaturaUnidadRepositorio.cs`, `Infraestructura/Organigrama/JefaturaUnidadRepositorio.cs`, `Infraestructura/Migraciones/Inc21JefaturaUnidad.cs`
- Modify: `Gente360DbContext.cs` (config `jefatura_unidad`), `OrganigramaEndpoints.cs` (endpoints de jefatura), `Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/JefaturaUnidadTests.cs`

**Interfaces:**
- Consumes: `TipoUnidad`/`Unidad` (T1), `IReloj`, `Gente360DbContext`.
- Produces: `JefaturaUnidad { long Id; long InstitucionId; long UnidadId; long PersonaId; DateOnly VigenciaDesde; DateOnly? VigenciaHasta; string? Observacion; long? RegistradoPor; DateTimeOffset FechaCreacion; }`. `IJefaturaUnidadRepositorio { Task<JefaturaUnidad?> VigenteAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct); Task<IReadOnlyList<JefaturaUnidad>> HistoriaAsync(long inst, long unidadId, CancellationToken ct); Task<ResultadoJefatura> AsignarAsync(long inst, long usuarioId, long unidadId, long personaId, DateOnly desde, DateOnly? hasta, string? obs, CancellationToken ct); Task<bool> CerrarAsync(long inst, long usuarioId, long id, DateOnly hasta, CancellationToken ct); }`. `enum ResultadoJefatura { Asignada, Solapada, UnidadInvalida, PersonaInvalida, RangoInvalido }`.

- [ ] **Step 1: Escribir prueba que falla** `JefaturaUnidadTests`: (a) asignar jefatura crea fila y deja `unidad.jefatura_persona_id` = persona (cache, cuando la vigencia cubre hoy); (b) asignar una segunda jefatura con rango solapado en la misma unidad -> `Solapada` (409 por EXCLUDE); (c) `VigenteAsync` a una fecha devuelve la correcta y null fuera de rango; (d) asignar una nueva vigente cerrando la anterior deja historia de 2 y cache en la nueva; (e) no-fuga: jefatura de otra institucion no aparece. Verificar el EXCLUDE con INSERT directo tambien (patron `PlazaEsquemaTests`).
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Entidad + config + migracion** `jefatura_unidad` con AK, FKs compuestas a `unidad` y `persona`, check `ck_jefatura_unidad_rango`, EXCLUDE `ex_jefatura_unidad_sin_solape` por `(institucion_id, unidad_id, daterange)`, RLS foreach. `CREATE EXTENSION IF NOT EXISTS btree_gist` si no esta.
- [ ] **Step 4: Repo + endpoints.** `AsignarAsync` valida unidad/persona/rango, inserta, y **actualiza el cache** `Unidad.JefaturaPersonaId` a la persona vigente a `HoyCR()` de esa unidad (o null si ninguna). `CerrarAsync` fija `VigenciaHasta` y recomputa cache. Desambiguar violacion EXCLUDE por `ConstraintName`. Endpoints `GET /organigrama/unidades/{id}/jefaturas`, `POST` (body `JefaturaAlta(long PersonaId, DateOnly Desde, DateOnly? Hasta, string? Observacion)`), `DELETE /organigrama/jefaturas/{id}` (gated `organigrama.gestionar`). DI.
- [ ] **Step 5: Correr y ver pasar.**
- [ ] **Step 6: Commit** `feat(inc21): jefatura de unidad con vigencia e historia`.

### Task 3: Delegacion / suplencia manual

**Files:**
- Create: `Dominio/Organigrama/DelegacionAprobacion.cs` (+enums `AlcanceDelegacion`, `MotivoDelegacion`, `OrigenDelegacion`), `Dominio/Organigrama/IDelegacionRepositorio.cs`, `Infraestructura/Organigrama/DelegacionRepositorio.cs`, `Infraestructura/Migraciones/Inc21Delegacion.cs`
- Modify: `Gente360DbContext.cs`, `OrganigramaEndpoints.cs`, `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/DelegacionTests.cs`

**Interfaces:**
- Produces: `DelegacionAprobacion { long Id; long InstitucionId; long PersonaDeleganteId; long PersonaSuplenteId; AlcanceDelegacion Alcance; string? TipoTramite; DateOnly VigenciaDesde; DateOnly? VigenciaHasta; MotivoDelegacion Motivo; OrigenDelegacion Origen; decimal? LimiteMonto; string? Observacion; long? RegistradoPor; DateTimeOffset FechaCreacion; }`. `enum AlcanceDelegacion { Todos, PorTramite }`, `enum MotivoDelegacion { Vacaciones, Incapacidad, Permiso, Recargo, Permanente }`, `enum OrigenDelegacion { Manual, AutoAusencia }`. `IDelegacionRepositorio { Task<IReadOnlyList<DelegacionAprobacion>> VigentesDeDeleganteAsync(long inst, long deleganteId, DateOnly fecha, CancellationToken ct); Task<IReadOnlyList<DelegacionAprobacion>> ListarAsync(long inst, long? personaId, CancellationToken ct); Task<ResultadoDelegacion> CrearAsync(DelegacionAprobacion d, long usuarioId, CancellationToken ct); Task<bool> EliminarAsync(long inst, long usuarioId, long id, CancellationToken ct); }`. `enum ResultadoDelegacion { Creada, AutoDelegacion, RangoInvalido, SolapeTotal }`.
- Consumes: `IReloj`, `Gente360DbContext`.

- [ ] **Step 1: Escribir prueba que falla** `DelegacionTests`: (a) alta valida y `VigentesDeDeleganteAsync` la devuelve a fecha dentro de rango; (b) delegante==suplente -> `AutoDelegacion`/400; (c) `hasta<=desde` -> `RangoInvalido`/400; (d) dos `Todos` solapadas del mismo delegante -> `SolapeTotal`/409 (dos `PorTramite` de tipos distintos NO chocan); (e) listar por persona; (f) no-fuga por institucion.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Entidad + enums + config + migracion** `delegacion_aprobacion` (AK, FKs compuestas a persona x2, indices `(institucion_id, persona_delegante_id, vigencia_desde)` y `(institucion_id, persona_suplente_id)`, check `ck_delegacion_rango`, RLS foreach). Enums como `int` (`HasConversion<int>()` o `string`, seguir patron del proyecto para enums en DbContext).
- [ ] **Step 4: Repo + validacion + endpoints.** Validacion de solape `Todos` en servicio (no EXCLUDE, por la condicion de tipo). Endpoints `GET /organigrama/delegaciones?persona=`, `POST`, `DELETE /organigrama/delegaciones/{id}` gated `organigrama.gestionar`. DI.
- [ ] **Step 5: Correr y ver pasar.**
- [ ] **Step 6: Commit** `feat(inc21): delegacion y suplencia manual de aprobaciones`.

### Task 4: Resolutor de cadena + API /aprobadores + /organigrama/arbol

**Files:**
- Create: `Dominio/Organigrama/IResolutorCadenaAprobacion.cs` (+DTOs `CadenaAprobacionResuelta`, `PasoCadenaResuelto`), `Infraestructura/Organigrama/ResolutorCadenaAprobacion.cs`
- Modify: `OrganigramaEndpoints.cs` (`GET /aprobadores`, `GET /organigrama/arbol`), `Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Unidad/Organigrama/ResolutorCadenaTests.cs` (fakes) + `backend/tests/Gente360.Pruebas/Integracion/AprobadoresApiTests.cs`

**Interfaces:**
- Consumes: `IJefaturaUnidadRepositorio` (T2), `IDelegacionRepositorio` (T3), `IAprobadorVacacionesRepositorio.UnidadesDePersonaAsync`, `ICatalogoRepositorio.ListarAsync` (arbol), `Persona.UnidadId` (R-21-5), `IReloj`, y para ausencia: `ISaldoVacacionesServicio`/repos de vacaciones/incapacidad vigentes (consultar solo lectura; si el acceso es costoso, detectar ausencia por solicitudes aprobadas vigentes a la fecha).
- Produces: `IResolutorCadenaAprobacion { Task<CadenaAprobacionResuelta> ResolverAsync(long inst, string tramite, long solicitanteId, DateOnly fecha, CancellationToken ct); }`. `record CadenaAprobacionResuelta(string Tramite, long SolicitanteId, DateOnly Fecha, IReadOnlyList<PasoCadenaResuelto> Pasos, bool TieneHuecos)`. `record PasoCadenaResuelto(int Orden, long? UnidadId, string Rol, long? PersonaTitularId, long? PersonaEfectivaId, bool EsSuplente, string? Nota)`.

- [ ] **Step 1: Escribir pruebas que fallan.** Unit con fakes (`ResolutorCadenaTests`): arbol Raiz->Hijo->Nieto, jefaturas por unidad; (a) la cadena sube por ancestros en orden; (b) si el titular de un paso tiene delegacion vigente aplicable -> `EsSuplente=true`, `PersonaEfectivaId`=suplente, `PersonaTitularId`=titular; (c) si un paso resuelve al propio solicitante -> se salta y `Nota` registra el salto, nunca aparece como aprobador; (d) unidad sin jefatura vigente -> paso `Rol="SinAprobador"` y `TieneHuecos=true`. Integracion (`AprobadoresApiTests`): `GET /aprobadores?tramite=vacaciones&solicitante=&fecha=` devuelve la cadena; sin permiso/alcance -> 403/404; `GET /organigrama/arbol` devuelve unidades con tipo/nivel/jefatura vigente.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar el resolutor** componiendo jefatura vigente de la unidad del solicitante + ancestros (reusar el armado de arbol del patron `ServicioAprobacionJerarquica.ArbolUnidadesAsync`), designados `aprobador_vacaciones`, overlay de delegacion (incluye deteccion de ausencia: titular con delegacion `Vacaciones`/`Incapacidad` vigente a la fecha), salto de auto-aprobacion, marca de huecos. No auto-aprobacion y huecos no silenciosos son requisito (Review Focus).
- [ ] **Step 4: Endpoints** `GET /aprobadores` (gated `organigrama.ver` o alcance sobre la persona) y `GET /organigrama/arbol`. DI del resolutor (scoped).
- [ ] **Step 5: Correr y ver pasar** ambos filtros.
- [ ] **Step 6: Commit** `feat(inc21): resolutor de cadena de aprobadores + API /aprobadores y arbol`.

### Task 5: Snapshot de cadena en vacaciones y permisos

**Files:**
- Create: `Dominio/Organigrama/SnapshotCadenaAprobacion.cs`, `Dominio/Organigrama/ISnapshotCadenaRepositorio.cs`, `Infraestructura/Organigrama/SnapshotCadenaRepositorio.cs`, `Infraestructura/Migraciones/Inc21SnapshotCadena.cs`
- Modify: `Gente360DbContext.cs`, `Api/Endpoints/VacacionesEndpoints.cs` + `PermisosEndpoints.cs` (persistir tras aprobar), `OrganigramaEndpoints.cs` (`GET /organigrama/snapshots`), `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/SnapshotCadenaTests.cs`

**Interfaces:**
- Consumes: `IResolutorCadenaAprobacion` (T4), patron polimorfico `EntidadTipo/EntidadId` (SolicitudFirma/Documento).
- Produces: `SnapshotCadenaAprobacion { long Id; long InstitucionId; string EntidadTipo; long EntidadId; DateOnly FechaResolucion; string CadenaJson; long? RegistradoPor; DateTimeOffset FechaCreacion; }`. `ISnapshotCadenaRepositorio { Task GuardarAsync(long inst, long usuarioId, string entidadTipo, long entidadId, CadenaAprobacionResuelta cadena, DateOnly fecha, CancellationToken ct); Task<IReadOnlyList<SnapshotCadenaAprobacion>> ListarAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct); }`. Constantes `EntidadTipo` "vacaciones"/"permisos".

- [ ] **Step 1: Escribir prueba que falla** `SnapshotCadenaTests`: (a) aprobar una solicitud de vacaciones persiste un `snapshot_cadena_aprobacion` con `entidad_tipo="vacaciones"`, `entidad_id`=solicitud, `CadenaJson` no vacio; (b) `GET /organigrama/snapshots?entidadTipo=vacaciones&entidadId=` lo devuelve; (c) la tabla es append-only (INSERT ok, UPDATE prohibido por GRANT — verificar con contexto app). Reusar el mundo de `VacacionesAprobacionTests`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Entidad + config + migracion** `snapshot_cadena_aprobacion` (AK, indice `(institucion_id, entidad_tipo, entidad_id)`, RLS foreach con **solo** `GRANT SELECT, INSERT`). `CadenaJson` serializa `CadenaAprobacionResuelta` con `System.Text.Json`.
- [ ] **Step 4: Cablear** en el handler de aprobar de vacaciones y permisos: tras resolver la aprobacion, llamar `resolutor.ResolverAsync` + `snapshots.GuardarAsync` (aditivo, no cambia el resultado del flujo ni falla la aprobacion si el snapshot no agrega valor; envolver en try/catch que registra en bitacora y no rompe la aprobacion). Endpoint `GET /organigrama/snapshots`. DI.
- [ ] **Step 5: Correr y ver pasar.**
- [ ] **Step 6: Commit** `feat(inc21): snapshot de cadena resuelta en vacaciones y permisos`.

### Task 6: Deteccion de huecos

**Files:**
- Modify: `OrganigramaEndpoints.cs` (`GET /organigrama/huecos`), posible helper en `Infraestructura/Organigrama/`
- Test: `backend/tests/Gente360.Pruebas/Integracion/OrganigramaHuecosTests.cs`

**Interfaces:**
- Consumes: `IJefaturaUnidadRepositorio` (T2), `ICatalogoRepositorio.ListarAsync`, `TipoUnidad` (T1).
- Produces: endpoint `GET /organigrama/huecos` -> `record HuecoOrganigrama(long UnidadId, string Codigo, string Nombre, string Tipo)` donde `Tipo` in {"SinJefatura","SinTipo"}.

- [ ] **Step 1: Escribir prueba que falla** `OrganigramaHuecosTests`: sembrar unidad A con jefatura vigente, unidad B sin jefatura, unidad C sin `tipo_unidad_id`; `GET /organigrama/huecos` (gated `organigrama.ver`) lista B como `SinJefatura` y C como `SinTipo`, no lista A. No-fuga por institucion.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** el barrido de unidades activas: sin jefatura vigente a hoy, sin tipo. 
- [ ] **Step 4: Correr y ver pasar.**
- [ ] **Step 5: Commit** `feat(inc21): deteccion de huecos del organigrama`.

### Task 7: Front — API service + admin de organigrama (tipos, jefatura, delegaciones)

**Files:**
- Create: `frontend/src/app/core/api/organigrama.api.ts`, `frontend/src/app/features/organigrama/organigrama.ts` + `.html` + `.spec.ts`
- Modify: `frontend/src/app/features/parametrizacion/catalogos.ts` (dejar de enviar/borrar `jefaturaPersonaId` en el PUT de unidad; la jefatura se maneja por el nuevo endpoint), `frontend/src/app/app.routes.ts` (ruta `organigrama` con `permisoGuard('organigrama.ver')`), `frontend/src/app/shared/layout/shell.ts` (item de menu)
- Test: `frontend/src/app/features/organigrama/organigrama.spec.ts`, ajuste de `catalogos.spec.ts` si aplica

**Interfaces:**
- Consumes: endpoints de T1/T2/T3 (`/organigrama/tipos-unidad`, `/organigrama/unidades/{id}/jefaturas`, `/organigrama/delegaciones`), patron `ApiService`, `CatalogosApi.unidades()`.
- Produces: `OrganigramaApi` (`@Injectable providedIn root`) con `tiposUnidad()/crearTipo/actualizarTipo/desactivarTipo`, `jefaturas(unidadId)/asignarJefatura(unidadId, body)/cerrarJefatura(id)`, `delegaciones(personaId?)/crearDelegacion/eliminarDelegacion`, `arbol()`, `huecos()`, `cadenaAprobadores(tramite, solicitante, fecha?)`. Interfaces TS `TipoUnidad`, `JefaturaUnidad`, `Delegacion`, `NodoArbol`, `Hueco`, `CadenaResuelta`.

- [ ] **Step 1: Escribir prueba de componente que falla** `organigrama.spec.ts`: monta el componente con `OrganigramaApi` mockeado; verifica que (a) lista tipos y permite alta cuando `auth.tienePermiso('organigrama.gestionar')`; (b) asignar jefatura llama `asignarJefatura` con la fecha; (c) oculta acciones de escritura sin permiso. `ng test --watch=false --include src/app/features/organigrama/organigrama.spec.ts`.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** `OrganigramaApi` + componente standalone/OnPush/signals (pestanas Tipos / Jefaturas / Delegaciones), reusando clases globales de estilo. Arreglar el PUT de unidad en `catalogos.ts` para no tocar jefatura. Ruta + guard + menu (solo institucion).
- [ ] **Step 4: Correr y ver pasar** la spec; `ng build --configuration development` OK.
- [ ] **Step 5: Commit** `feat(inc21): front admin de organigrama (tipos, jefatura, delegaciones)`.

### Task 8: Front — arbol visual + panel de huecos + visor de cadena

**Files:**
- Modify/Create: `frontend/src/app/features/organigrama/organigrama.ts` + `.html` (pestanas Arbol / Huecos / Cadena), `frontend/src/app/features/organigrama/arbol-organigrama.ts` (subcomponente del arbol visual, opcional), `.spec.ts`
- Test: `frontend/src/app/features/organigrama/organigrama.spec.ts` (ampliado)

**Interfaces:**
- Consumes: `OrganigramaApi.arbol()/huecos()/cadenaAprobadores(...)` (T7), endpoints de T4/T6.

- [ ] **Step 1: Escribir prueba que falla** (ampliar spec): (a) el arbol renderiza nodos con nombre + jefatura vigente a partir de `arbol()`; (b) el panel de huecos lista lo devuelto por `huecos()`; (c) el visor de cadena, dado tramite+solicitante, muestra los pasos con marca de suplente y de hueco.
- [ ] **Step 2: Correr y ver fallar.**
- [ ] **Step 3: Implementar** el arbol visual (nodos CSS/SVG expandibles, sangria por nivel), panel de huecos, visor de cadena (tabla de pasos: orden, unidad, rol, titular, efectivo, suplente?, nota). Sin drag-drop (diferido).
- [ ] **Step 4: Correr y ver pasar**; `ng build` OK.
- [ ] **Step 5: Commit** `feat(inc21): front arbol visual, huecos y visor de cadena de aprobadores`.

---

## Self-Review (hecho)

- **Cobertura del spec:** tipo/nivel (T1), jefatura versionada (T2), delegacion/suplencia (T3), API de resolucion + arbol (T4), snapshot R6 (T5), huecos (T6), editor/visor (T7/T8). Diferidos del spec anotados como anti-objetivos (auto-delegacion, drag-drop, familia B, roles por tramite generalizados, plaza-jefatura, conflicto de interes, SLA).
- **Consistencia de tipos:** `CadenaAprobacionResuelta`/`PasoCadenaResuelto` definidos en T4 y consumidos por T5/T8; `JefaturaUnidad`/`DelegacionAprobacion` de T2/T3 consumidos por T4. `TipoUnidadId`/`NivelJerarquico` de T1 usados por arbol (T4) y huecos (T6).
- **Review Focus cubierto:** aislamiento (T2/T3/T4 no-fuga), solape (T2 EXCLUDE 409), auto-aprobacion (T4), huecos no silenciosos (T4), cache de jefatura (T2).
- **Proporcion:** 8 tareas; cada una con firmas y casos de prueba, sin transcribir cuerpos. Orden T1->T8 serial (comparten Program.cs/DbContext/Sembrador; SDD no paraleliza implementadores).
