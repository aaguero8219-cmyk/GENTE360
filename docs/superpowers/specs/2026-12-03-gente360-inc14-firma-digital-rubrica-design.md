# Gente 360 · Incremento 14 — Firma digital de documentos del expediente vía RÚBRICA

**Fecha:** 2026-12-03
**Estado:** Diseño para aprobación (luz verde pendiente)
**Autor:** Alberto Agüero Herrera + Claude (Opus 4.8)

---

## 1. Intención y por qué

Hoy GENTE360 produce documentos del expediente (las **constancias** del Inc 13) y resuelve
**acciones de personal** por una cadena de aprobación *por clic* (registro en base, sin documento
firmado). Ninguno tiene **valor jurídico de firma**: una constancia es un PDF con un QR que solo
verifica contra GENTE360, y una acción de personal aprobada es un conjunto de filas, no un acto
administrativo firmado.

El IFAM ya tiene el servicio central de firma digital: **RÚBRICA** (`firma.crinnovasoft.com`,
`C:\PROYECTO\RUBRICA-firma`), que firma PDFs en **PAdES B-LTA** con la **tarjeta de Firma Digital de
Costa Rica**, con varios firmantes en secuencia, repositorio central y verificación pública por QR.
Su **API de integración (Etapa 4)** está construida y pensada exactamente para que *otro sistema del
IFAM —GESTIÓN 360, SITRAMU, Carteles— mande PDF a firmar y recoja lo firmado* (comentario textual en
`IntegracionEndpoints.cs`).

Este incremento **integra GENTE360 a RÚBRICA como sistema integrado** y le da firma real a dos
documentos del expediente:

1. **Constancia oficial** firmada por **RH** con su tarjeta (el funcionario la solicita).
2. **Resolución de acción de personal** firmada por **la cadena de aprobadores** con su tarjeta, en
   secuencia (la aprobación por clic pasa a ser firma real).

## 2. Objetivos / No-objetivos / Anti-objetivos

### Objetivos
- Una **tubería de firma reutilizable** GENTE360 → RÚBRICA: enviar un PDF, llevar a la persona a
  firmar con su tarjeta, recibir el PDF firmado por callback y guardarlo en el expediente.
- **Constancia oficial**: el funcionario la solicita desde su autoservicio; RH la emite, la firma con
  su tarjeta y queda como `Documento` firmado del expediente, verificable en RÚBRICA.
- **Resolución de acción de personal**: generar el PDF de la resolución y firmarlo con la cadena de
  aprobadores (tarjeta, en secuencia); al completarse, la acción queda Aprobada y el PDF firmado vive
  en el expediente.
- Idempotencia, HMAC y aislamiento multi-institución correctos en el callback (es una entrada sin JWT).
- **Apagable** (`Rubrica:Habilitado=false` por defecto): sin configurar, nada cambia y los flujos
  previos (constancia simple con QR, aprobación por clic) siguen operando.

### No-objetivos
- No reimplementar firma digital dentro de GENTE360: RÚBRICA es el motor y el dueño de la verificación.
- No construir pantallas de administración de "sistemas integrados" (eso vive en RÚBRICA).
- No tocar la **constancia simple con QR** del Inc 13: se queda como está para necesidades instantáneas.
- No firmar documentos arbitrarios subidos (`Documento` genérico) en este incremento: solo constancias
  y resoluciones. La tubería queda lista para extenderse después.
- Nada de asistencia/marcación (eso es el Inc 15).

### Anti-objetivos (haría fracasar el incremento aunque "funcione")
- Que el callback acepte un cuerpo sin HMAC válido, o que procese dos veces el mismo evento, o que
  escriba en la institución equivocada.
- Que apagar RÚBRICA (o que una tarjeta falte) **bloquee** por completo la operación de RH o deje una
  acción de personal en un estado del que no se pueda salir.
- Doble-codificar acentos o perder los `\uXXXX` en `.cs`/`.ts` (gotcha recurrente del proyecto).

## 3. Restricciones (Global Constraints)

- **Backend**: .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL; **migraciones** (no
  `EnsureCreated`); xUnit + Testcontainers. **QuestPDF 2026.8.0** y **QRCoder** ya están (Inc 13).
