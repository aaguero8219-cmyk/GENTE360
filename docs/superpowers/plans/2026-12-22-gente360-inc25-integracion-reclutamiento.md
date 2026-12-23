# Inc 25 — Integración Reclutamiento (TH) — Plan de implementación

> **Para ejecutores:** SUB-SKILL REQUERIDA: usar superpowers:subagent-driven-development. Los pasos usan checkbox (`- [ ]`).

**Goal:** Implementar el lado Talento Humano del contrato v1 de integración con Reclutamiento y Selección (RS): empujar catálogos, recibir resultados (webhook+poll), traer a la persona al expediente y confirmar ingreso.

**Architecture:** Reusar los patrones del repo: `RubricaOpciones`/`ClienteRubrica` (config+cliente saliente), `RubricaCallbackEndpoints` (webhook HMAC entrante), `NotificacionesWorker` (hosted service por institución). Dos tablas nuevas por-institución con RLS. Frontend Angular 22 standalone+signals.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL (migraciones), Angular 22, xUnit + Testcontainers, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-22-gente360-inc25-integracion-reclutamiento-design.md` + contrato `docs/integracion/2026-12-19-contrato-reclutamiento-talento-humano.md`.

## Global Constraints

- Strings `.cs` y templates Angular: NUNCA tildes/ñ literales → `\u00XX`. Verificar sobre el blob commiteado (`git show <commit>:<ruta>` + conteo `grep -oE '\\u00(e1|e9|ed|f3|fa|f1)'`).
- Esquema SOLO por migración EF (no `EnsureCreated`, no SQL suelto). Tabla nueva = por-institución: `institucion_id`, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`, `GRANT ... ON <t> TO gente360_app`. Copiar el patrón textual de la migración Inc21.
- Secretos (llave, secreto webhook) solo user-secrets/entorno; `appsettings.json` placeholders. Nunca al repo/BD/navegador.
- Cliente saliente tipado (patrón `ClienteRubrica`): base URL de opciones, `Authorization: Bearer <llave>`, y si hay Cloudflare Access `CF-Access-Client-Id`/`CF-Access-Client-Secret`. No 2xx → excepción tipada (estado+mensaje).
- Webhook y workers fijan el tenant imperativamente en `ContextoInstitucionPeticion` dentro de un scope nuevo ANTES de tocar tablas con RLS (patrón `NotificacionesWorker`).
- El server autoriza (gate de permiso); el front solo oculta UI.
- Commits sin tildes, terminan `Co-Authored-By: Claude Opus 4.8 <noreply@anthropic.com>`.
- **Proyecto de pruebas:** uno solo, `backend/tests/Gente360.Pruebas/`. Pruebas PURAS (sin BD, con dobles/handler falso) van en `Unidad/Reclutamiento/`; pruebas con BD/API (Testcontainers) van en `Integracion/Reclutamiento/`. NO existen proyectos `*.Tests` separados.

## Review Focus

1. Firma HMAC inválida/ausente en webhook → `401`, sin efectos (Tarea 5).
2. Webhook repetido (mismo `id`) → `200` sin duplicar expediente ni fila (Tarea 5).
3. Aviso viejo (`X-Reclutamiento-Fecha` > 5 min) → descartar (Tarea 5).
4. Concurso desierto (`persona` null) → fila `Desierto`+motivo, sin crear persona ni descargar (Tarea 5).
5. Persona ya existe por cédula → ligar; nueva → crear expediente (Tarea 5).
6. `PUT` con unidad inexistente → cliente propaga `422` con detalle; sync no se rompe (Tareas 2, 4).
7. RS deshabilitado/sin llave `503` o llave inválida `401` → degradar con mensaje, no excepción cruda (Tareas 2, 4, 7).
8. Documento `404` al descargar → se omite ese adjunto y se sigue (Tarea 5).
9. Derivación de ocupación de plaza (Activa sin nombramiento=Vacante; con vigente=Ocupada; Congelada=Especial) (Tarea 4).

