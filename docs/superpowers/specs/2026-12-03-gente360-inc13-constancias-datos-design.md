# Gente 360 — Incremento 13: Autoservicio ampliado (constancias y actualización de datos con aprobación) — diseño

**Fecha:** 2026-12-03
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan de implementación (`docs/superpowers/plans/2026-12-03-gente360-inc13-constancias-datos.md`)

## 1. Intención y por qué

Ampliar el autoservicio del funcionario (Inc 8) en los dos huecos que ese mismo incremento dejó
explícitamente diferidos:

1. **Constancias.** El funcionario genera **él mismo**, al instante, sus constancias **laboral**,
   **salarial** y de **tiempo laborado**, en PDF membretado por institución, con **número oficial** y un
   **QR + código de verificación pública** para que un tercero (banco, otra institución) valide su
   autenticidad en línea. Hoy el sistema **no genera ningún PDF**; `Documento.cs` dejó anotado "sin QR
   (Incremento 2)".
2. **Actualización de datos con aprobación de RH.** El funcionario solicita cambios en sus **datos
   sensibles** (datos personales de identidad, contactos de emergencia, beneficiarios); la solicitud
   entra a una **bandeja de RH** que aprueba o rechaza, y solo al aprobar se aplica al expediente, con
   bitácora del antes/después. Hoy el funcionario solo edita su **contacto** (correo/teléfono/dirección)
   y **de forma directa**, sin revisión (Inc 8, §7.4); emergencia y beneficiarios ni siquiera eran
   editables (Inc 8, §2 "follow-up").

Ambas piezas comparten el tema "autoservicio ampliado" y el patrón ya establecido de **solicitud →
bandeja → resolución** (Vacaciones/Permisos) y el patrón **`/me/*` con `Propia`/409** (Inc 8).

## 2. Objetivos

**A. Constancias**
- **Emisión self-service** (`/me/constancias`): el funcionario emite su propia constancia **laboral**,
  **salarial** o de **tiempo laborado**; se genera el PDF, se guarda y se devuelve para descarga.
- **PDF institucional**: membrete por institución (nombre/logo según marca), cuerpo formal costarricense,
  número oficial (`CONST-AAAA-NNNNNN` por institución y año), fecha de emisión, y un **QR** que apunta a
  la página pública de verificación `{/verificar/:codigo}`.
- **Verificación pública** (`GET /publico/constancias/{codigo}`, sin login): confirma autenticidad y
  devuelve solo datos públicos seguros (institución, nombre de la persona, tipo, fecha de emisión,
  estado vigente/anulada, huella SHA-256). **Nunca** re-expone el salario ni el PDF.
- **Listado y re-descarga** de las constancias propias; el PDF emitido se **guarda** (almacén de objetos)
  y la huella SHA-256 es la del PDF guardado.
- **Lado RH** (`/personas/{id}/constancias`, permiso `constancias.emitir` + población): RH emite por el
  funcionario y puede **anular** una constancia emitida por error (la verificación pública pasa a
  "anulada").

**B. Actualización de datos con aprobación**
- **Solicitud de cambio** (`/me/actualizaciones`): el funcionario propone cambios en **datos
  personales** (nombre, apellidos, fecha de nacimiento, tipo y número de identificación), **contactos de
  emergencia** y **beneficiarios** (listas estructuradas), con una justificación.
- **Bandeja de RH** (`/actualizaciones/bandeja`, permiso `actualizacion.aprobar` + población) con el
  **diff** (valor actual vs. propuesto); **aprobar** aplica los cambios al expediente en una transacción
  (con bitácora antes/después) y **rechazar** exige motivo. Separación de deberes: nadie aprueba la suya.
- **Seguimiento y cancelación** de las solicitudes propias; **una sola** solicitud pendiente por persona.
- El **contacto** (correo/teléfono/dirección) **sigue siendo directo** (Inc 8), sin cambios.

**C. Notificaciones (reusa Inc 12, aditivo)**
- Avisar al funcionario cuando su solicitud de datos se **resuelve**, y a RH cuando entra una **nueva**
  solicitud, con dos tipos nuevos en el catálogo de notificaciones. (Tarea final, desacoplable.)

## 3. No-objetivos (explícitos)