- **Multi-tenant doble barrera** en toda tabla nueva con `institucion_id`: política RLS
  `aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` **y** filtro explícito `InstitucionId == inst` en cada
  consulta; AK compuesta `(Id, InstitucionId)` + FKs compuestas (Restrict); FK a `institucion` = Cascade.
- **Encoding**: en `.cs`/`.ts`/`.js` **nunca** tildes/ñ literales → `\uXXXX`; verificar el blob
  commiteado con `git show HEAD:<path> | grep -nP "[^\x00-\x7F]"` **y** `... | grep -nP "u00c3|u00e2"`.
  `.md`/`.json`/SQL con tildes reales; `.html` con entidades HTML salvo dentro de `{{ }}`.
- **Frontend**: Angular 22 standalone + signals (zoneless, OnPush), Vitest; JWT en `localStorage`
  `g360_token`; rutas bajo Shell con `permisoGuard`; `ApiService` (`descargar(ruta, archivo)` existe).
- **Secretos fuera del repo**: la clave de API y el secreto de avisos de RÚBRICA van en user-secrets /
  variables de entorno; `appsettings.json` solo placeholders y `Habilitado=false`. (Mismo patrón que
  `ConstanciasOpciones` del Inc 13 y que la propia RÚBRICA.)
- **Reloj**: `IReloj.HoyCR()` para fechas; `TimeProvider` para instantes. Nunca `DateTime.Now`.

## 4. El contrato de RÚBRICA (lo que GENTE360 debe hablar)

Verificado leyendo `IntegracionEndpoints.cs`, `SistemasEndpoints.cs`, `EntregasWorker.cs`,
`EntregasService.cs`, `VentanaDeFirmaEndpoints.cs`.

### 4.1 Registro (una vez, por ambiente — acción de admin en RÚBRICA)
`POST /api/admin/sistemas` (solo admin) con
`{codigo, nombre, urlRetornoPermitida, urlEntrega, limitePorMinuto}` → **una sola vez**
`{codigo, clave, secreto}`:
- `clave` = clave de API para `/api/integracion/*`.
- `secreto` = llave HMAC con que GENTE360 verifica cada callback.
- `urlRetornoPermitida` = prefijo permitido para la URL a la que vuelve el navegador tras firmar.
- `urlEntrega` = el callback que RÚBRICA invoca al cerrar un paquete (si vacío, el sistema solo
  descarga, sin callback). **GENTE360 usará callback.**
- Se rota con `POST /api/admin/sistemas/{codigo}/rotar`.

### 4.2 Crear un paquete de firma
`POST /api/integracion/paquetes` (auth = clave de API, header propio), **multipart**:
- `archivos`: 1..100 PDF.
- `datos` (JSON): `{ titulo, referenciaExterna (OBLIGATORIA, idempotencia por sistema),
  firmantes: [{cedula}] (≥1; nombre/correo se IGNORAN, salen del padrón de RÚBRICA),
  urlRetorno (OBLIGATORIA, debe caer dentro de urlRetornoPermitida),
  fechaLimite?, posicionSugerida? {pagina,x,y,ancho,alto}, titulos?[] }`.
- → **201** `{codigo, urlFirma}` (`urlFirma = {UrlPortal}/firmar/{codigo}`), o **200** con lo mismo si
  esa `referenciaExterna` ya existía (idempotente).
- Varios firmantes = **firma en secuencia** (orden del arreglo).

### 4.3 Firmar (lo hace la persona)
Se manda el navegador de la persona a `urlFirma`, o se abre en ventana con el guion público
`GET /integracion/rubrica.js`. La persona firma con **tarjeta + PIN** en el agente de escritorio
(`ifamfirma://`). En **desarrollo** hay firmante por software (`POST /api/dev/firmar-lote/{lote}` con
`Firma:PermitirFirmanteSoftware=true`), que es lo que usará la demo.

### 4.4 Consultar / descargar / cancelar
- `GET /api/integracion/paquetes/{codigo}` → estado del paquete y de cada documento + **huella** de la
  versión vigente. (Útil para mostrar avance de la cadena bajo demanda.)
- `GET /api/integracion/paquetes/{codigo}/documentos/{orden}` → PDF vigente (firmado o no).
- `GET .../zip`, `POST .../cancelar` (409 si ya terminó).
- Un sistema solo alcanza **sus** paquetes (403 ajenos, cuerpo que no revela nada).

