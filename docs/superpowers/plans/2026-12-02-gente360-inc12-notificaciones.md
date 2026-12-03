# Gente 360 — Incremento 12: Alertas y notificaciones — plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un motor transversal de alertas y notificaciones (campana in-app + correo + Web Push) alimentado
por un worker en segundo plano que materializa, idempotente y por institución, notificaciones a partir de
la bitácora (eventos), consultas de vencimientos y las bandejas de aprobación (digest), con ruteo fijo por
tipo — sin tocar el núcleo transaccional de los módulos existentes.

**Architecture:** 4 tablas nuevas por-institución (`notificacion`, `entrega_notificacion`,
`suscripcion_push`, `cursor_notificacion`) con RLS + doble barrera. La **bitácora es la fuente de eventos**
(el generador la escanea desde un cursor; cero cambios al commit de otros módulos). Un `BackgroundService`
itera instituciones (scope + tenant por institución, rol app), corre generadores (eventos/vencimientos/
digest) y procesa una cola de entrega con canales enchufables (`ICanalEntrega`: correo SMTP/MailKit, push
VAPID/WebPush). Frontend Angular 22: campana (poll), vista "Mis notificaciones", y Service Worker propio
para Web Push (green field).

**Tech Stack:** .NET 10 Minimal API + `BackgroundService` + EF Core 10 + Npgsql + PostgreSQL (RLS, rol
`gente360_app`); MailKit (correo), WebPush (VAPID); xUnit + Testcontainers. Angular 22 standalone + signals
(zoneless, OnPush), Service Worker propio (sin ngsw), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-02-gente360-inc12-notificaciones-design.md`

## Global Constraints

- **Multiinstitución doble barrera:** toda consulta filtra `InstitucionId == inst` **además** de RLS. Toda
  tabla nueva: RLS + policy `aislamiento_institucion` + GRANT a `gente360_app`; AK compuesta
  `AK_<tabla>_id_institucion_id (id, institucion_id)`; FKs compuestas (`principalColumns: ["id","institucion_id"]`,
  `onDelete: Restrict`; FK a `institucion` = Cascade). GRANT exacto por tabla: `notificacion` y
  `entrega_notificacion` = SELECT, INSERT, UPDATE; `suscripcion_push` = SELECT, INSERT, UPDATE, DELETE;
  `cursor_notificacion` = SELECT, INSERT, UPDATE.
- **NO modificar el núcleo transaccional** de vacaciones/permisos/acciones de personal/atestados/
  nombramientos/incapacidades. El generador de eventos solo **LEE** `bitacora` + las entidades referidas.
  Si una tarea cree que necesita tocar un repo existente para emitir eventos, está mal: usar la bitácora.
- **Idempotencia:** toda notificación lleva `clave_dedup` única por institución; el alta es *insert-if-absent*.
  El generador de eventos avanza un **cursor** por institución (`ultima_bitacora_id`). El worker corre
  repetidamente: NO debe duplicar ni re-avisar.
- **Worker:** sin scope HTTP; por tick crear `IServiceScope` y fijar `IContextoInstitucion.InstitucionId`
  por institución (implementación NO-HTTP), y hacer **todo el DML de notificaciones por el rol app** con el
  tenant fijado. Enumerar instituciones con una lectura mínima de ids. Una institución que falle no detiene
  a las demás.
- **Reloj:** `IReloj.HoyCR()` es solo-fecha; para hora-del-día y "ahora" falseable usar `TimeProvider`
  (singleton ya registrado, ya falseado en pruebas). Nunca `DateTime.Now`.
- **Enums como `varchar(20)`** vía `.HasConversion<string>().HasMaxLength(20)`.
- **Secretos** (SMTP password, VAPID private key) por user-secrets/env (`Correo__Password`,
  `Vapid__ClavePrivada`), nunca al repo. Secciones de Options (`Correo`, `Vapid`, `Notificaciones`) con
  `ValidateOnStart` fuera de Development/Testing (patrón `JwtOpciones`). Canal sin config → entrega `Omitida`.
- **Encoding:** en `.cs`/`.ts` NUNCA acentos/ñ literales — `\u00XX`; verificar sobre el blob commiteado con
  AMBOS greps (no-ASCII y `00(e1|e9|f3|f1|ed|fa|da)` sin `\`). `.html` = entidades HTML; `.md`/`.json`/SQL =
  acentos reales. (La herramienta de edición desescapa `\uXXXX`: re-escapar y verificar el blob.)
- **Angular:** standalone + signals + OnPush + `@if`/`@for`; **nunca `[(ngModel)]`**; rutas eager hijas del
  Shell con guard; CSS por componente ≤ 8 kB (usar clases globales). JWT en `localStorage` `g360_token`;
  sesión en `SesionStore` (`@core/auth/sesion.store`, NO `AuthService`); permisos vía
  `Autorizacion.tienePermiso`. Specs con `ng test` (no `vitest` crudo — no resuelve los alias `@core`...).
- **Build/test con la Api corriendo:** compilar/probar con `--artifacts-path <scratch>`; **no matar** la
  Api. `dotnet ef migrations add` con `--project src/Gente360.Infraestructura --startup-project
  src/Gente360.Api`.

## Review Focus

- **Fuga entre instituciones:** notificaciones, suscripciones y entregas de la institución A nunca visibles
  ni entregables a B; el worker nunca cruza tenants (fija y respeta el tenant por iteración). Cubierto en
  Tareas 3 (prueba RLS/aislamiento) y 7 (prueba del loop con 2 instituciones).
- **Idempotencia del worker:** correr el generador dos veces NO duplica notificaciones (clave_dedup), y un
  vencimiento NO se re-avisa en cada corrida dentro del mismo umbral. Cubierto en Tareas 3 (insert-if-absent)
  , 4 (cursor) y 5 (dedup por umbral).
- **Destinatario correcto:** un evento "solicitud aprobada" notifica al **solicitante**, NO al actor
  (aprobador) que figura en la fila de bitácora; persona→usuario 0..n resuelto (varios → todos; ninguno →
  omite in-app/push). Cubierto en Tarea 4.
- **Canal no configurado o que falla:** sin SMTP/VAPID la entrega queda `Omitida` y NO rompe el worker ni
  bloquea el in-app; una suscripción push que responde 404/410 se desactiva; el tope de reintentos se
  respeta. Cubierto en Tarea 6.
- **Web Push green field:** el Service Worker maneja `push` y `notificationclick`; permiso denegado /
  navegador sin soporte degrada con gracia (no excepción); la suscripción se registra y de-registra
  correctamente. Cubierto en Tarea 10.

---

### Task 1: Dominio — entidades, enums, catálogo de tipos/ruteo (puro) e interfaces

**Files:**
- Create: `backend/src/Gente360.Dominio/Notificaciones/Notificacion.cs`, `EntregaNotificacion.cs`,
  `SuscripcionPush.cs`, `CursorNotificacion.cs`, `Enums.cs` (`SeveridadNotificacion`, `CanalEntrega`,
  `EstadoEntrega`)
- Create: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (tipos → severidad,
  plantilla, `ReglaDestino`, canales; validador puro) + `ReglaDestino.cs`
- Create: `backend/src/Gente360.Dominio/Notificaciones/INotificacionRepositorio.cs`,
  `ISuscripcionPushRepositorio.cs`, `IEntregaRepositorio.cs`, `ICursorNotificacionRepositorio.cs`,
  `IRepositorioInstituciones.cs`, `ICanalEntrega.cs`, `IGeneradorNotificaciones.cs` (interfaces vacías o con
  solo records de entrada/salida; las firmas completas se fijan en sus tareas)
- Test: `backend/tests/Gente360.Pruebas/Unidad/CatalogoTiposNotificacionTests.cs`

**Interfaces (Produces):**
```csharp
public enum SeveridadNotificacion { Info, Aviso, Error }
public enum CanalEntrega { Correo, Push }           // in-app es implicito
public enum EstadoEntrega { Pendiente, Enviada, Fallida, Omitida }
public sealed record EspecTipo(string Tipo, SeveridadNotificacion Severidad, ReglaDestino Destino,
    IReadOnlyList<CanalEntrega> Canales);   // canales EXTRA al in-app
