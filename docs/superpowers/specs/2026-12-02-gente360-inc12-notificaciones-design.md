# Gente 360 — Incremento 12: Alertas y notificaciones — diseño

**Fecha:** 2026-12-02
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan (`docs/superpowers/plans/2026-12-02-gente360-inc12-notificaciones.md`)

## 1. Intención y por qué

Un motor **transversal** de alertas y notificaciones para Gente 360: que el sistema avise —sin que
nadie tenga que entrar a revisar bandejas— de (a) **vencimientos** que se acercan, (b) **pendientes de
aprobación** y (c) **eventos del ciclo de vida** (tu solicitud fue aprobada/rechazada, se te creó un
nombramiento, etc.). Los avisos llegan por **tres canales** (campana in-app, correo y push del
navegador), los produce un **worker en segundo plano** que los materializa y persiste (idempotente),
y el **destinatario de cada tipo es fijo** (por rol/población), sin preferencias por usuario en v1.

Es el primer módulo verdaderamente de plataforma: toca a todos los módulos anteriores como *fuente* de
eventos, pero —decisión de diseño clave, §5.1— **sin modificar el núcleo transaccional de ninguno**.

## 2. Decisiones del usuario (ritual del incremento)

1. **Disparadores:** vencimientos + pendientes + **eventos transaccionales** (el catálogo completo).
2. **Canales:** **in-app + correo + push** (suma a Gente 360 una integración de correo y una de push).
3. **Generación:** **worker programado + persistido** (BackgroundService, idempotente; + digest).
4. **Ruteo:** **fijo por tipo** → rol/población (sin pantalla de preferencias por usuario).

## 3. Objetivos

- **Campana in-app** con contador de no leídas, lista desplegable de recientes, marcar leída / todas, y
  enlace profundo (deep link) al recurso. (El hueco de UI ya existe: `shell.html:49` + el punto rojo
  `.top-ico .pt` en `styles.scss:140`.)
- **Vista "Mis notificaciones"** (autoservicio) con historial paginado.
- **Correo**: envío por un canal SMTP nuevo (digest diario + avisos inmediatos de alto valor).
- **Push del navegador** (Web Push / VAPID): suscripción por dispositivo + Service Worker propio
  (hoy **no existe** ninguno — es green field completo).
- **Worker** que, periódicamente y **por institución**, materializa notificaciones idempotentes a partir
  de: la **bitácora** (eventos), consultas de **vencimientos** (reusa el patrón de Inc 10), y las **3
  bandejas** de aprobación (pendientes → digest); luego **procesa la cola de entrega** (correo/push) con
  reintentos.
- **Ruteo por tipo**: un catálogo en código que mapea cada tipo de notificación a su(s) destinatario(s)
  (solicitante, aprobador actual, jefatura de la unidad, rol de RH) y a sus canales.
- **Aislamiento multiinstitución** intacto (RLS + doble barrera) en todas las tablas y consultas nuevas.

## 4. No-objetivos (explícitos)

- **Sin preferencias por usuario** (opt-in/opt-out por tipo/canal) — ruteo fijo (decisión 4). Follow-up.
- **Sin reglas parametrizables por institución** (qué/a quién/antelación/canal desde una pantalla de RH)
  — fijo en código v1. Follow-up.
- **Sin escalamiento por plazos ni delegación** (si un pendiente no se atiende, no sube de nivel
  automáticamente más allá del recordatorio del digest). Follow-up.
- **Sin modificar el núcleo transaccional** de vacaciones/permisos/acciones/atestados/nombramientos/
  incapacidades (ver §5.1). Las notificaciones se **derivan**, no se acoplan al commit de cada módulo.
- **Sin app móvil / FCM**: "push" = **Web Push del navegador** (hay cliente web Angular; no hay app
  móvil de Gente 360). FCM/móvil queda como follow-up; el canal push se diseña **enchufable** para que
  sumar FCM después sea otro `ICanalEntrega`.