### 4.5 El callback de entrega (cuando el paquete TERMINA)
`EntregasWorker` hace `POST multipart/form-data` a `urlEntrega` (reintentos 1/5/15 min, luego cada
hora, hasta 24h; sin seguir redirecciones; https obligatorio fuera de Development):
- Parte **`resumen`** (JSON UTF-8): `{ eventoId (Guid), codigo, referenciaExterna, estado, fecha,
  documentos: [{orden, ..., huella, nombreArchivo, estado}] }`.
- Parte **`documento-{orden}`** por cada PDF **firmado por todos** (`estado = Completada`), con su
  nombre original.
- Header **`X-Rubrica-Firma: sha256=<hex HMAC-SHA256 de los BYTES del resumen, llave = el secreto de
  avisos en UTF-8>`**.
- Header **`X-Rubrica-Evento: <eventoId>`** (el MISMO en todos los reintentos; también va DENTRO del
  resumen → se comparan).
- El receptor **debe** descartar un `eventoId` repetido (idempotencia) y contestar 2xx para que
  RÚBRICA marque la entrega como Entregada.
- El `estado` del resumen indica si cerró **Completada** (todos firmaron) o no (vencida/cancelada → no
  vienen partes `documento-*`).

## 5. Enfoques considerados (Approaches)

1. **Transporte del resultado: callback (entrega) vs. que GENTE360 haga polling.**
   RÚBRICA empuja el resultado por callback firmado con HMAC y con reintentos de 24h: es su mecanismo
   nativo y el único que trae los **bytes** firmados. **Elegido: callback**, con polling de
   `GET .../paquetes/{codigo}` solo para *mostrar avance* de la cadena bajo demanda (no para recibir el
   resultado). Descartado el polling como camino principal: duplicaría lógica y perdería los bytes.

2. **Resolución de acción: cómo se firma.**
   (a) *Finalización, 1 firmante*: la cadena por clic queda igual y al final una autoridad firma.
   (b) **La cadena firma con tarjeta** (en secuencia): la aprobación por clic se reemplaza por firma
   real. (c) *Finalización con firmantes configurables*.
   **Elegido por el usuario: (b).** Es lo más fiel a "la cadena firma" y le da valor jurídico a cada
   paso, a costa de acoplar la aprobación a que cada aprobador tenga tarjeta y a que RÚBRICA esté arriba
   (ver §8, dependencias y barandas).

3. **Constancia oficial: entidad nueva vs. extender `constancia_emitida` (Inc 13).**
   La constancia simple del Inc 13 es autoservicio instantáneo con QR de GENTE360; la oficial es
   RH-emitida, firmada con tarjeta y verificada por RÚBRICA: flujos y verificación distintos.
   **Elegido: entidad/flujo nuevo** (`solicitud_constancia_oficial`), dejando el Inc 13 intacto.

4. **Dónde vive el PDF firmado.**
   **Elegido: reusar `Documento` + `IAlmacenObjetos`** (ya guardan metadatos + SHA-256 + referencia
   opaca al objeto). El PDF firmado entra como un `Documento` de un tipo documental nuevo. Sin tabla
   binaria nueva.

5. **Verificación pública.**
   **Elegido: RÚBRICA es dueña** (el sello trae su QR → `/verificar/{codigo}` de RÚBRICA). GENTE360 no
   duplica verificación; su `/verificar` del Inc 13 sigue sirviendo solo a la constancia simple.

## 6. Diseño — la tubería de firma (núcleo compartido)

### 6.1 Configuración y secretos
Sección `Rubrica` en `appsettings.json` (placeholders) + `appsettings.Development.json`/user-secrets:
```jsonc
"Rubrica": {
  "Habilitado": false,
  "BaseUrl": "https://firma.crinnovasoft.com",   // dev: http://localhost:5000 (RÚBRICA local)
  "ClaveApi": "",                                  // secreto
  "SecretoAvisos": "",                             // secreto (llave HMAC del callback)
  "UrlRetornoBase": "https://gente360.../firma/retorno",
  "CodigoSistema": "gente360"
}
```
`RubricaOpciones` (patrón de `ConstanciasOpciones`). Si `Habilitado=false`, los endpoints de firma
responden 503/argumentan "firma no configurada" y los flujos previos no se afectan.

### 6.2 Cliente tipado `IClienteRubrica` (infra, `HttpClient`)
- `Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken)`
  — arma el multipart, pone la clave de API, devuelve `{codigo, urlFirma}`.