public abstract record ReglaDestino {
    public sealed record Solicitante() : ReglaDestino;
    public sealed record AprobadorActual() : ReglaDestino;
    public sealed record JefaturaUnidad() : ReglaDestino;
    public sealed record RolConPermiso(string Recurso, string Accion) : ReglaDestino;
}
public static class CatalogoTiposNotificacion {
    public static EspecTipo? Para(string tipo);     // null si el tipo no esta en el catalogo
    public static IReadOnlyCollection<EspecTipo> Todos { get; }
}
```
Entidades con propiedades (no campos), enums `varchar(20)` luego en EF. `Notificacion`: Id, InstitucionId,
UsuarioId, Tipo, Severidad, Titulo, Cuerpo, Ruta, EntidadTipo?, EntidadId?, ClaveDedup, Leida,
FechaCreacion, FechaLeida?. `EntregaNotificacion`: Id, InstitucionId, NotificacionId, Canal, Estado,
Intentos, UltimoError?, FechaCreacion, FechaEnvio?. `SuscripcionPush`: Id, InstitucionId, UsuarioId,
Endpoint, ClaveP256dh, ClaveAuth, Agente?, Activa, FechaCreacion. `CursorNotificacion`: InstitucionId,
UltimaBitacoraId, FechaDigest?, FechaActualizacion.

- [ ] **Step 1: Write the failing tests** `CatalogoTiposNotificacionTests`: `Para("venc_nombramiento_plazo_fijo")`
  devuelve una `EspecTipo` con severidad Aviso, destino `JefaturaUnidad`/`RolConPermiso` y canales que
  incluyen Correo y Push; `Para("solicitud_vacaciones_resuelta")` → destino `Solicitante`, canales {Correo};
  `Para("desconocido")` → null; `Todos` no tiene tipos duplicados y toda `EspecTipo.Tipo` ≤ 60 chars; todo
  valor de enum ≤ 20 chars.
- [ ] **Step 2: Run, verify they fail** (tipos inexistentes).
- [ ] **Step 3: Implement** entidades, enums, `ReglaDestino`, el catálogo (tabla §9 del diseño) y las
  interfaces vacías. Sin lógica de BD.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): dominio, catalogo de tipos y ruteo`).