---

### Task 1: Opciones de configuración + registro con gate `Habilitado`

**Files:**
- Create: `backend/src/Gente360.Dominio/Reclutamiento/ReclutamientoOpciones.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (enlazar opciones siempre; registrar cliente saliente solo si `Habilitado`)
- Modify: `backend/src/Gente360.Api/appsettings.json` (sección `Reclutamiento` con placeholders)
- Test: `backend/tests/Gente360.Pruebas/Unidad/Reclutamiento/ReclutamientoOpcionesTests.cs`

**Interfaces — Produces:** `ReclutamientoOpciones` con `const string Seccion = "Reclutamiento"`, `bool Habilitado`, `string BaseUrl`, `string Llave`, `string SecretoWebhook`, `string? CfAccessClientId`, `string? CfAccessClientSecret`.

- [ ] Test: bind de la sección `Reclutamiento` llena las propiedades; `Habilitado=false` por defecto. Assert valores.
- [ ] Implementar la clase (espejo de `RubricaOpciones`), con doc-comment (sin tildes literales en strings si hubiera).
- [ ] Program.cs: `AddOptions<ReclutamientoOpciones>().Bind(...)` SIEMPRE; `AddHttpClient<IClienteReclutamiento,ClienteReclutamiento>` SOLO si `Habilitado` (como RÚBRICA, líneas ~180-190).
- [ ] appsettings.json: `"Reclutamiento": { "Habilitado": false, "BaseUrl": "", "Llave": "", "SecretoWebhook": "", "CfAccessClientId": "", "CfAccessClientSecret": "" }`.
- [ ] Correr pruebas; commit.

### Task 2: Cliente saliente tipado a RS

**Files:**
- Create: `backend/src/Gente360.Dominio/Reclutamiento/IClienteReclutamiento.cs` (interfaz + DTOs + excepción)
- Create: `backend/src/Gente360.Infraestructura/Reclutamiento/ClienteReclutamiento.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/Reclutamiento/ClienteReclutamientoTests.cs` (HttpMessageHandler falso)

**Interfaces — Produces:**
- DTOs (JSON Web): `UnidadRs(string Codigo, string Nombre)`; `PlazaRs(string Codigo, string Cargo, string Clase, string Unidad, string Estado, string? Ocupante, string? Jornada, string? BandaSalarial, string? Vence)`; `ResultadoPut(bool Ok, int Creados, int Actualizados, IReadOnlyList<RechazoRs> Rechazados)`; `SeleccionadoRs(...)` modelando la §3.5 del contrato con **tolerancia a campos ausentes/nuevos** (propiedades nullable; conservar el JSON crudo para `payload`); `EstadoRs(bool Ok, string Api, int Version, string Ambiente, string Hora)`; `IngresoRs(string Estado, string? FechaIngreso, string? NumeroEmpleado, string? Observacion)`.
- `IClienteReclutamiento`: `Task<EstadoRs> EstadoAsync(ct)`; `Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs>, bool todoONada, ct)`; `Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs>, bool todoONada, ct)`; `Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? desde, ct)`; `Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, ct)`; `Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string urlRelativa, ct)`; `Task ConfirmarIngresoAsync(string concurso, IngresoRs ingreso, ct)`.
- `ErrorReclutamientoException(int Estado, string Mensaje, IReadOnlyList<RechazoRs>? Detalle)`.

- [ ] Test: cabecera `Authorization: Bearer <llave>` presente; si hay CF Access, las dos cabeceras `CF-Access-*`. (handler falso inspecciona la petición)
- [ ] Test: respuesta 200 de `PUT /plazas` se deserializa a `ResultadoPut`.
- [ ] Test: `422` de `PUT` → `ErrorReclutamientoException` con `Estado=422` y `Detalle` poblado desde `{ error, detalle:[...] }`.
- [ ] Test: `401`/`503` → excepción con el estado correspondiente y mensaje.
- [ ] Test: `SeleccionadoAsync` devuelve el DTO y el **json crudo** (para `payload`), tolera campos ausentes.
- [ ] Implementar `ClienteReclutamiento` (base URL de opciones, cabeceras en el ctor como RÚBRICA; rutas de §3; helper `AsegurarAsync` que lee `{error,detalle}`; `Content-Type: application/json`).
- [ ] Correr pruebas; commit.

### Task 3: Migración `Inc25Reclutamiento` + entidades + repos

**Files:**
- Create: `backend/src/Gente360.Dominio/Reclutamiento/SeleccionReclutamiento.cs`, `EventoReclutamientoRecibido.cs`, `ISeleccionReclutamientoRepositorio.cs`, `IEventoReclutamientoRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Reclutamiento/SeleccionReclutamientoRepositorio.cs`, `EventoReclutamientoRepositorio.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + mapeo + seed permiso `reclutamiento.gestionar`)
- Create (generada): migración `Migraciones/*_Inc25Reclutamiento.cs` vía `dotnet ef migrations add Inc25Reclutamiento` + SQL de RLS/policy/GRANT como Inc21
- Test: `backend/tests/Gente360.Pruebas/Integracion/Reclutamiento/SeleccionReclutamientoRepositorioTests.cs`

