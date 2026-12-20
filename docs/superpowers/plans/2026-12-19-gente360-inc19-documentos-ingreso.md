# Inc 19 — Documentos de ingreso · Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Incorporar al expediente los documentos de ingreso (hoja de delincuencia, dictamen médico, juramentación, declaración de no parentesco, consentimiento Ley 8968) como registros tipados con vigencia, estado y adjunto, con checklist de requisitos y alertas de vencimiento.

**Architecture:** Entidad `DocumentoIngreso` (RLS por institución, patrón Inc 18) con adjunto opcional reusando el módulo Documentos; checklist derivado en consulta (no se persiste); endpoints persona-scoped (reusan `expediente.ver`/`expediente.editar`, chequeo inline 403→404→422) + autoservicio solo lectura; alerta de vencimiento aditiva en el worker de Notificaciones; pestaña nueva en el Expediente 360 (Angular 22 signals) y sección en "mi expediente".

**Tech Stack:** .NET 10 Minimal API, EF Core 10 (migraciones, Npgsql), PostgreSQL 16 con RLS nativa, Angular 22 standalone + signals (zoneless, OnPush). Pruebas: xUnit + Testcontainers (backend), Vitest (frontend).

**Spec:** `docs/superpowers/specs/2026-12-19-gente360-inc19-documentos-ingreso-design.md`
**Referencia de patrones (verbatim, citar por sección):** `docs/superpowers/specs/inc19-patterns-reference.md`

## Global Constraints

- **Multi-tenant + RLS:** toda tabla nueva lleva `institucion_id bigint`, política `aislamiento_institucion` y `GRANT SELECT,INSERT,UPDATE,DELETE ... TO gente360_app` escritos como **SQL crudo en la migración** (EF no los genera; bloque `foreach`, ver referencia §3), AK `(id, institucion_id)` y FK compuesta `(persona_id, institucion_id) → persona(id, institucion_id)` desde el modelo Fluent.
- **Migraciones, no EnsureCreated:** un cambio de esquema = una migración (`Inc19DocumentosIngreso`); crear con `dotnet ef migrations add Inc19DocumentosIngreso -p src/Gente360.Infraestructura -s src/Gente360.Api` desde `backend/`; editar a mano `Up`/`Down` para RLS/GRANT. NO tocar Designer/ModelSnapshot a mano.
- **Sin permiso nuevo:** se reusan `expediente.ver` (lectura) y `expediente.editar` (escritura), ya sembrados en `20261128203430_SeguridadIntegridad.cs:26`. Admin bypassa; otorgar a roles no-admin es paso de despliegue, no de código.
- **Autorización persona-scoped:** chequeo **inline** (no filtros `RequierePermiso`): orden fijo (1) institución+actor+permiso → **403**; (2) alcance de población + persona inexistente → **404**; (3) validación → **422**. Reusar `ActorHelper`/`AlcanceHelper` (referencia §4) y el patrón `ActorConPermiso(http, ctx, "expediente", <accion>, ct)` ya usado en `VacacionesEndpoints.cs:50`.
- **Encoding:** en `.cs` y templates con backtick, nada de tildes/ñ literales → escapes `\u00XX`. En `.html` externos del expediente, acentos literales (los `.html` ya usan tildes). `.md`/`.json` con tildes reales.
- **Angular 22:** standalone, `ChangeDetectionStrategy.OnPush`, signals; `@if/@for/@switch`; nunca `[(ngModel)]` (usar `[ngModel]="x()" (ngModelChange)="x.set($event)"`). Aliases `@core/*`, `@features/*`, `@env/environment`. Tope **12 KB de CSS por componente** (build `npx ng build`).
- **Documentos/adjunto:** el binario se guarda con `IAlmacenObjetos` + `Documento` (huella SHA-256); `ReferenciaObjeto` nunca sale en un DTO. `Documento` NO tiene `HasAlternateKey`, así que `documento_ingreso.documento_id` es `long?` **sin FK** (patrón Inc 18 `documento_dictamen_id`). Confidencialidad del adjunto = `normal` (v1, ver spec).
- **Bitácora:** en la misma transacción del repositorio; acciones `documento_ingreso_alta` y `documento_ingreso_anulado` (convención `<entidad>_<participio>`; NO existen `*_registrado`). `Entidad="documento_ingreso"`, `EntidadId=id.ToString(CultureInfo.InvariantCulture)`.
- **Catálogos cerrados:** constante validada en servidor (patrón `NivelConfidencialidad`/`TipoDiscapacidad`, referencia §10), no catálogo de BD. Validar con `Validos.Contains(valor.Trim().ToLowerInvariant())`.