- **Sin firma digital/criptográfica del PDF.** La autenticidad se da por el **código + QR + verificación
  en línea** y la huella SHA-256, no por firma PKI. (Posible incremento futuro.)
- **Salario = salario base de la plaza** del nombramiento vigente (`Plaza.MontoBase`). **Sin** cálculo de
  pluses, anualidades, deducciones ni salario bruto/neto en v1 (la constancia lo dice explícitamente).
- **Sin adjuntar documentos de respaldo** a la solicitud de cambio de datos en v1 (no hay carga de
  documentos por `/me`; el funcionario justifica por texto y RH coteja por fuera). *Follow-up.*
- **Sin edición directa de identidad.** Los datos personales **solo** cambian por el flujo de aprobación;
  el funcionario nunca los escribe directo.
- **Sin aprobación del cambio de contacto** (correo/teléfono/dirección): sigue directo como en Inc 8.
- **Sin migrar emergencia/beneficiarios a tablas hijas.** Se mantienen como `jsonb` en `persona`
  (como hoy), pero con **forma validada** en la API (DTO) al solicitar y al aplicar.
- **Sin aprobación jerárquica** para datos: aprueba **RH central** (permiso + población), no la jefatura.

## 4. Restricciones (heredadas del proyecto)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL + RLS; Angular 22 standalone + signals
  (zoneless, OnPush). Pruebas xUnit + Testcontainers / Vitest (`ng test`).
- **Multiinstitución doble barrera**: cada consulta filtra `InstitucionId == inst` **además** de la RLS;
  AK compuesta `(id, institucion_id)` + FKs compuestas a entidades de la misma institución. Excepción
  deliberada y documentada: la tabla pública de verificación (ver §5.1.3).
- **Migraciones** (no `EnsureCreated`): tabla(s) nueva(s) con RLS + policy `aislamiento_institucion` +
  `GRANT`; permisos nuevos por `INSERT INTO permiso ... ON CONFLICT DO NOTHING` y su `Down` que borra
  `rol_permiso` + `permiso`. Comando: `--project src/Gente360.Infraestructura --startup-project
  src/Gente360.Infraestructura` con la cadena **admin**.
- Secretos fuera del repo (user-secrets / entorno). Este incremento **no agrega secretos**.
- **Reloj**: `IReloj.HoyCR()` para la fecha de negocio; `TimeProvider` inyectado para marcas de tiempo.
  Nunca `DateTime.Now`.
- Encoding: en `.cs`/`.ts`/`.js` **nunca** acentos/ñ literales (usar `\u00XX`) y verificar sobre el blob
  commiteado; en `.md`/`.json`/SQL sí van acentos; en HTML dentro de strings, entidades HTML.
- Enums serializan como string (`JsonStringEnumConverter`, sin enteros); en EF
  `.HasConversion<string>().HasMaxLength(20)`.

## 5. Enfoques considerados

### 5.1 Constancias

#### 5.1.1 Generación de PDF (nuevo en todo el sistema)
- **(A) QuestPDF (LicenseType.Community) + QRCoder para el QR. Elegido.** QuestPDF es la librería de PDF
  ya usada en la familia IFAM (SIGESTI), declarativa y sin dependencias nativas; QRCoder (MIT, puro .NET)
  genera el PNG del QR. Un **`GeneradorConstanciaPdf`** en Infraestructura arma el documento a partir de
  un modelo plano (datos ya resueltos), de modo que el dominio no dependa de QuestPDF.
- (B) Plantilla HTML → PDF headless (Playwright/wkhtmltopdf) — **descartado:** dependencia pesada/nativa,
  peor para servidor institucional.
- (C) Componer el PDF a mano con una librería de bajo nivel — **descartado:** reinventa QuestPDF.

#### 5.1.2 Qué se guarda (integridad del documento emitido)
Se **persiste el PDF** en `IAlmacenObjetos` (igual que Documentos) y la huella SHA-256 es la del **PDF
guardado**, no una re-generación. Motivo: regenerar podría diferir byte a byte (versión de QuestPDF,
fuentes) y romper la huella. La re-descarga devuelve exactamente el documento emitido.