- **Sin tiempo real** (SignalR/SSE/websocket): la campana **sondea** (poll) un endpoint de conteo (hoy
  no hay infraestructura de tiempo real; el poll sería el primer loop de este tipo en el front).

## 5. Enfoques y rulings

### 5.1 Fuente de los eventos transaccionales: la BITÁCORA (elegido), no hooks por repositorio

**Problema:** no existe event bus / mediator / outbox en el backend; cada transición de estado se
confirma con `BeginTransaction → SaveChanges → db.Bitacora.Add(...) → Commit` dentro de cada repositorio
(6 módulos, ~15 métodos). Hay dos caminos para capturar "la solicitud fue aprobada":

- **(A) Outbox por repositorio:** insertar una fila de evento dentro de cada `tx` existente, junto al
  `Bitacora.Add`. Transaccional y exacto, pero **toca el núcleo transaccional de los 6 módulos
  anteriores** (alto riesgo de regresión en código ya probado y estable) y multiplica las pruebas.
- **(B) La bitácora ES el log de eventos (elegido):** la tabla `bitacora` ya es un registro **append-only,
  transaccional**, escrito por cada módulo en cada transición, con `institucion_id`, `usuario_id` (actor),
  `entidad`, `entidad_id`, `accion` (vocabulario estable: `"solicitud_vacaciones_alta"`,
  `"accion_personal_aplicada"`, `"incapacidad_anulacion"`, `"persona_cese"`, …) y `fecha`, con un `id`
  identidad monotónico. El **generador de eventos** del worker escanea, por institución, las filas de
  bitácora nuevas desde un **cursor** y mapea un conjunto **curado** de `accion`s → notificaciones,
  resolviendo el destinatario (cargando la entidad referida por `entidad`+`entidad_id`).

**Ruling (elegido B).** Rationale: cero cambios al núcleo transaccional de los módulos existentes (el
mayor riesgo del incremento se elimina), reusa un log que ya es confiable y transaccional, y encaja con
"worker programado + persistido" (las notificaciones son asíncronas por naturaleza). *Costo si erra:* las
notificaciones de evento aparecen en el siguiente tick del worker (segundos–minutos), no en el mismo
request; y si el vocabulario de `accion` cambia, el mapeo debe seguirlo (mitigado con una prueba que fija
el vocabulario). La exactitud transaccional la da el cursor + la clave de deduplicación (§6).

### 5.2 Worker por institución bajo RLS (elegido)

El `BackgroundService` no tiene scope HTTP ni tenant. Por tick: **enumera las instituciones**, y para cada
una crea un `IServiceScope`, fija el tenant (`IContextoInstitucion.InstitucionId`, vía una implementación
NO-HTTP tipo `ContextoPrueba`) y ejecuta el generador + la entrega **bajo el rol `gente360_app`** (RLS
activa). *Ruling:* la **enumeración de instituciones** se hace con una lectura mínima de ids (la app ya
resuelve `institucion` por código en login; se expondrá un `IRepositorioInstituciones.IdsActivasAsync`
que lee solo ids); **todo el DML de notificaciones corre por el rol app con el tenant fijado**, nunca con
el rol admin. *Costo si erra:* si la enumeración viera una institución de más/menos, el peor caso es
notificar de más/menos a esa institución; sin fuga de datos (cada operación sigue filtrada por tenant+RLS).

### 5.3 Idempotencia: clave de deduplicación + cursor (elegido)

Toda notificación lleva una **`clave_dedup`** única por institución; el generador hace *insert-if-absent*:

- Eventos: `clave_dedup = "evt:" + bitacora_id + ":" + tipo + ":" + usuario_destino` (una por
  evento×tipo×destinatario; el `tipo` distingue cuando una misma fila de bitácora genera dos tipos, p. ej.
  `accion_personal_aplicada`). El cursor por institución (`ultima_bitacora_id`) evita re-escanear.