## Review Focus

- **Fuga entre instituciones:** un `documento_ingreso` de la institución A no debe ser visible/alcanzable desde la B (RLS + filtro explícito `institucionId`). → Task 1 (test de esquema/RLS cross-tenant) y Task 3 (test "otra institución → 404").
- **Alcance de población:** RH acotado NO debe ver/registrar documentos de una persona fuera de su unidad (404, no 403; no revela existencia). → Task 3 (test fuera de alcance).
- **Adjunto huérfano / transacción:** si la inserción de `documento_ingreso` falla tras subir el binario, no debe quedar un `Documento` a medio registrar visible como documento normal; registrar Documento + registro + bitácora en UNA transacción (binario escrito antes, aceptado como huérfano si la tx falla). → Task 2 (test: registro con adjunto crea exactamente 1 Documento + 1 registro + 1 bitácora; fallo no deja registro).
- **Checklist derivado correcto:** un tipo con registro vencido debe dar `vencido`, no `vigente`; un tipo sin registro activo (o con el único registro anulado) debe dar `pendiente`. → Task 2/Task 3 (test de los 3 estados, incl. registro anulado → pendiente).
- **Vencimiento ya pasado / fuera de ventana:** un documento ya vencido (`días<0`) o a >30 días NO debe generar notificación; uno dentro de 30/15/7 sí, una vez por banda. → Task 4 (test del generador: banda `:15:`, segunda corrida 0, vencido no notifica).
- **Confidencialidad del adjunto propio:** en autoservicio el funcionario descarga SOLO su propio adjunto (404 si el registro es de otra persona). → Task 2/Task 6.

---

### Task 1: Dominio + esquema (entidad, catálogos, DbContext, migración RLS)