---

### Task 2: Migración, DbContext y esquema RLS

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_Notificaciones.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + `ConfigurarNotificaciones`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/NotificacionEsquemaTests.cs`

**Interfaces:** Consumes Tarea 1. Produces las 4 tablas + índices únicos.

- [ ] **Step 1: Write the failing integration test** `NotificacionEsquemaTests` (Testcontainers, aplica
  migraciones): (a) dos `notificacion` con el mismo `(institucion_id, clave_dedup)` violan
  `ux_notificacion_institucion_clave`; (b) dos `suscripcion_push` con el mismo `(institucion_id, endpoint)`
  violan `ux_suscripcion_endpoint`; (c) las 4 tablas tienen RLS habilitada (consulta `pg_class.relrowsecurity`).
- [ ] **Step 2: Run, verify it fails** (tablas inexistentes).
- [ ] **Step 3: Generar la migración** (`dotnet ef migrations add Notificaciones --project
  src/Gente360.Infraestructura --startup-project src/Gente360.Api`) y completar el `Up` siguiendo
  `20261202173204_Plazas.cs`: 4 tablas con AK compuesta, FKs compuestas (a `institucion` Cascade; a
  `usuario`/`notificacion` Restrict), enums `varchar(20)`, `cuerpo`/`ultimo_error` `text`, timestamps
  `timestamptz`; índices únicos `ux_notificacion_institucion_clave (institucion_id, clave_dedup)` y
  `ux_suscripcion_endpoint (institucion_id, endpoint)`; RLS + policy `aislamiento_institucion` en las 4;
  GRANTs exactos (§Global Constraints). `cursor_notificacion` con PK = `institucion_id` (AK equivalente).
  **Sin permiso nuevo.** `Down` revierte (drops en orden FK→tabla). `ConfigurarNotificaciones` en el
  DbContext (AK, FKs compuestas, enum→string, índices, DbSets).
- [ ] **Step 4: Run the integration test, verify it passes.**
- [ ] **Step 5: Commit** (`feat(notificaciones): migracion, RLS y esquema`).

---

### Task 3: Repositorios + enumeración de instituciones

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Notificaciones/` → `NotificacionRepositorio.cs`,
  `SuscripcionPushRepositorio.cs`, `EntregaRepositorio.cs`, `CursorNotificacionRepositorio.cs`,
  `RepositorioInstituciones.cs`