- Vencimientos: `clave_dedup = "venc:" + tipo + ":" + entidad_id + ":" + umbral + ":" + usuario_destino`
  (umbral = p.ej. 30/15/7 días), para avisar una vez por umbral y no en cada corrida. El sufijo
  `usuario_destino` es necesario porque el índice único es `(institucion_id, clave_dedup)` y un mismo
  vencimiento se notifica a varios destinatarios (jefatura + RH).
- Digest: `clave_dedup = "digest:" + usuario + ":" + fecha`.

*Ruling:* at-least-once con deduplicación por `clave_dedup` (índice único). Nunca exactly-once; aceptable
para notificaciones.

### 5.4 Canales desacoplados por una cola de entrega (elegido)

`in_app` **no** tiene envío: la fila `notificacion` *es* la entrega in-app. `correo` y `push` se encolan en
`entrega_notificacion` (una fila por (notificación, canal)), que el worker procesa con reintentos
(estado `pendiente→enviada|fallida`, `intentos`, `ultimo_error`). Cada canal implementa
`ICanalEntrega { Canal; EnviarAsync(...) }`: `CanalCorreo` (SMTP, paquete MailKit; sección de config
`Correo`), `CanalPush` (Web Push/VAPID, paquete `WebPush`; sección `Vapid`). Sumar FCM luego = otro
`ICanalEntrega`. *Ruling:* los secretos (SMTP password, VAPID private key) van por user-secrets/env
(`Correo__Password`, `Vapid__ClavePrivada`), nunca al repo; las secciones se validan `ValidateOnStart`
fuera de Development/Testing (patrón `JwtOpciones`). Si un canal no está configurado, su entrega queda
`omitida` (no bloquea las demás).

### 5.5 Ruteo fijo por tipo (elegido)

Un **catálogo en código** (`CatalogoTiposNotificacion`): por cada `tipo` define severidad, plantilla de
título/cuerpo, **regla de destino** y **canales**. Reglas de destino (`ReglaDestino`): `Solicitante`
(persona de la entidad → su(s) usuario(s)), `AprobadorActual` (vacaciones/permisos: aprobadores designados
de la unidad + respaldo central; acciones: persona aprobadora del nivel actual), `JefaturaUnidad`
(`Unidad.JefaturaPersonaId`), `RolConPermiso(recurso, accion)` (todos los usuarios cuyo rol activo tiene
ese permiso — p.ej. RH para vencimientos). La resolución **persona→usuario** es 0..n (no hay
`IUsuarioRepositorio`; se consulta `usuario.PersonaId` + el grafo `UsuarioRol/Rol/RolPermiso/Permiso`).
*Ruling:* si una persona mapea a **varios** usuarios activos, se notifica a **todos**; si mapea a
**ninguno** (funcionario sin cuenta), la notificación in-app/push se **omite** (no hay destinatario) pero
el correo puede ir al `Persona.Correo` si el tipo lo permite; una regla sin ningún destinatario resuelto
**no produce notificación** (no falla el worker). *Costo si erra:* un aviso de más a un co-titular o uno
de menos a un funcionario sin cuenta; sin impacto de datos.

### 5.6 Web Push es green field total (constraint, no ruling)

No hay Service Worker, manifest, ni paquetes PWA en el front. El canal push obliga a: un **Service Worker
propio** (`public/sw-push.js`, con handlers `push` y `notificationclick`), registro en el arranque,
`Notification.requestPermission()` + `PushManager.subscribe(applicationServerKey)`, y el envío server-side
con las llaves VAPID. Es la superficie **nueva más grande** del incremento y **no tiene receptor móvil**
(solo el navegador). Se aísla en su propia tarea para poder diferirse si se quiere un primer merge más
delgado (ver la nota de luz verde). No se usa `@angular/service-worker`/ngsw (no maneja Push API); SW
mínimo solo-push, no PWA completa.

### 5.7 Reloj