**Files:**
- Create: `backend/src/Gente360.Dominio/Expediente/DocumentoIngreso.cs`
- Create: `backend/src/Gente360.Dominio/Expediente/CatalogosIngreso.cs`
- Create: `backend/src/Gente360.Dominio/Expediente/IDocumentoIngresoRepositorio.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSet ~:41, Fluent dentro de `ConfigurarExpediente` ~:1327)
- Create (generada + editada a mano): `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Inc19DocumentosIngreso.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentosIngresoEsquemaTests.cs`

**Interfaces:**
- Produces:
  - `class DocumentoIngreso { long Id; long InstitucionId; long PersonaId; string Tipo=""; DateOnly FechaEmision; DateOnly? FechaVencimiento; long? DocumentoId; string? Observacion; string Estado=EstadoDocumentoIngreso.Registrado; long? RegistradoPor; DateTimeOffset FechaRegistro; long? AnuladoPor; DateTimeOffset? FechaAnulacion; string? MotivoAnulacion; }` (namespace `Gente360.Dominio.Expediente`, POCO plano, patrón referencia §1).
  - `static class TipoDocumentoIngreso { const HojaDelincuencia="hoja_delincuencia"; DictamenMedico="dictamen_medico"; Juramentacion="juramentacion"; DeclaracionNoParentesco="declaracion_no_parentesco"; ConsentimientoDatos="consentimiento_datos"; IReadOnlyList<string> Validos; }` y `static class EstadoDocumentoIngreso { const Registrado="registrado"; Anulado="anulado"; IReadOnlyList<string> Validos; }` (en `CatalogosIngreso.cs`).
  - `interface IDocumentoIngresoRepositorio { Task<IReadOnlyList<DocumentoIngreso>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct=default); Task<DocumentoIngreso?> ObtenerAsync(long institucionId, long id, CancellationToken ct=default); Task RegistrarAsync(long institucionId, DocumentoIngreso registro, Documento? adjunto, long actorId, CancellationToken ct=default); Task<ResultadoAnulacionIngreso> AnularAsync(long institucionId, long id, string motivo, long actorId, CancellationToken ct=default); }` con `enum ResultadoAnulacionIngreso { Anulado, NoExiste, YaAnulado }` (usa `Gente360.Dominio.Documentos.Documento`).
  - `DbSet<DocumentoIngreso> DocumentosIngreso` en `Gente360DbContext`; tabla `documento_ingreso`.

- [ ] **Step 1: Escribir el test de esquema/RLS (falla)**

`DocumentosIngresoEsquemaTests.cs` (patrón `DatosPersonaEsquemaTests`/`RlsSeguridadTests`, referencia §12). Con `IClassFixture<PostgresFixture>`:
```csharp
[Fact] public async Task Insert_y_aislamiento_por_institucion()
// Arrange: DatosTenant admin crea instituciones A y B + una persona en cada una (helper NuevaPersona estilo DiscapacidadTests).
// Inserta un DocumentoIngreso en A usando pg.CrearContextoApp(new ContextoPrueba{InstitucionId=A}):
//   db.DocumentosIngreso.Add(new(){ InstitucionId=A, PersonaId=pA, Tipo=TipoDocumentoIngreso.HojaDelincuencia,
//     FechaEmision=new DateOnly(2026,1,1), FechaVencimiento=new DateOnly(2027,1,1), Estado=EstadoDocumentoIngreso.Registrado,
//     RegistradoPor=1, FechaRegistro=DateTimeOffset.UtcNow }); await db.SaveChangesAsync();
// Assert: contexto app de A ve 1 fila; contexto app de B ve 0 (RLS); el AK (id,institucion_id) y la FK a persona existen (insertar con persona_id inexistente lanza).
```

- [ ] **Step 2: Correr el test → FALLA** (`cd backend && dotnet test --filter DocumentosIngresoEsquemaTests`) — no compila (tipos/DbSet ausentes).

- [ ] **Step 3: Crear entidad y catálogos.** `DocumentoIngreso.cs` con las propiedades del bloque Interfaces. `CatalogosIngreso.cs` con `TipoDocumentoIngreso` y `EstadoDocumentoIngreso` (patrón `TipoDiscapacidad`, referencia §10; valores en minúscula). Sin tildes literales.

- [ ] **Step 4: Crear `IDocumentoIngresoRepositorio.cs`** con la firma del bloque Interfaces y el enum `ResultadoAnulacionIngreso`. `using Gente360.Dominio.Documentos;`.

- [ ] **Step 5: Registrar en DbContext.** Agregar `public DbSet<DocumentoIngreso> DocumentosIngreso => Set<DocumentoIngreso>();` (junto a :41) y, dentro de `ConfigurarExpediente`, un bloque Fluent espejo de `CondicionDiscapacidad` (referencia §2): `ToTable("documento_ingreso")`, `HasColumnName` snake_case para cada propiedad, `tipo`/`estado` `HasMaxLength(30)`, `observacion` `HasMaxLength(1000)`, `motivo_anulacion` `HasMaxLength(500)`, `HasAlternateKey(x=>new{x.Id,x.InstitucionId})`, FK a `Institucion` y FK compuesta a `Persona` (`OnDelete Restrict`), `HasIndex(x=>new{x.InstitucionId,x.PersonaId})` y `HasIndex(x=>new{x.InstitucionId,x.FechaVencimiento})`. `documento_id` es `long?` SIN FK (patrón `documento_dictamen_id`).

- [ ] **Step 6: Generar la migración.** `cd backend && dotnet ef migrations add Inc19DocumentosIngreso -p src/Gente360.Infraestructura -s src/Gente360.Api`.

- [ ] **Step 7: Editar a mano `Up`/`Down`.** En `Up`, tras el `CreateTable`/índices generados, agregar el bloque RLS (referencia §3, verbatim adaptado):
```csharp
foreach (var tabla in new[] { "documento_ingreso" })
{
    migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
    migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
    migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
}
```
No se siembra permiso (se reusa `expediente.*`). `Down` = solo `DropTable("documento_ingreso")` (EF ya lo genera; sin bloque de permisos).

- [ ] **Step 8: Correr el test → PASA** (`dotnet test --filter DocumentosIngresoEsquemaTests`; aplica migraciones vía `MigrateAsync` sobre Testcontainers). Verificar también que la suite de arranque compila: `dotnet build`.

- [ ] **Step 9: Commit** (`git add` dominio, DbContext, migración+Designer+Snapshot, test; `git commit -m "feat(inc19): esquema de documentos de ingreso (entidad, RLS, migracion)"`).

---

### Task 2: Repositorio (registrar atómico, anular, listar)

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Expediente/DocumentoIngresoRepositorio.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (DI del repo, junto a :70-71)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentoIngresoRepositorioTests.cs`

**Interfaces:**
- Consumes: `IDocumentoIngresoRepositorio`, `DocumentoIngreso`, `Documento`, `Bitacora` (Task 1).
- Produces: `class DocumentoIngresoRepositorio(Gente360DbContext db) : IDocumentoIngresoRepositorio`. `RegistrarAsync`: una transacción (`db.Database.BeginTransactionAsync`); si `adjunto` no es null, `db.Documentos.Add(adjunto); SaveChanges;` y `registro.DocumentoId = adjunto.Id`; `registro.Estado=Registrado`, `registro.RegistradoPor=actorId`, `registro.FechaRegistro=UtcNow`; `db.DocumentosIngreso.Add(registro)`; `db.Bitacora.Add(new{ Accion="documento_ingreso_alta", Entidad="documento_ingreso", EntidadId=registro.Id... })` — OJO el EntidadId necesita el Id, así que: SaveChanges del registro primero, luego bitácora con `registro.Id`, SaveChanges, Commit. `AnularAsync`: carga la fila (`institucionId`+`id`); null→`NoExiste`; `Estado==Anulado`→`YaAnulado`; si no, `Estado=Anulado, MotivoAnulacion=motivo, AnuladoPor=actorId, FechaAnulacion=UtcNow`, bitácora `documento_ingreso_anulado`, una tx. `ListarDePersonaAsync`: `AsNoTracking`, filtra `InstitucionId`+`PersonaId`, orden por `Tipo` luego `FechaRegistro` desc. `ObtenerAsync`: por `InstitucionId`+`Id`.

- [ ] **Step 1: Escribir los tests del repo (fallan)** — `DocumentoIngresoRepositorioTests.cs`, con contexto app (`pg.CrearContextoApp`), 1 institución, 1 persona (helpers estilo §12). Los repos se instancian a mano (`new DocumentoIngresoRepositorio(db)`):
```csharp
[Fact] Registrar_con_adjunto_crea_una_fila_y_bitacora()
  // adjunto Documento (PersonaId, TipoDocumentalId de un tipo sembrado a mano, Huella de 64, Referencia, Tamano, Normal)
  // tras RegistrarAsync: 1 Documento, 1 DocumentoIngreso con DocumentoId==doc.Id, 1 bitacora Accion="documento_ingreso_alta".
[Fact] Registrar_sin_adjunto_deja_DocumentoId_null()
[Fact] Anular_marca_estado_y_motivo_y_segunda_vez_YaAnulado()
  // primera → Anulado (estado/motivo/anuladoPor/fecha + bitacora "documento_ingreso_anulado"); segunda → YaAnulado; id inexistente → NoExiste.
[Fact] Listar_ordena_y_filtra_por_persona()
```

- [ ] **Step 2: Correr → FALLA** (`dotnet test --filter DocumentoIngresoRepositorioTests`).

- [ ] **Step 3: Implementar `DocumentoIngresoRepositorio`** según el bloque Interfaces (patrón tx de `DocumentoRepositorio.AgregarAsync` y de anulación `ConstanciaRepositorio`, referencia §5/§8; bitácora en la misma tx, referencia §8 mecanismo 1). No llamar a `DocumentoRepositorio.AgregarAsync` (abre su propia tx): agregar el `Documento` directo al `db` dentro de la tx del registro.

- [ ] **Step 4: Registrar DI** en `Program.cs`: `builder.Services.AddScoped<Gente360.Dominio.Expediente.IDocumentoIngresoRepositorio, Gente360.Infraestructura.Expediente.DocumentoIngresoRepositorio>();`.

- [ ] **Step 5: Correr → PASA.** `dotnet test --filter DocumentoIngresoRepositorioTests`.