- `Task<EstadoPaquete> ObtenerEstadoAsync(string codigo, CancellationToken)` — para avance de cadena.
- `Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken)` — respaldo si el
  callback no trajera el PDF (p.ej. reproceso manual).
- `Task CancelarAsync(string codigo, CancellationToken)`.
- Registrado en DI solo si `Habilitado`; `AllowAutoRedirect=false`.

### 6.3 Entidad `SolicitudFirma` (local, tabla `solicitud_firma`, RLS doble barrera)
`{ Id, InstitucionId, Tipo (ConstanciaOficial|ResolucionAccion), ReferenciaExterna (única por
institución; = lo que se manda a RÚBRICA, p.ej. "g360-{inst}-const-{id}"), CodigoRubrica?,
Estado (Enviada|Firmada|NoCompletada|Cancelada|Fallida), FirmantesJson (cédulas, orden),
EntidadTipo+EntidadId (liga a solicitud_constancia_oficial o solicitud_accion_personal),
DocumentoFirmadoId?, EventoId? (último evento procesado, idempotencia), FechaCreacion, FechaCierre? }`.
- Índice único filtrado `(InstitucionId, ReferenciaExterna)`.
- Repositorio con `CrearEnviadaAsync`, `MarcarFirmadaAsync`, `MarcarNoCompletadaAsync`,
  `PorReferenciaAsync`, `PorEventoAsync`. Bitácora en la misma transacción.

### 6.4 El endpoint de callback
`POST /integracion/rubrica/entrega` — **fuera** del Shell/authGuard, `AllowAnonymous`, autenticado por
HMAC. Pasos (cada uno un caso de prueba):
1. Leer el multipart **conservando los bytes crudos** de la parte `resumen` (no re-serializar: el HMAC
   es sobre esos bytes exactos).
2. Calcular `HMAC-SHA256(secretoAvisos_utf8, resumenBytes)` y compararlo (tiempo constante) con el
   valor de `X-Rubrica-Firma`. Si no cuadra → **401**, sin tocar nada.
3. Deserializar el resumen; **comparar** `X-Rubrica-Evento` (header) con `resumen.eventoId`. Distintos
   → **400**.
4. **Resolver la institución ANTES de leer** (clave, ver §12.2): la `referenciaExterna` codifica la
   institución (`g360-{inst}-...`); tras verificar el HMAC se parsea ese `inst` y se **fija el
   contexto de institución** (`IContextoInstitucion`/`app.institucion_id`) imperativamente para este
   request `AllowAnonymous` (el callback no trae JWT). Sin esto, la RLS de `solicitud_firma` no deja
   leer la fila (quedaría invisible sin institución fijada). Actor = sistema (`UsuarioId` nulo en
   bitácora, acción a nombre de "RÚBRICA").
5. Con la institución ya fijada, buscar `SolicitudFirma` por `resumen.referenciaExterna` (+ `codigo`).
   No existe → **404** (con log; RÚBRICA reintenta, pero no debería pasar).
6. **Idempotencia**: si `SolicitudFirma.EventoId == resumen.eventoId` y ya está en estado terminal →
   **200** sin efectos.
7. Según `resumen.estado`:
   - **Completada**: por cada parte `documento-{orden}`, guardar bytes vía `IAlmacenObjetos`, crear un
     `Documento` (tipo documental "Constancia firmada" o "Resolución de acción de personal" según el
     tipo), con `HuellaSha256` = la huella del resumen (y verificarla contra los bytes recibidos).
     Marcar `SolicitudFirma.Firmada` + `DocumentoFirmadoId`, guardar `EventoId`, y ejecutar el
     **efecto de cierre** del flujo (ver §7.x), todo en una transacción. Notificar. → **200**.
   - **No completada** (vencida/cancelada): marcar `SolicitudFirma.NoCompletada`, ejecutar el efecto de
     *no firmado* del flujo (constancia: queda pendiente/avisada; acción: queda sin resolver).
     Notificar. → **200**.
8. Devolver 2xx salvo en 2/3 (fallos de autenticación del evento) para que RÚBRICA marque Entregada.
- **RLS**: `solicitud_firma` con doble barrera. El callback fija la institución resuelta; es el único
  camino que escribe sin JWT, documentado como tal (análogo a la excepción deliberada de
  `verificacion_constancia` en el Inc 13, pero aquí **sí** hay RLS: la institución se fija explícita).