`IReloj.HoyCR()` es **solo fecha**. El worker necesita hora-del-día (para el digest diario a una hora
configurable) y un "ahora" falseable: inyecta `TimeProvider` (ya registrado singleton, ya falseado en
pruebas). *Ruling:* no se extiende `IReloj`; el worker usa `TimeProvider`.

## 6. Modelo de datos (tablas nuevas, por-institución, RLS + AK + FK compuestas)

Recipe estándar (igual que `20261202173204_Plazas`): `institucion_id bigint NOT NULL`, AK compuesta
`AK_<tabla>_id_institucion_id`, FK a `institucion` (Cascade) + FKs compuestas (`principalColumns
["id","institucion_id"]`, Restrict), RLS + policy `aislamiento_institucion`, GRANT a `gente360_app`,
enums `varchar(20)` vía `.HasConversion<string>().HasMaxLength(20)`.

1. **`notificacion`** (la notificación in-app, destinada a UN usuario):
   `id, institucion_id, usuario_id` (FK compuesta a `usuario`), `tipo varchar(60)`, `severidad varchar(20)`
   (`Info|Aviso|Error`), `titulo varchar(200)`, `cuerpo text`, `ruta varchar(300)` (deep link),
   `entidad_tipo varchar(60)?`, `entidad_id varchar(60)?`, `clave_dedup varchar(160)`, `leida bool`,
   `fecha_creacion timestamptz`, `fecha_leida timestamptz?`. **GRANT SELECT, INSERT, UPDATE** (marcar
   leída). Índice único `ux_notificacion_institucion_clave (institucion_id, clave_dedup)`.
2. **`entrega_notificacion`** (cola de entrega para correo/push; in-app no se encola):
   `id, institucion_id, notificacion_id` (FK compuesta a `notificacion`), `canal varchar(20)`
   (`Correo|Push`), `estado varchar(20)` (`Pendiente|Enviada|Fallida|Omitida`), `intentos int`,
   `ultimo_error text?`, `fecha_creacion timestamptz`, `fecha_envio timestamptz?`. **GRANT SELECT, INSERT,
   UPDATE**.
3. **`suscripcion_push`** (suscripciones Web Push por usuario/dispositivo):
   `id, institucion_id, usuario_id` (FK compuesta), `endpoint text`, `clave_p256dh text`, `clave_auth
   text`, `agente varchar(200)?`, `activa bool`, `fecha_creacion timestamptz`. **GRANT SELECT, INSERT,
   UPDATE, DELETE**. Índice único `ux_suscripcion_endpoint (institucion_id, endpoint)`.
4. **`cursor_notificacion`** (avance del generador de eventos por institución):
   `institucion_id` (PK = AK; una fila por institución), `ultima_bitacora_id bigint`, `fecha_digest date?`
   (último día en que se generó digest, para no repetir), `fecha_actualizacion timestamptz`. **GRANT
   SELECT, INSERT, UPDATE**.

Enums nuevos en `Gente360.Dominio.Notificaciones`: `SeveridadNotificacion {Info,Aviso,Error}`,
`CanalEntrega {Correo,Push}` (in-app implícito), `EstadoEntrega {Pendiente,Enviada,Fallida,Omitida}`.

**Permisos:** en v1 **ninguno nuevo** — las lecturas son de autoservicio (patrón `/me/*` de Inc 8: "usuario
autenticado", 409 si no aplica), y el ruteo de vencimientos usa permisos/roles **existentes** (RH). (Si se
quisiera una vista "todas las notificaciones de la institución" para soporte, sería `notificaciones.ver`
— **follow-up**, fuera de v1.)

## 7. El worker (`NotificacionesWorker : BackgroundService`)

- Dos cadencias (config `Notificaciones`): **eventos** cada N minutos (default 5) y **vencimientos +
  digest** una vez al día a una **hora** configurable (default 06:00 CR), usando `TimeProvider`.