- [ ] **Step 6: Commit** (`feat(inc19): repositorio de documentos de ingreso (registrar atomico, anular)`).

---

### Task 3: Endpoints persona-scoped + autoservicio + tipo documental

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/DocumentosIngresoEndpoints.cs`
- Modify: `backend/src/Gente360.Infraestructura/Expediente/TiposDocumentalesPersona.cs` (nuevo código + `AsegurarIngresoAsync`)
- Modify: `backend/src/Gente360.Api/Program.cs` (`app.MapDocumentosIngreso();` junto a :319-320)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentosIngresoTests.cs`

**Interfaces:**
- Consumes: `IDocumentoIngresoRepositorio` (Task 2), `IDocumentoRepositorio`/`IAlmacenObjetos`/`CalculadoraHuella`/`TiposDocumentalesPersona`, `ActorHelper`/`AlcanceHelper`, `IPersonaRepositorio`, `ContextoInstitucionPeticion`.
- Produces: rutas bajo `/personas/{id:long}/documentos-ingreso` (`.RequireAuthorization()`):
  - `GET ""` → `{ checklist: ChecklistDto[], items: DocumentoIngresoDto[] }` (expediente.ver).
  - `POST ""` multipart (`tipo`, `fechaEmision`, `fechaVencimiento?`, `observacion?`, `archivo?`) → 201 `DocumentoIngresoDto` (expediente.editar).
  - `POST "/{did:long}/anular"` JSON `{motivo}` → 204/404/409 (expediente.editar).
  - `GET "/{did:long}/archivo"` → `Results.File` / 404 (expediente.ver).
  - `GET /me/documentos-ingreso` y `GET /me/documentos-ingreso/{did:long}/archivo` (solo lectura, patrón `Propia`/inline de §9).
  - `record DocumentoIngresoDto(long Id, string Tipo, DateOnly FechaEmision, DateOnly? FechaVencimiento, bool Vencido, long? DocumentoId, string? Observacion, string Estado, DateTimeOffset FechaRegistro, string? MotivoAnulacion, DateTimeOffset? FechaAnulacion)` + `record ChecklistDto(string Tipo, string Estado)` (estado ∈ `pendiente|vigente|vencido`), ambos con `Dto(...)` estático reutilizable por `/me`.
  - En `TiposDocumentalesPersona`: `const string DocumentoIngreso = "documento-ingreso";` + `Task<long> AsegurarIngresoAsync(Gente360DbContext db, long inst, CancellationToken ct=default)` (espejo de `AsegurarAsync`, nombre "Documento de ingreso").

- [ ] **Step 1: Escribir los tests de endpoint (fallan)** — `DocumentosIngresoTests.cs` (patrón `DiscapacidadTests`/`FotoPersonaTests`, referencia §12). Usuarios: `lector` (`expediente.ver`,`personas.ver`), `editor` (`expediente.ver`,`expediente.editar`,`personas.ver`), `acotado` (UsuarioPoblacion). Casos:
```csharp
Sin_permiso_403()                 // usuario sin expediente.ver → GET 403
Registrar_lista_y_checklist()     // POST multipart hoja_delincuencia con archivo → 201; GET items tiene 1; checklist hoja_delincuencia="vigente", resto "pendiente"
Registrar_sin_archivo_ok()        // POST sin 'archivo' → 201, DocumentoId null
Vencido_en_checklist()            // registrar con FechaVencimiento pasada → checklist "vencido", Vencido=true
Validaciones_422()                // tipo inválido / fechaEmision futura / fechaVencimiento<emision / observacion>1000 → 422
Anular_204_luego_409()            // anular → 204; segundo anular → 409; motivo vacío → 422; id inexistente → 404
Descargar_archivo()               // GET /{did}/archivo del registro con adjunto → 200 (bytes); registro sin adjunto → 404
Fuera_de_alcance_404()            // acotado sobre persona de otra unidad → GET/POST 404 (patrón DiscapacidadTests.Fuera_de_alcance_404)
Otra_institucion_404()
Autoservicio_me_solo_lectura()    // dueño: GET /me/documentos-ingreso lista la suya + checklist; descarga su adjunto; (no hay POST /me → 405)
```
Multipart: `MultipartFormDataContent` con `ByteArrayContent` parte "archivo" + `StringContent` para `tipo`/`fechaEmision`/... (patrón `FotoPersonaTests`/`DocumentosConfidencialidadTests`, §12).

