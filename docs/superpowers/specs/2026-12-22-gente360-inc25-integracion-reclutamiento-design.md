# Inc 25 — Integración Reclutamiento y Selección (lado Talento Humano) — Diseño

**Fecha:** 2026-12-22 · **Sistema:** Gente 360 (Talento Humano, TH) · **Contraparte:** Reclutamiento y Selección (RS, InnovaSoft CR)

**Contrato de integración (fuente de verdad del lado RS):** `docs/integracion/2026-12-19-contrato-reclutamiento-talento-humano.md` (versión 1).

## 1. Intención y por qué

Gente 360 es el **sistema de Talento Humano (TH)**: es la **fuente oficial** de unidades y plazas, y el destino de las personas que RS selecciona. Este incremento implementa **el lado TH** del contrato v1: empujar catálogos a RS, recibir resultados de concursos (por webhook y por consulta de respaldo), traer a la persona seleccionada al expediente/nombramiento, y confirmar el ingreso a RS.

RS es de la misma casa (InnovaSoft) pero se integra **servidor a servidor** por su API pública de integración; TH NO consulta la base ni el código de RS.

## 2. Objetivos / No-objetivos / Anti-objetivos

**Objetivos (incremento completo):**
1. Configuración de la integración por sección `Reclutamiento` (secreto NUNCA en repo; gate `Habilitado`).
2. Cliente HTTP tipado a RS: `GET /estado`, `PUT /unidades`, `PUT /plazas`, `GET /concursos`, `GET /seleccionados[?...]`, `GET /seleccionados/{c}`, `GET /documentos/{id}/archivo`, `POST /seleccionados/{c}/ingreso`.
3. Empuje de catálogos: unidades y plazas de TH → RS, con el **estado de ocupación derivado** del nombramiento vigente.
4. Recepción de resultados: **receptor de webhook** (`concurso.adjudicado`/`concurso.desierto`) con verificación HMAC + anti-replay + deduplicación, y **worker de respaldo** que consulta `GET /seleccionados?pendientes=true` cada hora.
5. Orquestación resultado→TH: ubicar persona por cédula o crear expediente; descargar y adjuntar documentos; dejar la selección en una **bandeja** para que RH la convierta en nombramiento.
6. Confirmación de ingreso: `POST /seleccionados/{c}/ingreso` (`nombrado`/`renuncio`/`no_se_presento`) + reflejo del estado local.
7. Frontend: bandeja de selecciones pendientes con detalle y acciones; pantalla de **estado** de la integración (sin editar secretos); ítem de menú + permiso.

**No-objetivos (v1):** crear/gestionar concursos o postulaciones desde TH (eso vive en RS); exponer datos de personas NO seleccionadas; editar los secretos de integración desde la UI (viven en config, como RÚBRICA).

**Anti-objetivos (fallo aunque "funcione"):** procesar un webhook sin verificar la firma; duplicar expediente ante webhook repetido; filtrar datos de no seleccionados; guardar la llave/secreto en el repo, en la BD o en el navegador; romperse ante un campo nuevo del contrato.

## 3. Restricciones (Global Constraints)