- Por tick: `IRepositorioInstituciones.IdsActivasAsync()` → por institución: `scope` nuevo + fijar tenant
  → ejecutar los generadores aplicables → `ProcesarEntregasAsync` (envía correo/push pendientes con
  reintentos, tope de intentos configurable).
- La lógica se parte en **servicios de unidad-de-trabajo** sin dependencia del loop
  (`GeneradorEventos`, `GeneradorVencimientos`, `GeneradorDigest`, `ProcesadorEntregas`), para poder
  **probarlos directamente** contra el fixture con reloj falso; el `BackgroundService` es un loop delgado.
- Resiliencia: una institución que falle no detiene a las demás (try/catch por institución, log); los
  errores de canal marcan la `entrega` como `Fallida` con `ultimo_error` y se reintenta hasta el tope.

## 8. Canales

- **in-app:** sin envío; la fila `notificacion` basta. La campana la lee.
- **`CanalCorreo`** (`ICanalEntrega`, `Canal=Correo`): SMTP vía **MailKit** (paquete nuevo); sección
  `Correo` (`Host/Puerto/Usuario/Password/Remitente/UsarTls`). Arma el correo (asunto = título;
  cuerpo HTML simple con el deep link absoluto). Si no hay config → `Omitida`.
- **`CanalPush`** (`Canal=Push`): Web Push/VAPID vía paquete **WebPush**; sección `Vapid`
  (`ClavePublica/ClavePrivada/Sujeto`). Envía a cada `suscripcion_push` activa del usuario; una
  suscripción que responde 404/410 se marca `activa=false` (expiró). Si no hay VAPID config → `Omitida`.

## 9. Ruteo por tipo — catálogo v1 (representativo; ampliable)

| tipo | disparador | destino | canales | severidad |
|---|---|---|---|---|
| `solicitud_vacaciones_resuelta` | bitácora `solicitud_vacaciones_*` (aprobada/rechazada) | Solicitante | in-app, correo | Info/Aviso |
| `solicitud_permiso_resuelta` | bitácora permiso resuelto | Solicitante | in-app, correo | Info/Aviso |
| `accion_personal_resuelta` | bitácora `accion_personal_aplicada`/`_rechazada` | Solicitante + persona afectada | in-app, correo | Info/Aviso |
| `nombramiento_nuevo` | bitácora `nombramiento_alta` / `accion_personal_aplicada` | Persona + jefatura | in-app | Info |
| `atestado_resuelto` | bitácora `atestado_*` verificado/rechazado/subsanación | Solicitante (CreadoPor) | in-app | Info/Aviso |
| `incapacidad_registrada` | bitácora `incapacidad_alta` | Jefatura de la unidad | in-app | Info |
| `venc_nombramiento_plazo_fijo` | consulta (reusa `VencimientosAsync`) | Jefatura + RolConPermiso(personas,ver.todas) | in-app, correo, push | Aviso |
| `venc_incapacidad` | consulta incapacidades que terminan | Jefatura + RH | in-app, correo | Aviso |
| `venc_certificacion` | consulta `Certificacion.FechaVencimiento` (nueva) | Persona + RH | in-app, correo | Aviso |
| `pendiente_digest` | 3 bandejas + vencimientos del día | Cada aprobador/jefe (resumen) | correo (digest), in-app | Info |

(Los `accion` exactos de bitácora y las plantillas se fijan en el plan/tareas; la tabla es el contrato de
ruteo.)

## 10. API (todo autoservicio salvo lo que ya gatea su recurso)

- `GET /me/notificaciones?pagina=&tamano=&soloNoLeidas=` → página de mis notificaciones.
- `GET /me/notificaciones/conteo` → `{ noLeidas: int }` (lo sondea la campana).
- `POST /me/notificaciones/{id}/leida` → marca una leída (404 si no es mía).
- `POST /me/notificaciones/leer-todas` → marca todas mías leídas.
- `GET /me/push/clave-publica` → la clave pública VAPID (para `PushManager.subscribe`).
- `POST /me/push/suscripcion` `{ endpoint, p256dh, auth, agente }` → alta idempotente de suscripción.
- `DELETE /me/push/suscripcion` `{ endpoint }` → baja (o `activa=false`).