- [ ] **Step 2: Correr → FALLA** (`dotnet test --filter DocumentosIngresoTests`).

- [ ] **Step 3: `TiposDocumentalesPersona.AsegurarIngresoAsync`** — agregar el `const` y el método espejo de `AsegurarAsync` (referencia §5), código `"documento-ingreso"`.

- [ ] **Step 4: Implementar `DocumentosIngresoEndpoints`.** Grupo con `ActorConPermiso` inline (espejo de `DiscapacidadEndpoints.ActorCon` pero con recurso fijo `"expediente"` y acción `"ver"`/`"editar"`, referencia §4.1 + patrón `VacacionesEndpoints.cs:50`). Orden 403→404 (`AlcanceHelper.EnAlcanceAsync` + `personas.ObtenerAsync`)→422. POST: `HasFormContentType`, límite 10 MiB (patrón foto §5, pero `Invalido`→**422** para campos; 413 por tamaño), parse de `tipo`/fechas/observación, validar contra `TipoDocumentoIngreso.Validos`, `fechaEmision` no futura, `fechaVencimiento>=fechaEmision`; si viene `archivo`: `CalculadoraHuella.Sha256Async` → `IAlmacenObjetos.GuardarAsync` → construir `Documento{ PersonaId=id, TipoDocumentalId=await AsegurarIngresoAsync(...), Nombre, HuellaSha256, ReferenciaObjeto, TamanoBytes, Confidencialidad=NivelConfidencialidad.Normal }`; `repo.RegistrarAsync(inst, registro, adjunto, actor.Id, ct)`; 201 `Dto`. Checklist: por cada `TipoDocumentoIngreso.Validos`, derivar estado del último registro `Estado==Registrado` de ese tipo (ninguno→`pendiente`; `FechaVencimiento<hoy`→`vencido`; si no→`vigente`), `hoy = DateOnly.FromDateTime(DateTime.UtcNow)`. `/archivo`: cargar registro (`ObtenerAsync`), validar `registro.PersonaId==id`, si `DocumentoId is null`→404, cargar `Documento` (`IDocumentoRepositorio.ObtenerAsync`) y `DocumentosEndpoints.Descargar`. `/me/...`: patrón inline de `/me/dependientes` (§4.2) con `actor.PersonaId`. `.DisableAntiforgery()` en el POST multipart.

- [ ] **Step 5: Registrar** `app.MapDocumentosIngreso();` en `Program.cs` (junto a :319-320).

- [ ] **Step 6: Correr → PASA.** `dotnet test --filter DocumentosIngresoTests`.

- [ ] **Step 7: Commit** (`feat(inc19): endpoints de documentos de ingreso (RH + autoservicio)`).

---

### Task 4: Alerta de vencimiento (Notificaciones)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (`_todos`)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorVencimientos.cs` (`GenerarVencimientosAsync` + `Plantilla`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentosIngresoVencimientoTests.cs` (o extender `GeneradorVencimientosTests.cs`)

**Interfaces:**
- Consumes: `DocumentoIngreso`/`DbSet` (Task 1), el pipeline existente (`ProcesarItemAsync`, `CatalogoTiposNotificacion`, `GeneradorVencimientos`).
- Produces: tipo `"venc_documento_ingreso"` en el catálogo con destino `[new ReglaDestino.RolConPermiso("expediente","editar")]`, severidad `Aviso`, canal `SoloCorreo`; bloque aditivo en `GenerarVencimientosAsync`; `case` en `Plantilla`.

- [ ] **Step 1: Escribir el test (falla)** — patrón `GeneradorVencimientosTests` (§7.3): institución + persona + usuario RH con `("expediente","editar")` (ligado o no); insertar `DocumentoIngreso` `Registrado` con `FechaVencimiento = Hoy.AddDays(10)` (cae en banda 15). Aserciones:
```csharp
// primera corrida: crea >=1 notificacion tipo "venc_documento_ingreso", ClaveDedup contiene ":15:" y el entidadId = id del documento_ingreso.
// segunda corrida: 0 (idempotente por banda).
// un documento con FechaVencimiento = Hoy.AddDays(-1) (vencido) NO notifica; uno Anulado NO notifica; uno a +40 dias NO notifica.
```
Construir el generador a mano como en §7.3.