- Modify: las interfaces de Tarea 1 (fijar firmas); `backend/src/Gente360.Api/Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/NotificacionRepositorioTests.cs`

**Interfaces (Produces — las consumen Tareas 4-8):**
```csharp
// NotificacionRepositorio
Task<bool> CrearSiAusenteAsync(long inst, Notificacion n, CancellationToken ct = default); // true si inserto; dedup por ClaveDedup
Task<(IReadOnlyList<Notificacion> Items, int Total)> MiasAsync(long inst, long usuarioId, bool soloNoLeidas, int pagina, int tamano, CancellationToken ct = default);
Task<int> ConteoNoLeidasAsync(long inst, long usuarioId, CancellationToken ct = default);
Task<bool> MarcarLeidaAsync(long inst, long usuarioId, long id, DateTimeOffset ahora, CancellationToken ct = default);
Task<int> LeerTodasAsync(long inst, long usuarioId, DateTimeOffset ahora, CancellationToken ct = default);
// EntregaRepositorio
Task EncolarAsync(long inst, long notificacionId, IReadOnlyList<CanalEntrega> canales, CancellationToken ct = default);
Task<IReadOnlyList<EntregaNotificacion>> PendientesAsync(long inst, int tope, CancellationToken ct = default);
Task ActualizarEntregaAsync(long inst, EntregaNotificacion e, CancellationToken ct = default);
// SuscripcionPushRepositorio
Task GuardarAsync(long inst, SuscripcionPush s, CancellationToken ct = default); // idempotente por endpoint
Task DesactivarAsync(long inst, long usuarioId, string endpoint, CancellationToken ct = default);
Task<IReadOnlyList<SuscripcionPush>> ActivasDeUsuarioAsync(long inst, long usuarioId, CancellationToken ct = default);
// CursorNotificacionRepositorio
Task<CursorNotificacion> ObtenerOCrearAsync(long inst, CancellationToken ct = default);
Task GuardarCursorAsync(long inst, CursorNotificacion c, CancellationToken ct = default);
// RepositorioInstituciones (lectura minima de ids; ver Tarea 7 para como se enumera bajo RLS)
Task<IReadOnlyList<long>> IdsActivasAsync(CancellationToken ct = default);
```

- [ ] **Step 1: Write failing integration tests** `NotificacionRepositorioTests`:
  `CrearSiAusenteAsync` inserta la primera vez (→true) y la segunda con misma `clave_dedup` NO duplica
  (→false, total sigue 1); `MiasAsync`/`ConteoNoLeidasAsync` solo ven las del usuario; `MarcarLeidaAsync`
  fija `leida` + `fecha_leida` y es 404-equivalente (false) para otra persona o de otra institución;
  `LeerTodasAsync` marca el resto; `EncolarAsync` crea una `entrega` por canal; `GuardarAsync` de push es
  idempotente por endpoint; **aislamiento:** repos de la institución A no ven filas de B.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** los repositorios (doble barrera `InstitucionId==inst`; `CrearSiAusenteAsync`
  pre-check + catch 23505 de `ux_notificacion_institucion_clave`). Registrar en `Program.cs`. `IdsActivasAsync`:
  lee solo ids de `institucion` (sin datos sensibles).
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): repositorios e idempotencia`).

---

### Task 4: Generador de eventos desde la bitácora + resolución de destinatarios

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs`,
  `ResolutorDestinatarios.cs`