### 6.5 Tipos documentales y almacén
Sembrar (idempotente) dos **tipos documentales** por institución: `constancia-firmada` y
`resolucion-accion-firmada`. El PDF firmado se guarda con `IAlmacenObjetos.GuardarAsync` y se registra
como `Documento` por `IDocumentoRepositorio.AgregarAsync` (bitácora `documento_carga` ya existe).

## 7. Diseño — los dos flujos

### 7.1 Constancia oficial (RH firma; el funcionario solicita)
- **Entidad** `solicitud_constancia_oficial` (RLS doble barrera):
  `{ Id, InstitucionId, PersonaId, Tipo (Laboral|Salarial|TiempoLaborado — reusa `TipoConstancia`
  Inc 13), Estado (Solicitada|EnFirma|Firmada|Rechazada), SolicitadaPor, EmitidaPor?, SolicitudFirmaId?,
  DocumentoFirmadoId?, FechaSolicitud, FechaFirma?, MotivoRechazo? }`.
- **Funcionario**: `POST /me/constancias/oficiales {tipo}` → crea Solicitada (una pendiente por
  tipo → 409 si ya hay) + notif a RH. `GET /me/constancias/oficiales` (sus solicitudes + descarga del
  PDF firmado cuando exista).
- **RH** (`constancias.emitir`, permiso del Inc 13; o nuevo `constancias.oficiales`): bandeja
  `GET /constancias/oficiales/bandeja`; `POST /constancias/oficiales/{id}/emitir` →
  (a) genera el PDF de la constancia (reusa `GeneradorConstanciaPdf`; **variante sin QR de GENTE360**,
  porque RÚBRICA pondrá su propio sello/QR), (b) resuelve la **cédula del RH actuante** (debe existir en
  el padrón de RÚBRICA), (c) `IClienteRubrica.CrearPaqueteAsync` con ese firmante y `urlRetorno`,
  (d) crea `SolicitudFirma` + pasa la solicitud a `EnFirma`, (e) devuelve `urlFirma`. RH firma en RÚBRICA.
  `POST /constancias/oficiales/{id}/rechazar {motivo}`.
- **Cierre** (callback Completada): el `Documento` firmado queda en el expediente de la persona,
  solicitud → `Firmada`, notif al funcionario.
- El **salario** (constancia salarial) sale de `Plaza.MontoBase` como en el Inc 13.

### 7.2 Resolución de acción de personal (la cadena firma con tarjeta)
- **Generador nuevo** `IGeneradorResolucionAccionPdf` (QuestPDF): acto administrativo formal —
  encabezado institucional, número de acción, persona, puesto/clase/unidad destino, tipo de acción,
  fecha efectiva, vigencia, justificación, y un **área de firmas** donde caen los sellos de RÚBRICA.
- **Cambio de flujo**: al proponerse la acción (hoy `Solicitada → EnAprobacion` por clic), se genera la
  resolución y se crea un **paquete RÚBRICA con los aprobadores de la cadena (`PasoAprobacionTipo`, en
  orden) como firmantes en secuencia**. La acción entra en estado **`EnFirma`** (estado nuevo en
  `EstadoSolicitudAccion`). El endpoint de **aprobar por clic se retira** (o queda como no-op que
  redirige a la `urlFirma`); **rechazar se conserva** (`POST /acciones-personal/{id}/rechazar` →
  cancela el paquete RÚBRICA + acción `Rechazada`).
- **Avance**: RÚBRICA solo avisa al **cerrar** el paquete, no por firmante. Para mostrar "firmó 2 de 3"
  GENTE360 consulta `ObtenerEstadoAsync` **bajo demanda** (al abrir el detalle). El estado autoritativo
  del cierre es el callback.
- **Cierre** (callback Completada): acción → `Aprobada`, `ResueltoPor`/`FechaResolucion`, se guarda la
  resolución firmada como `Documento`, y se **aplica el nombramiento resultante** (lógica existente
  `NombramientoResultanteId`). Notif `accion_personal_resuelta` (ya existe).