**Interfaces — Produces:** entidades y repos de §5 del diseño; `estado_local` y `resultado` como enums mapeados a texto; `payload` jsonb (string).

- [ ] Test (Testcontainers): insertar selección en institución A no es visible en institución B (RLS); único `(institucion_id, concurso)`; dedupe `(institucion_id, evento_id)`.
- [ ] Implementar entidades + repos (patrón de repos existentes).
- [ ] Mapear en DbContext; agregar `reclutamiento.gestionar` al seed de permisos (en la migración, como Inc previos siembran permisos).
- [ ] `dotnet ef migrations add Inc25Reclutamiento --project ...Infraestructura --startup-project ...Infraestructura`; añadir a mano el SQL idempotente de RLS/policy/GRANT por tabla (copiar patrón Inc21). Declarar las 2 tablas en `TablasSinSembrar` del barrido NoFugaTests.
- [ ] Correr pruebas; commit.

### Task 4: Mapeador de catálogos + servicio de sincronización + endpoint admin

**Files:**
- Create: `backend/src/Gente360.Dominio/Reclutamiento/MapeadorCatalogoReclutamiento.cs` (puro), `ISincronizadorReclutamiento.cs`
- Create: `backend/src/Gente360.Infraestructura/Reclutamiento/SincronizadorReclutamiento.cs`
- Create: `backend/src/Gente360.Api/Endpoints/ReclutamientoIntegracionEndpoints.cs` (estado + sincronizar)
- Modify: `Program.cs` (registrar servicios + `app.MapReclutamientoIntegracion()`)
- Test: `backend/tests/Gente360.Pruebas/Unidad/Reclutamiento/MapeadorCatalogoReclutamientoTests.cs`

**Interfaces — Consumes:** `IClienteReclutamiento` (T2), repos de plaza/nombramiento/unidad existentes. **Produces:** `MapeadorCatalogoReclutamiento.AUnidadRs(Unidad)`, `.APlazaRs(Plaza, nombramientoVigente?, claseNombre?)` con la **regla R-25-1**; `ISincronizadorReclutamiento.SincronizarTodoAsync(ct)` → `ResultadoSync(int unidades, int plazas, IReadOnlyList<RechazoRs> rechazados)`.