- Modify: la interface `IGeneradorNotificaciones` (fijar `GenerarEventosAsync`); `Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/GeneradorEventosTests.cs`

**Interfaces:** Consumes Tareas 1-3. Produces:
```csharp
Task<int> GenerarEventosAsync(long inst, DateTimeOffset ahora, CancellationToken ct = default); // devuelve # creadas
// ResolutorDestinatarios: dado un tipo + entidad, resuelve los usuario_id destino
Task<IReadOnlyList<long>> ResolverAsync(long inst, ReglaDestino regla, string entidadTipo, string entidadId, CancellationToken ct = default);
```

- [ ] **Step 1: Write failing integration tests** `GeneradorEventosTests`:
  sembrar una solicitud de vacaciones + su fila de bitácora `solicitud_vacaciones_*` (resuelta) con
  `usuario_id` = el **aprobador**; correr `GenerarEventosAsync` → crea UNA notificación `tipo=
  solicitud_vacaciones_resuelta` dirigida al **solicitante** (no al aprobador); correr otra vez NO duplica
  (cursor + clave_dedup); una `accion` fuera del catálogo NO genera nada; `accion_personal_aplicada`
  genera para el solicitante + persona afectada; persona sin usuario ligado → in-app omitida (no excepción);
  persona con 2 usuarios → 2 notificaciones. **Aislamiento:** no cruza instituciones.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `GenerarEventosAsync`: carga el cursor; lee `bitacora` de la institución con
  `id > ultima_bitacora_id` ordenado por id; por cada fila cuyo `accion` mapea a un tipo del catálogo,
  carga la entidad (`entidad`+`entidad_id`), resuelve destinatarios (`ResolutorDestinatarios`), arma título/
  cuerpo/ruta y hace `CrearSiAusenteAsync` (clave `evt:<bitacoraId>:<usuario>`) + `EncolarAsync` de los
  canales del tipo; avanza el cursor al mayor id visto. `ResolutorDestinatarios`: `Solicitante`→persona de
  la entidad→usuarios; `AprobadorActual`→(según módulo); `JefaturaUnidad`→`Unidad.JefaturaPersonaId`→usuarios;
  `RolConPermiso`→usuarios con rol activo que tiene el permiso. persona→usuario: `db.Usuarios.Where(u=>
  u.PersonaId==p && u.InstitucionId==inst)`.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): generador de eventos desde bitacora`).

---

### Task 5: Generadores de vencimientos y digest

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorVencimientos.cs`,
  `GeneradorDigest.cs`
- Modify: `Program.cs` (DI); si hace falta, una consulta nueva de certificaciones por vencer (en el mismo
  archivo o un helper — NO tocar repos transaccionales)
- Test: `backend/tests/Gente360.Pruebas/Integracion/GeneradorVencimientosTests.cs`,
  `GeneradorDigestTests.cs`

**Interfaces:** Consumes Tareas 1-4 y el patrón de `EquipoConsulta.VencimientosAsync` + las 3 `BandejaAsync`.
```csharp
Task<int> GenerarVencimientosAsync(long inst, DateOnly hoy, CancellationToken ct = default);
Task<int> GenerarDigestAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct = default);
```