- **No completada**: acción vuelve a un estado del que RH pueda salir (p.ej. `Rechazada` con motivo
  "firma no completada / vencida", o un `EnFirma` que RH puede re-enviar). **Decisión de diseño:** marcar
  `Rechazada` con motivo automático y permitir a RH volver a proponer; nunca dejarla colgada.
- **Precondición** (baranda): antes de crear el paquete, validar que **cada aprobador de la cadena tiene
  cédula** (la que RÚBRICA resolverá). Si falta, no se crea el paquete y se avisa a RH con el detalle;
  la acción no entra en `EnFirma`.

## 8. Notificaciones, bitácora, seguridad

- **Tipos de notificación nuevos** (en `CatalogoTiposNotificacion`, patrón Inc 12/13):
  `constancia_oficial_solicitada` → `RolConPermiso("constancias","emitir")`, correo;
  `constancia_oficial_firmada` → `PersonaDeLaEntidad`, correo;
  `accion_personal_en_firma` → `AprobadorActual` (a quién le toca firmar), correo;
  `firma_no_completada` → RH/solicitante, correo. (Actualizar el test de conteo del catálogo.)
- **Bitácora**: `solicitud_firma_enviada`, `documento_firmado`, `constancia_oficial_*`,
  `accion_resolucion_firmada`, `entrega_rubrica_recibida`. El callback escribe con `UsuarioId` nulo
  (actor = sistema).
- **Seguridad del callback**: HMAC en tiempo constante; rechazo de evento repetido; institución fijada
  explícitamente; sin seguir redirecciones; el endpoint no filtra nada en el cuerpo de error.
- **Permisos**: reusar `constancias.emitir`; `acciones.*` por población como hoy. Sin permisos de
  administración de RÚBRICA (eso vive allá).

## 9. Dependencias operativas y barandas (lo que condiciona la puesta en marcha)

1. **Registrar GENTE360 como sistema** en la instancia de RÚBRICA de cada ambiente (admin de RÚBRICA):
   da `clave`+`secreto`+`urlRetornoPermitida`+`urlEntrega`. En **dev** se corre RÚBRICA local y se
   registra `gente360` apuntando `urlEntrega` al callback local.
2. **Padrón**: cada firmante (RH para constancias; cada aprobador para resoluciones) debe existir como
   usuario con **cédula** en RÚBRICA. Si no, no se puede firmar (baranda §7.2).
3. **Firma real**: tarjeta física + agente de escritorio `ifamfirma://`. En dev, firmante por software.
4. **Apagado por defecto**: `Rubrica:Habilitado=false`. Encendido por ambiente, nunca en el repo.
5. **Despliegue**: `firma.crinnovasoft.com` ya responde 200. Falta confirmar que la instancia que sirve
   ese dominio tiene la Etapa 4 (API de integración) y acceso de admin para registrar `gente360`.

## 12. Decisiones del builder-check (refinan §6–§8)

Un revisor fresco leyó el diseño contra el código real y sacó seis puntos; estas son las decisiones
tomadas (todas de ingeniería, consistentes con los anti-objetivos y los patrones del repo):

1. **Acción firmada pero el nombramiento no se puede aplicar.** Hoy aplicar el nombramiento resultante
   puede fallar con seis conflictos (`SinVigenteAlAplicar`, `RangoVacioAlAplicar`, `TraslapeAlAplicar`,
   `PlazaInvalidaAlAplicar`, `PlazaOcupadaAlAplicar`), que hoy salen como 409 en el clic final. En el
   modelo nuevo la cadena firma primero (horas/días) y el nombramiento se aplica en el callback: para
   entonces la plaza puede estar ocupada o el vigente pudo cambiar. **Decisión:** el callback SIEMPRE
   guarda la resolución firmada (no se puede "des-firmar") y devuelve 2xx; luego intenta aplicar el
   nombramiento. Éxito → acción `Aprobada` + nombramiento. Conflicto → **estado nuevo
   `FirmadaPendienteAplicar`** con el conflicto registrado, se avisa a RH, y RH resuelve el conflicto y
   re-aplica por un endpoint nuevo (`POST /acciones-personal/{id}/aplicar`). Nunca queda colgada.
2. **Resolución de institución en el callback (circularidad con RLS).** Resuelto en §6.4: la
   `referenciaExterna` lleva el `inst`; se parsea tras el HMAC y se fija el contexto antes de la
   lectura. `solicitud_firma` **sí** tiene RLS (a diferencia de `verificacion_constancia` del Inc 13);
   el contexto se fija imperativamente. Esto hace la codificación de `referenciaExterna`
   **load-bearing** y exige un `IContextoInstitucion` mutable (o un DbContext/conexión dedicada) para
   el request anónimo del callback.