- [ ] **Step 2: Correr → FALLA** (`dotnet test --filter DocumentosIngresoVencimiento` o la clase elegida).

- [ ] **Step 3: Agregar el tipo al catálogo.** En `_todos` (antes del `];`): `new("venc_documento_ingreso", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("expediente","editar")], SoloCorreo),`.

- [ ] **Step 4: Agregar el bloque al generador.** En `GenerarVencimientosAsync`, tras el bloque de certificaciones y antes de `return creadas;` (§7.3 punto 2): consulta `db.DocumentosIngreso.AsNoTracking().Where(d => d.InstitucionId==inst && d.Estado==EstadoDocumentoIngreso.Registrado && d.FechaVencimiento != null && d.FechaVencimiento >= hoy && d.FechaVencimiento <= limite)` → por cada uno `creadas += await ProcesarItemAsync(inst, hoy, "venc_documento_ingreso", "documento_ingreso", d.Id.ToString(), d.FechaVencimiento!.Value, null, d.PersonaId, ct);`. Agregar `case "venc_documento_ingreso" => ("Documento de ingreso por vencer", "Un documento de ingreso de un funcionario est\u00e1 por vencer.", "/personas")` a `Plantilla`.

- [ ] **Step 5: Correr → PASA.** `dotnet test --filter DocumentosIngresoVencimiento`.

- [ ] **Step 6: Commit** (`feat(inc19): alerta de vencimiento de documentos de ingreso`).

---

### Task 5: Frontend — pestaña "Documentos de ingreso" (Expediente 360)

**Files:**
- Create: `frontend/src/app/features/expediente/documentos-ingreso.ts` + `documentos-ingreso.html`
- Modify: `frontend/src/app/features/expediente/expediente.ts` y `expediente.html` (pestaña nueva)
- Modify: `frontend/src/app/core/api/expediente.api.ts` (`ExpedienteApi`/`ExpedienteAcciones`)
- Modify: `frontend/src/app/core/api/personas.api.ts` (catálogo de etiquetas)
- Test: `frontend/src/app/features/expediente/documentos-ingreso.spec.ts`

**Interfaces:**
- Consumes: endpoints de Task 3; `Autorizacion.tienePermiso('expediente.editar')` (§11.3); `ApiService`/`descargar` (§11.4).
- Produces: `DocumentoIngresoMeta`/`ChecklistItem` (tipos espejo del DTO), `ExpedienteApi.documentosIngreso(id): Promise<{checklist:ChecklistItem[];items:DocumentoIngresoMeta[]}>`, `ExpedienteAcciones.registrarDocumentoIngreso(id, FormData): Promise<DocumentoIngresoMeta>` / `anularDocumentoIngreso(id, did, motivo): Promise<void>` / descarga vía `api.descargar(`/personas/${id}/documentos-ingreso/${did}/archivo`, nombre)`; `TIPOS_DOCUMENTO_INGRESO` + `textoCatalogo` en `personas.api.ts`; selector `g360-documentos-ingreso` (`input.required<number>() personaId`, `output subido/cambiado`).

- [ ] **Step 1: Escribir el spec (falla)** — `documentos-ingreso.spec.ts` (Vitest + `HttpTestingController`, patrón `documento-carga.spec.ts`, §11.7):
```ts
// monta el componente con personaId=7; espera GET /personas/7/documentos-ingreso y renderiza checklist (5 filas) + items.
// registrar: arma FormData y hace POST /personas/7/documentos-ingreso (r.request.body instanceof FormData).
// con permiso 'expediente.editar' ausente: no muestra el boton "Registrar"/"Anular" (Autorizacion mock).
```

- [ ] **Step 2: Correr → FALLA** (`cd frontend && npm test -- documentos-ingreso`).

- [ ] **Step 3: Servicios y catálogo.** Agregar métodos a `ExpedienteApi`/`ExpedienteAcciones` (§11.4) y `TIPOS_DOCUMENTO_INGRESO = [{valor:'hoja_delincuencia',texto:'Hoja de delincuencia'},...]` + estados a `personas.api.ts`.