#### 5.1.3 Verificación pública y el problema de RLS (decisión clave)
El endpoint público **no tiene JWT ni institución**, así que una consulta normal bajo RLS (que exige
`app.institucion_id`) devolvería **cero filas**. Para resolverlo con la mínima superficie expuesta:

- **`constancia_emitida`** — tabla **con RLS** (tenant), registro completo para el lado autenticado
  (incluye `contenido_snapshot_json`, huella, referencia al PDF, estado).
- **`verificacion_constancia`** — tabla **sin RLS** (como `permiso`), **registro público mínimo** escrito
  en la **misma transacción**: `codigo` (único global), `institucion_id`, `institucion_nombre`,
  `persona_nombre`, `tipo`, `fecha_emision`, `huella_sha256`, `vigente`. **No** lleva salario, ni PDF, ni
  snapshot. El endpoint público la lee por `codigo` con el rol de app (no necesita institución). Al
  anular, se actualiza `vigente=false` en la misma transacción que `constancia_emitida`.

*Ruling:* dos tablas en lugar de una porque el endpoint público debe leer **entre instituciones** por
código, y así la tabla legible sin RLS contiene **solo** lo que es seguro mostrar; el dato sensible
(salario, PDF, snapshot) nunca sale del tenant. El `codigo` es un token aleatorio URL-safe de 128 bits
(no adivinable) y el endpoint público va **rate-limited** por IP.

#### 5.1.4 Numeración oficial
`CONST-AAAA-NNNNNN` secuencial por **(institución, año)**; índice único `(institucion_id, numero)`. El
repositorio calcula `max+1` dentro de la transacción y reintenta **una** vez ante colisión `23505`
(misma técnica que `NotificacionRepositorio.CrearSiAusente`). La brecha de concurrencia es la misma ya
aceptada en el resto del sistema.

#### 5.1.5 Contenido por tipo
- **Laboral:** nombre, identificación, que labora en la institución desde `FechaIngreso`, en el puesto del
  **nombramiento vigente** (`Puesto`, `Clase`, `Jornada`, `Condicion`, unidad), estado activo.
- **Salarial:** lo de la laboral + **salario base** = `Plaza.MontoBase` de la plaza ligada al
  nombramiento vigente. Si no hay nombramiento vigente **con plaza y monto**, responde **409** "No hay un
  salario registrado para emitir la constancia salarial".
- **Tiempo laborado:** antigüedad calculada con `CalculadoraAntiguedad` a la fecha de hoy (años, meses),
  neta de períodos no computables.
- Todas requieren **nombramiento vigente**; sin él, 409 (salvo tiempo laborado, que solo requiere
  `FechaBaseAntiguedad`). *Ruling a confirmar con IFAM: ¿emitir laboral a persona en estado Pasivo
  (excolaborador) como "constancia de tiempo servido"? v1 exige persona Activa.*

### 5.2 Actualización de datos
- **(A) Una entidad `SolicitudActualizacionDatos` con los cambios propuestos en JSON + bandeja RH.
  Elegido.** Reusa el patrón `Solicitud*`/`Estado*`/bandeja/resolver de Permisos, pero con **aprobador
  central** (permiso + población) en vez de jerárquico. Al aprobar, aplica los campos a `persona`
  (`ExecuteUpdate` de los campos sensibles + jsonb) con bitácora antes/después, en una transacción.
- (B) Reusar el motor multi-paso de Acciones de Personal — **descartado:** ese motor es para movimientos
  de nombramiento con cadena configurable; un cambio de datos es un paso simple de RH.
- (C) Campos sueltos por solicitud (una fila por campo) — **descartado:** el cambio es atómico (el
  funcionario propone un conjunto coherente) y el diff se lee mejor como un bloque.

*Reglas:* **una sola** solicitud `Solicitada` por persona a la vez (409 si ya hay una). El JSON de cambios
contiene solo los campos que cambian; se valida forma y topes (nombre/identificación longitudes,
fecha de nacimiento razonable, emergencia `{nombre, parentesco, telefono}`, beneficiarios
`{nombre, identificacion, parentesco, porcentaje}` con suma de porcentajes ≤ 100).