- [ ] **Step 1: Write failing integration tests:**
  `GeneradorVencimientosTests`: un nombramiento PlazoFijo que vence en 15 días → notificación
  `venc_nombramiento_plazo_fijo` (umbral 15) a la jefatura + RH; correr de nuevo el mismo día NO re-avisa
  (dedup `venc:...:15`); una incapacidad que termina en 7 días → `venc_incapacidad`; una certificación con
  `FechaVencimiento` próxima → `venc_certificacion`. `GeneradorDigestTests`: un aprobador con 3 pendientes
  (vac/permiso/acción) recibe UNA notificación/correo `pendiente_digest` con el conteo; sin pendientes NO
  recibe digest; `fecha_digest` del cursor evita repetir el mismo día.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `GenerarVencimientosAsync`: reusa la lógica de `VencimientosAsync` (plazo fijo
  + incapacidades) y agrega certificaciones (`Certificacion.FechaVencimiento` en [hoy, hoy+umbral]); por
  cada ítem dentro de un umbral (30/15/7) crea la notificación idempotente (clave con el umbral) + encola
  canales. `GenerarDigestAsync`: por cada usuario con pendientes (de las 3 bandejas, resolviendo
  aprobadores/jefaturas) o vencimientos del día en su alcance, crea una notificación `pendiente_digest`
  (clave `digest:<usuario>:<fecha>`) con resumen + encola Correo; actualiza `fecha_digest` del cursor.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): generadores de vencimientos y digest`).

---

### Task 6: Canales (correo/push), Options y procesador de la cola de entrega

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Notificaciones/Canales/CanalCorreo.cs`, `CanalPush.cs`,
  `ProcesadorEntregas.cs`; `backend/src/Gente360.Infraestructura/Notificaciones/CorreoOpciones.cs`,
  `VapidOpciones.cs`, `NotificacionesOpciones.cs`
- Modify: `Program.cs` (bind de Options + DI de canales/procesador); `Gente360.Infraestructura.csproj`
  (paquetes MailKit, WebPush)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ProcesadorEntregasTests.cs`

**Interfaces:** Consumes Tareas 1-3.
```csharp
public interface ICanalEntrega { CanalEntrega Canal { get; }
    Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct); }
public enum ResultadoEnvio { Enviada, Omitida, Fallida, SuscripcionExpirada }
Task<int> ProcesarEntregasAsync(long inst, int tope, CancellationToken ct = default); // ProcesadorEntregas
```

- [ ] **Step 1: Write failing integration tests** `ProcesadorEntregasTests` (con canales FAKE inyectados):
  una entrega `Pendiente` de correo con el canal OK → `Enviada` (+ `fecha_envio`); un canal que devuelve
  `Omitida` (sin config) → entrega `Omitida`, NO cuenta como fallo y NO bloquea otras; un canal que lanza/
  `Fallida` → `intentos++` y queda `Fallida`, reintentable hasta el tope; `SuscripcionExpirada` del push →
  la `suscripcion_push` queda `activa=false`. (Los canales reales MailKit/WebPush se prueban por su lógica
  de armado/mapeo, no contra servidores reales.)
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `CorreoOpciones` (`Seccion="Correo"`: Host/Puerto/Usuario/Password/Remitente/
  UsarTls), `VapidOpciones` (`Seccion="Vapid"`: ClavePublica/ClavePrivada/Sujeto), `NotificacionesOpciones`
  (`Seccion="Notificaciones"`: MinutosEventos, HoraDigest, TopeReintentos). `CanalCorreo` (MailKit; si no hay
  Host → `Omitida`), `CanalPush` (WebPush a cada suscripción activa; 404/410 → `SuscripcionExpirada`; sin
  VAPID → `Omitida`). `ProcesadorEntregas`: lee `PendientesAsync`, despacha al canal por `Canal`, actualiza
  estado/intentos/error, desactiva suscripciones expiradas. Bind de Options con `ValidateOnStart` fuera de
  Dev/Testing; DI de los canales (`IEnumerable<ICanalEntrega>`). Encoding de plantillas: `\u00XX` en `.cs`.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): canales correo/push y cola de entrega`).

---

### Task 7: Worker en segundo plano (BackgroundService) por institución

**Files:**
- Create: `backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs`,
  `backend/src/Gente360.Infraestructura/Notificaciones/ContextoInstitucionWorker.cs` (impl NO-HTTP de
  `IContextoInstitucion` fijable)
- Modify: `Program.cs` (`AddHostedService<NotificacionesWorker>()` + registro del contexto worker)
- Test: `backend/tests/Gente360.Pruebas/Integracion/NotificacionesWorkerTests.cs`