Todos `RequireAuthorization()` + patrón `Propia` (resuelve `actor.PersonaId`/`UsuarioId`; 409 si el usuario
no está ligado donde haga falta). Sin permiso nuevo.

## 11. Frontend (Angular 22)

- `core/api/notificaciones.api.ts`: `mias(filtro)`, `conteo()`, `marcarLeida(id)`, `leerTodas()`,
  `clavePublicaPush()`, `suscribirPush(sub)`, `desuscribirPush(endpoint)`.
- **`NotificacionesStore`** (root singleton): señal `noLeidas`, lista `recientes`; **sondea**
  `conteo()` cada ~60s (RxJS `interval`/`setInterval` — **primer loop de poll de la app**, por eso vive en
  un servicio raíz, no por componente) + refetch al navegar. Pausa el poll cuando no hay sesión.
- **Campana**: cablear `shell.html:49` (hoy estático) → badge con `noLeidas()`, dropdown de `recientes()`
  con severidad (`.b-ok/.b-av/.b-er`), click → marcar leída + navegar a `ruta`, pie "Ver todas" →
  `/mis-notificaciones`.
- **`MisNotificacionesComponent`** + ruta `mis-notificaciones` (hija del Shell, solo auth) + ítem de menú
  en el grupo **Autoservicio** + tarjeta en `portal.html`.
- **Web Push**: `public/sw-push.js` (handlers `push`→`showNotification`, `notificationclick`→enfocar/abrir
  `ruta`); `PushService` (registra el SW, `Notification.requestPermission()`, `PushManager.subscribe` con
  la clave pública, POST de la suscripción; manejar denegado/no-soportado); un **toggle "Activar
  notificaciones push"** en Mi portal / Mis notificaciones. Encoding: `.ts`/backticks `\u00XX`; `.html`
  entidades.
- CSS por componente ≤ 8 kB (usar clases globales existentes).

## 12. Rulings a confirmar con IFAM

1. **Eventos desde la bitácora** (no hooks por módulo): notificaciones asíncronas (≤ unos minutos), núcleo
   transaccional intacto.
2. **Ruteo fijo por tipo** (§9), sin preferencias ni parametrización por institución en v1.
3. **persona→usuario:** varios usuarios → a todos; sin usuario → se omite in-app/push (correo al
   `Persona.Correo` si el tipo lo permite).
4. **Vencimientos:** umbrales 30/15/7 días (nombramientos plazo fijo, incapacidades, certificaciones);
   recordatorio de pendientes vía **digest diario**, no una notificación in-app por ítem (evita duplicar
   la bandeja).
5. **Push = Web Push del navegador** (no FCM/móvil); canal enchufable.
6. **Sin permiso nuevo**; lecturas de autoservicio; vencimientos rutean por permisos/roles existentes (RH).
7. **At-least-once** con dedup por `clave_dedup`.
8. **Digest diario** a una hora configurable (default 06:00 CR).

## 13. Despliegue

- **Una migración** (4 tablas + enums; sin permiso nuevo). Aplicar a dev/QA/prod con el patrón
  `--project src/Gente360.Infraestructura --startup-project src/Gente360.Api`.
- **Config nueva** por ambiente (user-secrets/env, nunca al repo): sección `Correo` (SMTP) y `Vapid`
  (par de llaves — generar una vez por despliegue); `Notificaciones` (cadencias, hora del digest, tope de
  reintentos). Sin estas secciones, los canales correo/push quedan `Omitida` y el in-app funciona igual.
- **Paquetes nuevos**: MailKit (correo) y WebPush (push) en `Gente360.Infraestructura`.
- Precondiciones heredadas (rol `gente360_app` sin BYPASSRLS, etc.). Runbook `docs/despliegue-inc12.md`.