### 5.3 Notificaciones (aditivo, reusa Inc 12)
Dos tipos nuevos en `CatalogoTiposNotificacion` + dos entradas en el mapa acción→tipo de
`GeneradorEventos`:
- `actualizacion_datos_solicitada` (Aviso) → `RolConPermiso("actualizacion","aprobar")`, canal correo.
- `actualizacion_datos_resuelta` (Info) → `PersonaDeLaEntidad` (el funcionario, que es el sujeto), correo.

El `PersonaId` de la solicitud es el del propio funcionario, así que `PersonaDeLaEntidad` lo resuelve
directo. Degradable: si se omite esta tarea, el flujo funciona igual (el funcionario ve el estado en su
pantalla de seguimiento).

## 6. API (endpoints nuevos)

**Constancias — autoservicio (`RequireAuthorization()` + `Propia`/409):**
- `POST /me/constancias` body `{ tipo }` (`Laboral|Salarial|TiempoLaborado`) → genera, guarda y devuelve
  `{ id, numero, codigo, tipo, fechaEmision }`.
- `GET /me/constancias` → lista de las propias (metadatos, sin snapshot).
- `GET /me/constancias/{id}/pdf` → re-descarga del PDF guardado (solo la propia).

**Constancias — RH (permiso `constancias.emitir` + población):**
- `POST /personas/{id}/constancias`, `GET /personas/{id}/constancias`,
  `GET /personas/{id}/constancias/{cid}/pdf`.
- `POST /personas/{id}/constancias/{cid}/anular` body `{ motivo }` → estado `Anulada` + `vigente=false`
  en la verificación pública.

**Constancias — verificación pública (`AllowAnonymous`, rate-limited por IP):**
- `GET /publico/constancias/{codigo}` → `{ institucion, persona, tipo, fechaEmision, estado, huella }` o
  404. Se mapea **antes** de la autorización; no toca RLS (lee `verificacion_constancia`).

**Actualización de datos — autoservicio (`Propia`/409):**
- `POST /me/actualizaciones` body `{ cambios, justificacion }` → crea `Solicitada` (409 si ya hay una
  pendiente; 422 si la forma/validación falla).
- `GET /me/actualizaciones` → historial propio.
- `POST /me/actualizaciones/{id}/cancelar` → cancela la propia `Solicitada`.

**Actualización de datos — RH (permiso `actualizacion.aprobar` + población):**
- `GET /actualizaciones/bandeja?pagina&tamano` → pendientes del alcance (central), con el diff.
- `POST /actualizaciones/{id}/aprobar` → aplica los cambios + bitácora `persona_datos_actualizados`;
  separación de deberes (no la propia).
- `POST /actualizaciones/{id}/rechazar` body `{ motivo }` (motivo obligatorio).

## 7. Modelo de datos (migración `Inc13Constancias...` o dos migraciones, ver plan)

**`constancia_emitida`** (RLS, AK compuesta, FKs compuestas a persona):
`id, institucion_id, persona_id, tipo (text/enum→string), numero, codigo, huella_sha256,
referencia_objeto, contenido_snapshot_json (jsonb), estado (Vigente|Anulada), emitido_por,
fecha_emision, anulado_por?, fecha_anulacion?, motivo_anulacion?`. Índices: único `(institucion_id,
numero)`, índice `(institucion_id, persona_id)`.

**`verificacion_constancia`** (SIN RLS; GRANT SELECT, INSERT, UPDATE):
`codigo (PK, text), institucion_id, institucion_nombre, persona_nombre, tipo, fecha_emision,
huella_sha256, vigente`. Único por `codigo` (es la PK).

**`solicitud_actualizacion_datos`** (RLS, AK compuesta, FK compuesta a persona):
`id, institucion_id, persona_id, cambios_json (jsonb), valores_anteriores_json (jsonb), justificacion,
estado (Solicitada|Aprobada|Rechazada|Cancelada), solicitado_por, fecha_creacion, resuelto_por?,
fecha_resolucion?, motivo_resolucion?`. Índice `(institucion_id, persona_id)`; índice parcial único de
"una pendiente por persona" `(institucion_id, persona_id) WHERE estado='Solicitada'`.

**Permisos nuevos** (catálogo global): `constancias.emitir`, `actualizacion.aprobar`.