- [ ] **Step 4: Implementar `documentos-ingreso.ts/.html`.** Standalone OnPush, signals; `effect` que carga por `personaId()` (guardas de carrera como `datos-familiares`, §11.5). Render: tarjeta de **checklist** (5 requisitos con distintivo Vigente/Vencido/Pendiente), tabla de items (tipo, emisión, vencimiento, estado, descargar, anular). Formulario "Registrar" (select tipo, fechaEmision, fechaVencimiento opcional, observación, archivo) → `FormData` → `registrarDocumentoIngreso`. Botones Registrar/Anular ocultos salvo `auth.tienePermiso('expediente.editar')` (§11.3). Errores con `mensajeAccion`. CSS < 12 KB.

- [ ] **Step 5: Enganchar la pestaña en `expediente.ts/.html`** (§11.2 pasos 1-6): literal `'documentos-ingreso'` en `type Pestana`; entrada en `todasPestanas` (texto "Documentos de ingreso"); `signal<Carga<...>>` + `case` en `cargarPestana` → `this.api.documentosIngreso(id)`; `@case` en `expediente.html` que monta `<g360-documentos-ingreso [personaId]="idPersona()" (cambiado)="recargar pestaña" />`; agregar el componente a `imports` del `@Component`.

- [ ] **Step 6: Correr → PASA** (`npm test -- documentos-ingreso` y `npm test -- expediente`), y `npx ng build` (verifica tope CSS).

- [ ] **Step 7: Commit** (`feat(inc19): pestana de documentos de ingreso en el expediente`).

---

### Task 6: Frontend — autoservicio "Mis documentos de ingreso"

**Files:**
- Modify: `frontend/src/app/core/api/autoservicio.api.ts` (`AutoservicioApi`)
- Modify: `frontend/src/app/features/mi-expediente/mi-expediente.ts` y `mi-expediente.html`
- Test: `frontend/src/app/features/mi-expediente/mi-expediente.spec.ts` (extender)

**Interfaces:**
- Consumes: `GET /me/documentos-ingreso` y `/me/documentos-ingreso/{did}/archivo` (Task 3); tipos de Task 5.
- Produces: `AutoservicioApi.misDocumentosIngreso(): Promise<{checklist;items}>` y `descargarDocumentoIngreso(did, nombre)`; signal + sección solo lectura en `mi-expediente`.

- [ ] **Step 1: Escribir el spec (falla)** — extender `mi-expediente.spec.ts`: espera `GET /me/documentos-ingreso` y renderiza la sección (checklist + tabla solo lectura con descargar); sin botones de registrar/anular.

- [ ] **Step 2: Correr → FALLA** (`cd frontend && npm test -- mi-expediente`).

- [ ] **Step 3: `AutoservicioApi`** — agregar `misDocumentosIngreso()` (captura 404→`{checklist:[],items:[]}` o lista vacía) y `descargarDocumentoIngreso(did, nombre)` (§9/§11.6).

- [ ] **Step 4: `mi-expediente.ts/.html`** — signal `documentosIngreso`, cargar junto al resto; sección "Mis documentos de ingreso" (checklist + tabla solo lectura con descargar), patrón de la tabla de documentos existente (§11.6). Sin escritura.

- [ ] **Step 5: Correr → PASA** (`npm test -- mi-expediente`) y `npx ng build`.

- [ ] **Step 6: Commit** (`feat(inc19): mis documentos de ingreso en autoservicio`).

---

## Notas de ejecución
- Correr backend tests requiere Docker (Testcontainers Postgres 17). El worker de Notificaciones está inactivo en entorno `Testing` (los tests llaman al generador directo).
- Orden de tareas: 1→2→3 (backend secuencial, dependen de interfaces), 4 (tras 1), 5 (tras 3), 6 (tras 3 y 5 para reusar tipos). 
- Al terminar: `superpowers:finishing-a-development-branch` (suite completa + PR a `main`). Otorgar `expediente.*` a roles no-admin ya está hecho en QA/prod; no requiere acción de despliegue nueva (los adjuntos de ingreso usan los permisos existentes).