**Interfaces:** Consumes Tareas 3-6. (El worker es un loop delgado; la lógica probada vive en los generadores
y el procesador.)

- [ ] **Step 1: Write failing integration tests** `NotificacionesWorkerTests`: con DOS instituciones
  sembradas (cada una con un evento de bitácora notificable), ejecutar el **paso de eventos** del worker
  (un método `EjecutarEventosAsync(ct)` que itera instituciones) → cada institución recibe SOLO su
  notificación (no cruza tenants); ejecutar el **paso diario** (`EjecutarDiarioAsync(hoy, ahora, ct)`) con
  reloj falso → genera vencimientos + digest por institución y procesa entregas; una institución cuyo
  generador lanza NO impide que la otra se procese (aislamiento de fallos).
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `NotificacionesWorker : BackgroundService`: `ExecuteAsync` con un
  `PeriodicTimer` para eventos (cada `MinutosEventos`) y una verificación de hora para el paso diario
  (`HoraDigest`, vía `TimeProvider`), llamando a `EjecutarEventosAsync`/`EjecutarDiarioAsync`. Cada uno:
  `IdsActivasAsync` → por id: crear `IServiceScope`, fijar `ContextoInstitucionWorker.InstitucionId`,
  resolver los generadores/procesador del scope, try/catch por institución (log y continuar). Registrar en
  `Program.cs`. (El worker NO corre en entorno Testing salvo que el test lo invoque directamente — exponer
  los métodos `Ejecutar...Async` internamente para test.)
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): worker por institucion`).

---

### Task 8: API de autoservicio (`/me/notificaciones`, `/me/push`)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/NotificacionesEndpoints.cs` (`MapNotificaciones`)
- Modify: `Program.cs` (`app.MapNotificaciones();`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/NotificacionesEndpointsTests.cs`

**Interfaces:** Consumes Tareas 3 y 6 (clave pública VAPID desde `VapidOpciones`). Patrón `Propia`
(`RequireAuthorization()`, resuelve `actor.UsuarioId`/`PersonaId`; 409 si falta).

- [ ] **Step 1: Write failing integration tests** `NotificacionesEndpointsTests`:
  `GET /me/notificaciones` devuelve solo las mías paginadas; `GET /me/notificaciones/conteo` → `{noLeidas}`;
  `POST /me/notificaciones/{id}/leida` marca la mía (y da 404 para una ajena / de otra institución);
  `POST /me/notificaciones/leer-todas` marca el resto; `GET /me/push/clave-publica` devuelve la pública VAPID
  (o 404/204 si no hay VAPID configurado); `POST /me/push/suscripcion` da de alta idempotente; `DELETE
  /me/push/suscripcion` la desactiva. Sin sesión → 401.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `MapNotificaciones` (grupo `.RequireAuthorization()`), resolviendo el usuario del
  contexto; mapear no-encontrada→404. Registrar en `Program.cs`.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(notificaciones): endpoints de autoservicio y push`).

---

### Task 9: Frontend — campana, store con poll y "Mis notificaciones"

**Files:**
- Create: `frontend/src/app/core/api/notificaciones.api.ts`,
  `frontend/src/app/core/notificaciones/notificaciones.store.ts`,
  `frontend/src/app/features/notificaciones/mis-notificaciones.{ts,html,spec.ts}`
- Modify: `frontend/src/app/shared/layout/shell.{ts,html}` (cablear la campana `shell.html:49` + dropdown),
  `frontend/src/app/app.routes.ts` (ruta `mis-notificaciones`), `frontend/src/app/features/portal/portal.html`
  (tarjeta), `frontend/src/app/app.config.ts` (arranque del poll si aplica)

**Interfaces:** Consumes Tarea 8. Patrón `ApiService`, signals, OnPush, `SesionStore`.