**Enums de dominio:** `TipoConstancia { Laboral, Salarial, TiempoLaborado }`,
`EstadoConstancia { Vigente, Anulada }`, `EstadoSolicitudActualizacion { Solicitada, Aprobada,
Rechazada, Cancelada }`.

## 8. Frontend (Angular 22)

- **API:** extender `autoservicio.api.ts` (`emitirConstancia`, `misConstancias`, `descargarConstancia`,
  `solicitarActualizacion`, `misActualizaciones`, `cancelarActualizacion`) + nuevas clases para el lado RH
  (`constancias.api.ts` RH, `actualizaciones.api.ts` bandeja) y el **cliente público** (sin token) para
  `/publico/constancias/{codigo}`. La descarga reusa `ApiService.descargar`.
- **Mis constancias** (`features/constancias/mis-constancias`): emitir por tipo + lista con descarga y el
  código/estado. Tarjeta en el portal.
- **Verificación pública** (`features/constancias/verificar`): ruta **pública** `/verificar/:codigo`
  **fuera** del Shell/`authGuard`, muestra el resultado (auténtica/no encontrada/anulada). Es la página a
  la que apunta el QR.
- **Mis datos (solicitud de cambio)** (`features/mi-expediente` o `features/actualizaciones/mis-datos`):
  formulario de datos personales + listas de emergencia/beneficiarios (editables en el formulario de
  **solicitud**, no directo), con justificación y el estado de la solicitud vigente.
- **Bandeja de actualizaciones** (`features/actualizaciones/bandeja-actualizaciones`): diff actual vs.
  propuesto, aprobar/rechazar (reusa `MotivoFormComponent`).
- **Nav:** grupo **Autoservicio** → "Mis constancias", "Mis datos"; grupo **Gestión Humana** →
  "Constancias" (RH) y "Aprobar datos" (bandeja). Rutas con `permisoGuard` donde aplica; las de
  autoservicio solo autenticadas; `/verificar/:codigo` pública.
- `core/api/constancias-publico.api.ts` usa un `HttpClient` directo (sin el interceptor de JWT) o el
  endpoint se consume sin token (el interceptor no agrega cabecera si no hay sesión).

## 9. Rulings y notas (a confirmar con IFAM)

1. **Verificación pública muestra nombre + institución + tipo + fecha + estado + huella.** No muestra
   salario ni el PDF. *Confirmar si basta con confirmar autenticidad por huella sin mostrar el nombre.*
2. **Salario = salario base de la plaza** (`Plaza.MontoBase`) del nombramiento vigente; sin pluses ni
   anualidades. La constancia salarial lo dice. Si no hay plaza/monto, 409.
3. **Constancias solo para persona Activa** con nombramiento vigente (tiempo laborado requiere al menos
   `FechaBaseAntiguedad`). *Confirmar si excolaboradores (Pasivo) deben poder pedir "tiempo servido".*
4. **Datos sensibles que pasan por aprobación:** nombre, apellidos, fecha de nacimiento, tipo y número de
   identificación, contactos de emergencia, beneficiarios. El **contacto** sigue directo.
5. **Aprueba RH central** (`actualizacion.aprobar` + población), no la jefatura; separación de deberes.
6. **Una sola solicitud de datos pendiente por persona** a la vez.
7. **Sin adjuntos** en la solicitud de cambio v1 (justificación por texto). *Follow-up: permitir adjuntar
   respaldo escaneado.*
8. **Anulación de constancia** es de RH (`constancias.emitir`), no del funcionario; invalida la
   verificación pública.
9. **El PDF emitido se guarda**; la re-descarga entrega el mismo documento (huella estable).

## 10. Despliegue

- **Migración(es)** del Inc 13 (`--startup-project src/Gente360.Infraestructura`, cadena admin): crea
  `constancia_emitida`, `verificacion_constancia`, `solicitud_actualizacion_datos` y los permisos
  `constancias.emitir` y `actualizacion.aprobar`.
- **Otorgar** los permisos nuevos a los roles de RH que correspondan (no se asignan solos).
- **Config** opcional `Constancias:UrlVerificacionBase` (base del QR; por defecto el origen del front).
  Sin secretos nuevos.
- La página `/verificar/:codigo` debe ser **alcanzable sin login** (routing SPA público).
- Runbook `docs/despliegue-inc13.md`.