- [ ] Test (mapeador, puro): plaza `Activa` sin nombramiento vigente → `Estado="Vacante"`, `Ocupante` vacío; con nombramiento vigente → `"Ocupada"` + nombre; `Congelada`/`Eliminada` → `"Especial"`; `cargo` ← clase de puesto; `bandaSalarial` ← CategoriaSalarial.
- [ ] Test: `SincronizarTodoAsync` envía unidades ANTES que plazas; lotes ≤2000; propaga rechazados de un `422` con `todoONada:false` sin lanzar.
- [ ] Implementar mapeador + sincronizador (deriva ocupación consultando nombramientos vigentes por plaza).
- [ ] Endpoint `POST /integracion/reclutamiento/sincronizar` (gate admin institución) y `GET /integracion/reclutamiento/estado` (gate `reclutamiento.gestionar`; proxy a `EstadoAsync`; si deshabilitado → 200 con `{habilitado:false}`).
- [ ] Correr pruebas; commit.

### Task 5: Receptor de webhook (HMAC) + orquestador de intake

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ReclutamientoWebhookEndpoints.cs` (AllowAnonymous, HMAC)
- Create: `backend/src/Gente360.Dominio/Reclutamiento/IProcesadorSeleccion.cs`; `backend/src/Gente360.Infraestructura/Reclutamiento/ProcesadorSeleccion.cs`
- Modify: `Program.cs` (`app.MapReclutamientoWebhook()` + registro)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Reclutamiento/ReclutamientoWebhookTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/Reclutamiento/ProcesadorSeleccionTests.cs`

**Interfaces — Consumes:** repos T3, `IClienteReclutamiento`, repos persona/documento/almacén. **Produces:** `IProcesadorSeleccion.ProcesarAsync(string concurso, long institucionId, SeleccionadoRs dto, string jsonCrudo, ct)` → crea/actualiza `seleccion_reclutamiento`, ubica persona por `NumeroIdentificacion` o crea expediente (Nombre/apellidos best-effort desde `persona.nombre`, `Correo`, `Telefono`, `Direccion`←provincia), descarga documentos `tieneArchivo` y adjunta como `Documento` (omite 404); `desierto` → fila `Desierto`+motivo sin persona. Idempotente por `(institucion, concurso)`.

- [ ] Test: firma HMAC inválida → `401`, nada persiste. (calcula firma = `sha256=HMAC(secreto, fecha+"."+cuerpo)`)
- [ ] Test: `X-Reclutamiento-Fecha` con diferencia > 5 min → descartado (400/401), nada persiste.
- [ ] Test: mismo `id` dos veces → segunda llamada `200` y NO duplica fila `evento_reclutamiento_recibido` ni expediente.
- [ ] Test: evento `concurso.desierto` → fila `Desierto`+motivo, 0 personas creadas, 0 descargas.
- [ ] Test (procesador): cédula ya existe → liga `persona_id`, no crea; cédula nueva → crea expediente con los campos mapeados.
- [ ] Test (procesador): documento con `tieneArchivo:true` que da `404` → se omite y continúa con los demás.
- [ ] Implementar webhook (clonar `RubricaCallbackEndpoints`: bytes crudos → HMAC tiempo constante → fijar institución desde `datos.ambiente`/payload → dedupe → responder 200 y procesar) y el procesador.
- [ ] Correr pruebas; commit.

### Task 6: Worker de respaldo (poll) + sync nocturna