- [ ] **Step 1: Write failing Vitest specs** (`ng test`): el store, con un `NotificacionesApi` simulado,
  expone `noLeidas()` y lo refresca (prueba el refetch manual, no el timer); la campana pinta el badge con
  `noLeidas()` y la lista de `recientes()`, y al hacer click en una marca leída y navega a su `ruta`;
  `mis-notificaciones` pinta filas con severidad (`.b-ok/.b-av/.b-er`) y pagina.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `notificaciones.api.ts` (métodos §10 del diseño) y `NotificacionesStore` (señal
  `noLeidas`, lista `recientes`; `interval(60s)` que llama `conteo()` + refetch al navegar; pausa sin
  sesión); cablear la campana (badge + dropdown + marcar-leída + "Ver todas"); `MisNotificacionesComponent`
  + ruta eager hija del Shell (solo auth) + ítem "Mis notificaciones" en el grupo **Autoservicio** + tarjeta
  en `portal.html`. Encoding `.ts` `\u00XX`, `.html` entidades.
- [ ] **Step 4: Run los specs (verde) y `ng build` de producción** (sin error de presupuesto CSS).
- [ ] **Step 5: Commit** (`feat(notificaciones): campana, store con poll y mis notificaciones`).

---

### Task 10: Frontend — Web Push (Service Worker propio + suscripción)

**Files:**
- Create: `frontend/public/sw-push.js` (Service Worker: handlers `push`, `notificationclick`),
  `frontend/src/app/core/notificaciones/push.service.ts`,
  `frontend/src/app/features/notificaciones/activar-push.{ts,html,spec.ts}` (toggle)
- Modify: `frontend/src/app/app.config.ts` o `main.ts` (registrar el SW si hay soporte),
  `frontend/src/app/features/portal/portal.html` o `mis-notificaciones.html` (ubicar el toggle)

**Interfaces:** Consumes Tareas 8 y 9. El SW no es ngsw (no se instala `@angular/service-worker`); es un
archivo estático en `public/` servido en la raíz.

- [ ] **Step 1: Write failing Vitest specs** (`ng test`) para `PushService`/`activar-push`: con
  `Notification`/`navigator.serviceWorker`/`PushManager` **simulados**: pedir permiso concedido →
  `subscribe` con la clave pública (fetch de `clave-publica`) → POST de la suscripción; permiso **denegado**
  → el servicio NO lanza y expone estado "denegado"; navegador **sin soporte** (`'PushManager' in window`
  falso) → estado "no soportado", el toggle se muestra deshabilitado. (No se prueba el SW real; se prueba la
  lógica del servicio con dobles.)
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `sw-push.js` (en `push`: `event.waitUntil(self.registration.showNotification(...))`
  con título/cuerpo/`data.ruta`; en `notificationclick`: enfocar o abrir la `ruta`); `PushService` (registra
  el SW desde `public/sw-push.js`, `Notification.requestPermission()`, `PushManager.subscribe({
  userVisibleOnly:true, applicationServerKey })` con la pública VAPID convertida a `Uint8Array`, POST a
  `/me/push/suscripcion`; `desuscribir()` → `DELETE`; degrada con gracia si no hay soporte/permiso); el
  toggle "Activar notificaciones" en Mi portal / Mis notificaciones. Encoding `.ts` `\u00XX`.
- [ ] **Step 4: Run los specs (verde) y `ng build` de producción.**
- [ ] **Step 5: Commit** (`feat(notificaciones): web push con service worker propio`).

---

## Despliegue
`docs/despliegue-inc12.md`: aplicar la migración `Notificaciones` (4 tablas; sin permiso nuevo); configurar
por ambiente las secciones `Correo` (SMTP), `Vapid` (generar el par de llaves una vez) y `Notificaciones`
(cadencias/hora/reintentos) por user-secrets/env — sin ellas, correo/push quedan `Omitida` y el in-app
funciona; nuevos paquetes MailKit + WebPush; servir `sw-push.js` desde la raíz del front. Rollback: `Down`
de la migración + retirar el `AddHostedService` + rutas/campana/SW. Follow-ups: preferencias por usuario,
reglas por institución, escalamiento, FCM/móvil, vista admin `notificaciones.ver`.
