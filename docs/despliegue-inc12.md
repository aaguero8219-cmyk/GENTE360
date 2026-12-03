# Despliegue — Incremento 12: Alertas y notificaciones

Runbook para aplicar el Inc 12 (notificaciones in-app + correo + Web Push) en dev/QA/prod.
El módulo degrada con gracia: **sin la configuración de correo/push, el in-app funciona igual** y
los canales externos quedan en estado `Omitida`.

## 1. Migración de base de datos

Una sola migración: **`20261203010309_Notificaciones`** — crea 4 tablas (`notificacion`,
`entrega_notificacion`, `suscripcion_push`, `cursor_notificacion`) con RLS + política
`aislamiento_institucion`, claves alternas e índices únicos, y los GRANT al rol `gente360_app`.
**No agrega ningún permiso nuevo.**

Aplicar con el patrón del repo (desde `backend/`):

```
dotnet ef database update --project src/Gente360.Infraestructura --startup-project src/Gente360.Api --connection "<cadena-admin>"
```

- Usar la cadena del superusuario/owner (no la del rol de app) para que los `GRANT`/`ALTER` corran.
- Precondición heredada: el rol `gente360_app` existe y **no** tiene `BYPASSRLS`.
- Rollback: `dotnet ef database update <migración-anterior> ...` (el `Down` elimina las 4 tablas en
  orden de FK) y retirar el `AddHostedService`/rutas del despliegue.

## 2. Paquetes nuevos

En `Gente360.Infraestructura`: **MailKit 5.0.0** (correo SMTP) y **WebPush 1.0.13** (Web Push/VAPID).
Se restauran con `dotnet restore`; no requieren configuración adicional de build.

## 3. Configuración por ambiente (user-secrets / variables de entorno — NUNCA al repo)

Sin estas secciones el arranque **no falla**: el canal sin configurar entrega `Omitida`.
La validación `ValidateOnStart` solo corre fuera de Development/Testing y valida *consistencia*
(todo-o-nada en VAPID; remitente presente si hay host de correo), nunca exige que existan.

### Sección `Correo` (SMTP)
```
Correo__Host=smtp.institucion.go.cr
Correo__Puerto=587
Correo__Usuario=notificaciones@institucion.go.cr
Correo__Password=<secreto>          # user-secrets / env, jamás en el repo
Correo__Remitente=notificaciones@institucion.go.cr
Correo__UsarTls=true
Correo__UrlBase=https://gente360.institucion.go.cr   # para los enlaces absolutos del correo
```

### Sección `Vapid` (Web Push)
Generar el par de llaves **una sola vez por despliegue** (p. ej. con la utilidad de la librería
WebPush o `web-push generate-vapid-keys`). La **pública** la sirve el backend al navegador; la
**privada** es secreta.
```
Vapid__ClavePublica=<base64url pública>
Vapid__ClavePrivada=<base64url privada>   # user-secrets / env, jamás en el repo
Vapid__Sujeto=mailto:soporte@institucion.go.cr
```

### Sección `Notificaciones` (cadencias)
```
Notificaciones__MinutosEventos=5     # cada cuánto corre el barrido de eventos (default 5)
Notificaciones__HoraDigest=6         # hora CR del pase diario vencimientos+digest (default 6 = 06:00)
Notificaciones__TopeReintentos=5     # reintentos de entrega antes de marcar Fallida en firme
```

## 4. Frontend (Web Push)

- El Service Worker **`sw-push.js`** debe servirse desde la **raíz** del sitio (`/sw-push.js`). El
  build de Angular lo copia a la raíz del `dist` automáticamente (está en `frontend/public/`).
  Verificar que el servidor web lo expone sin reescrituras de ruta.
- No usa `@angular/service-worker` (ngsw): es un SW estático propio. No requiere manifest ni PWA.
- La suscripción Web Push solo ocurre cuando el usuario activa el toggle "Activar notificaciones"
  en *Mis notificaciones*; nunca de forma automática.

## 5. Verificación post-despliegue

1. Login: la campana aparece en la barra superior; el badge refleja no-leídas (poll cada 60 s).
2. Un evento transaccional (p. ej. aprobar una solicitud de vacaciones) genera, en ≤ `MinutosEventos`,
   una notificación in-app para el **solicitante** (no para el aprobador).
3. Con `Correo` configurado: la entrega de correo pasa de `Pendiente` a `Enviada` en
   `entrega_notificacion`.
4. Con `Vapid` configurado: activar el toggle suscribe el navegador; `GET /me/push/clave-publica`
   devuelve la pública (204 si no hay VAPID).
5. El worker corre por institución bajo RLS: cada institución solo ve lo suyo.

## 6. Notas

- **At-least-once** con deduplicación por `clave_dedup`: el worker puede reintentar sin duplicar.
- El digest diario agrupa pendientes de aprobación por persona; se envía una vez al día (controlado
  por `cursor_notificacion.fecha_digest`).
- Follow-ups fuera de v1: preferencias por usuario (opt-in/out por tipo/canal), reglas por
  institución, escalamiento, canal FCM/móvil, vista administrativa `notificaciones.ver`, y el correo
  a `Persona.Correo` para funcionarios sin cuenta de usuario.