**Files:**
- Create: `backend/src/Gente360.Api/Reclutamiento/ReclutamientoWorker.cs` (BackgroundService; patrón `NotificacionesWorker`: por institución, scope con tenant fijado, salta loop en `Testing`, métodos públicos para test)
- Modify: `Program.cs` (`AddHostedService<ReclutamientoWorker>()` solo si `Habilitado`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Reclutamiento/ReclutamientoWorkerTests.cs`

**Interfaces — Consumes:** `IClienteReclutamiento`, `IProcesadorSeleccion` (T5), `ISincronizadorReclutamiento` (T4). **Produces:** `ReclutamientoWorker.PasarPendientesAsync(ct)` (hora: `GET /seleccionados?pendientes=true` → procesar cada uno) y `PasarSyncNocturnaAsync(ct)` (una vez al día).

- [ ] Test: `PasarPendientesAsync` consulta pendientes y llama al procesador por cada resultado, con el tenant fijado (cliente+procesador falsos).
- [ ] Implementar worker (loop delgado; cadencia por opciones; `Testing` no corre el loop).
- [ ] Correr pruebas; commit.

### Task 7: Endpoints de bandeja + confirmación de ingreso

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ReclutamientoEndpoints.cs`
- Modify: `Program.cs` (`app.MapReclutamiento()`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/Reclutamiento/ReclutamientoEndpointsTests.cs`

**Interfaces — Consumes:** repos T3, `IClienteReclutamiento`, `IProcesadorSeleccion`. Rutas de §6 del diseño: `GET /reclutamiento/selecciones[?estado=]`, `GET /reclutamiento/selecciones/{concurso}`, `POST /reclutamiento/selecciones/{concurso}/sincronizar`, `POST /reclutamiento/selecciones/{concurso}/ingreso`. Todas gate `reclutamiento.gestionar`, acotadas por institución.

- [ ] Test: bandeja solo devuelve selecciones de la institución del actor; `estado` filtra.
- [ ] Test: `POST .../ingreso` con `nombrado` sin `fechaIngreso` → `400`; con fecha → llama `ConfirmarIngresoAsync` y refleja `estado_local=Nombrado`.
- [ ] Test: concurso inexistente → `404`.
- [ ] Implementar endpoints (DTOs de salida sin datos sensibles de no seleccionados).
- [ ] Correr pruebas; commit.

### Task 8: Frontend — API, bandeja, estado, navegación

**Files:**
- Create: `frontend/src/app/core/api/reclutamiento.api.ts`
- Create: `frontend/src/app/features/reclutamiento/reclutamiento.ts` (+ `.spec.ts`)
- Modify: `frontend/src/app/app.routes.ts` (ruta `/reclutamiento` con `permisoGuard('reclutamiento.gestionar')`)
- Modify: `frontend/src/app/shared/layout/shell.ts` (ítem `Reclutamiento`, `solo:'institucion'`, `permiso:'reclutamiento.gestionar'`)

**Interfaces — Consumes:** endpoints T4/T7. **Produces:** `ReclutamientoApi` (signals/observables como el resto del front) + componente standalone.

- [ ] Test (Vitest): `ReclutamientoApi` arma bien las rutas; el componente muestra selecciones y oculta acciones sin permiso.
- [ ] Implementar API + bandeja (lista + detalle: persona, documentos con enlace de descarga vía backend, nómina elegibles; acciones: traer al expediente / ir a nombramiento / registrar ingreso nombrado|renuncio|no_se_presento) + bloque de estado de integración (habilitado/ambiente + botón sincronizar para admin). Sin tildes literales en templates.
- [ ] Nav + ruta. Build prod OK (`npm run build`).
- [ ] Correr Vitest + build; commit.

## Self-Review

- **Cobertura del contrato:** §2 config (T1) · §2.2 auth Bearer+CF (T2) · §3.1 estado (T4) · §3.2 unidades + §3.3 plazas + 422 (T2,T4) · §3.4 concursos (lectura; opcional en bandeja) · §3.5 seleccionados + §3.6 documentos (T2,T5) · §3.7 ingreso (T2,T7) · §4 webhook+firma (T5) · §4.5 poll respaldo (T6) · §5 recetas (T4-T7) · §6 Ley 8968: solo seleccionados, secretos en config (T1,T5,diseño).
- **Tipos:** `ResultadoPut`/`RechazoRs`/`SeleccionadoRs` definidos en T2 y consumidos en T4/T5/T7; `IProcesadorSeleccion` en T5 consumido en T6/T7; `ReclutamientoOpciones` en T1 consumido en T2/T5/T6.
- **Review Focus:** las 9 líneas tienen prueba en su tarea dueña (T2/T4/T5).
- **Proporción:** el plan nombra interfaces y pruebas; los cuerpos los escribe el implementador.