3. **Invitar a los firmantes 2..N / notificación de turno.** RÚBRICA solo avisa al **cerrar** el
   paquete (no por firmante), y los firmantes internos del IFAM **firman en el portal de RÚBRICA con su
   cuenta** y RÚBRICA ya les manda **recordatorios de turno** (`RecordatoriosService`). **Decisión:**
   GENTE360 **no** maneja turnos ni manda notificación por firmante. Al crear el paquete, una sola
   notificación a los aprobadores de la cadena ("tenés una resolución para firmar en RÚBRICA" + enlace
   al portal); el turno y los recordatorios los maneja RÚBRICA; el estado autoritativo de cierre llega
   por callback; el avance ("firmó 2 de 3") se consulta bajo demanda con `ObtenerEstadoAsync`. Se
   **retira** el tipo `accion_personal_en_firma → AprobadorActual` de §8 y se reemplaza por
   `accion_personal_para_firma` → destinos = los aprobadores de la cadena, una vez, al crear.
4. **De dónde sale la cédula del firmante.** `Usuario` no tiene cédula, solo `PersonaId?`; `Persona`
   tiene `TipoIdentificacion ∈ {Cedula,Dimex,Pasaporte}` + `NumeroIdentificacion`. **Decisión:** el
   firmante (RH actuante; cada aprobador) debe tener `Usuario.PersonaId` → se envía
   `Persona.NumeroIdentificacion`. RÚBRICA es el **gate autoritativo**: no se pre-excluye por tipo de
   identificación; si RÚBRICA responde 400 ("cédulas desconocidas"), el emitir/proponer **falla en
   firme, sincrónicamente, sin cambiar de estado**, y se muestra el detalle. La baranda local (tiene
   `PersonaId` + identificación) es un filtro temprano, no la verdad. Si `Usuario.PersonaId` es nulo →
   no puede firmar, con mensaje claro.
5. **Autorización de rechazo y SoD sin el clic de aprobar.** Se conserva el modelo `Elegibilidad`
   actual: puede **rechazar** cualquier aprobador de la cadena (o el admin-de-institución por bypass)
   mientras el paquete siga en proceso; rechazar cancela el paquete RÚBRICA y deja la acción
   `Rechazada` con motivo. **SoD:** el proponente no puede ser firmante de su propia acción → se valida
   **al proponer** (si el proponente está en la cadena de firmantes, se rechaza la creación). El bypass
   de admin sobrevive solo para **rechazar** (no hay "firmar en nombre de la tarjeta de otro").
6. **Idempotencia de `referenciaExterna` al reemitir.** La creación de RÚBRICA es idempotente por
   `(sistema, referenciaExterna)`: la misma referencia devuelve el paquete **viejo**. **Decisión:** la
   `referenciaExterna` lleva un **discriminador de intento** (`g360-{inst}-const-{id}-{intento}` /
   `...-accion-{id}-{intento}`), y cada reemisión crea una **`SolicitudFirma` nueva** con referencia
   distinta. Así reemitir una constancia oficial sobre la misma solicitud inicia una ronda de firma
   nueva en vez de resucitar el paquete muerto.

## 10. Qué queda al criterio del constructor
- Forma exacta de los DTO de endpoints, nombres de componentes/servicios Angular, textos de UI.
- Layout fino del PDF de resolución (dentro de lo que pide §7.2).
- Si el "avance de cadena" se muestra con un botón "actualizar" o al abrir el detalle (ambos válidos).
- Estructura de carpetas siguiendo los patrones del repo (Constancias/, AccionesPersonal/, etc.).

## 11. Entregable y demo
Rama `feat/gente360-inc14-firma-digital-rubrica`, ritual SDD completo, merge FF a `main`, migraciones
dev aplicadas, y **demo end-to-end con firmante por software**: (1) funcionario solicita constancia →
RH emite → firma por software → PDF firmado en el expediente; (2) acción de personal → cadena firma por
software en secuencia → acción Aprobada + resolución firmada + nombramiento aplicado; (3) callback
rechaza un HMAC inválido y descarta un evento repetido.