- **Encoding:** en strings de C# y en templates Angular (backticks) NUNCA tildes/ñ literales; usar `\u00XX`. En `.md`/`.json` sí tildes. Verificar sobre el **blob commiteado**.
- **Persistencia:** EF Core **migraciones** (NO `EnsureCreated`, NO scripts sueltos para esquema). Toda tabla nueva es **por-institución con RLS**: `institucion_id`, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`, y `GRANT SELECT, INSERT, UPDATE, DELETE ON <t> TO gente360_app` (solo lo que use). Replicar exactamente el patrón de las tablas existentes (ver migración Inc21).
- **Secretos:** llave de integración y secreto del webhook en user-secrets/variables de entorno; `appsettings.json` solo placeholders. Nunca al repo.
- **HTTP saliente:** HttpClient **tipado** (patrón `ClienteRubrica`): base URL de opciones, cabecera `Authorization: Bearer <llave>`, y si hay Cloudflare Access, `CF-Access-Client-Id`/`CF-Access-Client-Secret`. Respuesta no 2xx → excepción tipada con estado+mensaje.
- **Multi-inquilino:** el webhook y el worker fijan el contexto de institución **imperativamente** antes de tocar tablas con RLS (patrón `RubricaCallbackEndpoints` / `NotificacionesWorker`).
- **Commits:** mensajes sin tildes; terminan con `Co-Authored-By: Claude Opus 4.8 <noreply@anthropic.com>`. Cuerpo de PR termina con la línea de atribución de Claude Code.
- **Autorización:** el server autoriza por su cuenta (gate de permiso), el front solo oculta UI.

## 4. Enfoque (una sola forma sensata)

Reusar los tres patrones ya probados en el repo, sin reinventar:
- **Config + gate:** `ReclutamientoOpciones` (como `RubricaOpciones`): opciones **siempre enlazadas** (lectura diferida); el cliente SALIENTE se registra solo si `Habilitado`; el webhook ENTRANTE lee opciones por petición y responde `503` si no está habilitado o falta el secreto.
- **Cliente saliente:** `IClienteReclutamiento` (Dominio) + `ClienteReclutamiento` (Infra), `AddHttpClient` tipado.
- **Webhook entrante + HMAC:** clonar `RubricaCallbackEndpoints` (bytes crudos → HMAC-SHA256 en tiempo constante → fijar institución → idempotencia).
- **Worker de respaldo:** `AddHostedService` como `NotificacionesWorker` (loop delgado por institución).

### Decisión de mapeo de plaza (ocupación)
El `EstadoPlaza` de G360 es **presupuestario** (Activa/Congelada/Eliminada), no de ocupación. RS pide `Vacante|Ocupada|Vacante temporal|Temporalmente ocupada|Especial`. **Regla de derivación (R-25-1):**
- Plaza `Congelada`/`Eliminada` → `Especial` (no concursable; no se expone como vacante).
- Plaza `Activa` **con** nombramiento vigente (sin fecha fin o fin futuro) → `Ocupada` (+ `ocupante` = nombre de la persona).
- Plaza `Activa` **sin** nombramiento vigente → `Vacante`.
- `Vacante temporal`/`Temporalmente ocupada` quedan fuera de v1 (G360 no modela interinato a nivel de plaza todavía); documentado como follow-up.
- `cargo` ← nombre de la Clase de puesto (`ClaseDePuestoId`→`clase_puesto.nombre`), o `Clase` (texto) si no hay FK. `bandaSalarial` ← `CategoriaSalarial` (texto) si existe, si no vacío. `vence` ← null en v1.

### Decisión de sincronización (R-25-2)
v1 sincroniza por **dos vías**, sin tocar cada endpoint de mutación:
- Un **endpoint admin** `POST /integracion/reclutamiento/sincronizar` (gate admin de institución) que hace push completo de unidades y luego plazas (lotes ≤2000).
- Un **worker nocturno** (parte del mismo hosted service, o uno dedicado) que repite el push completo como red de seguridad.
- Empuje por-cambio (hook en cada alta/edición) queda **diferido** (follow-up documentado); el push completo cubre consistencia.

### Decisión de intake (R-25-3)
Cada resultado adjudicado crea/actualiza una fila local `seleccion_reclutamiento` (estado `Pendiente`), ubica/crea la persona por cédula, adjunta documentos, y queda en **bandeja** para RH. El nombramiento **no** se crea automático (lo hace RH con el flujo existente); al cerrarlo, RH confirma el ingreso a RS. Concurso `desierto` → fila con estado `Desierto` + motivo, sin persona.

## 5. Modelo de datos (migración `Inc25Reclutamiento`)

Dos tablas nuevas por-institución (RLS + policy + GRANT):

**`seleccion_reclutamiento`** — una por concurso cerrado conocido por TH:
- `id` (identity), `institucion_id`, `concurso` (varchar, único por institución), `tipo_concurso`, `resultado` (`adjudicado`/`desierto`), `fecha_cierre`, `motivo` (nullable),
- `plaza_codigo`, `cargo`, `id_candidato` (nullable), `persona_id` (nullable, FK compuesta a persona), `identificacion` (nullable), `nombre_candidato` (nullable),
- `estado_local` (`Pendiente`/`Nombrado`/`Renuncio`/`NoSePresento`/`Desierto`), `puntaje` (nullable), `payload` (jsonb: snapshot del `GET /seleccionados/{c}` para auditoría), `recibido` (timestamptz), `procesado` (timestamptz nullable).
- Índice único `(institucion_id, concurso)`.

**`evento_reclutamiento_recibido`** — deduplicación de webhooks:
- `id` (identity), `institucion_id`, `evento_id` (varchar, el `id` del aviso), `recibido` (timestamptz). Único `(institucion_id, evento_id)`.

Permiso sembrado: `reclutamiento.gestionar` (bandeja + acciones + sincronizar; el estado/salud se puede ver con el mismo permiso).

## 6. Superficie HTTP nueva (TH)

- `POST /integracion/reclutamiento/webhook` — **AllowAnonymous**, HMAC. Verifica firma sobre `fecha + "." + cuerpoCrudo`; cabeceras `X-Reclutamiento-Evento|Id|Fecha|Firma`; rechaza >5 min; dedupe por `id`; responde `200` rápido y procesa; `401` si firma inválida; `503` si deshabilitado/sin secreto.
- `GET /integracion/reclutamiento/estado` — gate `reclutamiento.gestionar`: proxy a `GET /estado` de RS (ambiente, versión) + si está habilitado.
- `POST /integracion/reclutamiento/sincronizar` — gate admin institución: push completo unidades+plazas.
- `GET /reclutamiento/selecciones[?estado=]` — gate `reclutamiento.gestionar`: bandeja local, acotada por institución.
- `GET /reclutamiento/selecciones/{concurso}` — detalle (incluye nómina elegibles del payload).
- `POST /reclutamiento/selecciones/{concurso}/sincronizar` — trae/actualiza el detalle desde RS (`GET /seleccionados/{c}`) y procesa intake.
- `POST /reclutamiento/selecciones/{concurso}/ingreso` — gate `reclutamiento.gestionar`: envía `POST /seleccionados/{c}/ingreso` a RS y refleja `estado_local`.

## 7. Frontend (Angular 22, signals)

- `reclutamiento.api.ts` (core/api): tipos + llamadas a los endpoints TH anteriores.
- **Bandeja de Reclutamiento** (`/reclutamiento`, `permisoGuard('reclutamiento.gestionar')`): lista de selecciones (concurso, cargo, persona, estado), detalle con persona + documentos (enlace de descarga vía backend) + nómina elegibles; acciones: "Traer al expediente" (crea/liga persona + adjunta docs), ir al nombramiento, y registrar ingreso (`nombrado`/`renuncio`/`no_se_presento`).
- **Estado de integración** (dentro de la misma pantalla o en Config): muestra `GET /estado` (habilitado, ambiente) y botón "Sincronizar catálogos ahora" (admin). NO edita secretos.
- Ítem de menú `Reclutamiento` (`solo: 'institucion'`, `permiso: 'reclutamiento.gestionar'`).

## 8. Review Focus (entradas que el contrato implica y que ningún caso feliz ejercita)

1. **Firma HMAC inválida/ausente** en el webhook → `401`, sin efectos. (test)
2. **Webhook repetido** (mismo `id`) → `200` sin duplicar expediente ni fila. (test dedupe)
3. **Aviso viejo** (`X-Reclutamiento-Fecha` > 5 min) → descartar. (test)
4. **Concurso desierto** (`persona` null) → fila `Desierto` + motivo, sin crear persona ni descargar nada. (test)
5. **Persona ya existe por cédula** → ligar, NO crear duplicado; **persona nueva** → crear expediente. (test ambos)
6. **PUT con unidad inexistente** → el cliente propaga `422` con detalle; la sync reporta rechazados sin romperse. (test)
7. **RS deshabilitado/sin llave** (`503`) o llave inválida (`401`) → la sync y el estado degradan con mensaje claro, no excepción no controlada. (test)
8. **Documento 404** al descargar (no seleccionado/concurso no cerrado) → se omite ese adjunto y se sigue. (test)
9. **Derivación de ocupación**: plaza Activa sin nombramiento = Vacante; con vigente = Ocupada; Congelada = Especial. (test del mapeador)

Cada línea se fija con su prueba en la tarea dueña del código (ver plan).

## 9. Rulings

- **R-25-1** Derivación de ocupación de plaza (arriba); interinato temporal diferido.
- **R-25-2** Sync por endpoint admin + worker nocturno; empuje por-cambio diferido.
- **R-25-3** Intake deja la selección en bandeja; el nombramiento lo crea RH, no es automático.
- **R-25-4** Secretos SOLO en config (como RÚBRICA); la UI no los edita, solo muestra estado.
- **R-25-5** `payload` jsonb guarda el snapshot del resultado para auditoría y para tolerar campos nuevos del contrato.
- **R-25-6** Ruta del webhook TH: `/integracion/reclutamiento/webhook` (la URL pública exacta se configura en RS al desplegar).

Ver también el contrato vendorizado y [[gente360-sistema-real]].
