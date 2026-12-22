# Integración: Reclutamiento y Selección ⇄ Sistema de Talento Humano

**Versión del contrato:** 1 · **Fecha:** 19 de diciembre de 2026 · **Sistema emisor:** Reclutamiento y Selección (InnovaSoft CR)

Este documento explica cómo el **sistema de Talento Humano (TH)** se conecta con el **sistema de Reclutamiento y Selección (RS)**. Está escrito para el equipo o el asistente que desarrolla TH: contiene todo lo necesario para implementar la integración sin consultar el código de RS.

---

## 1. Resumen en una página

| Qué | Dónde manda | Cómo viaja |
|---|---|---|
| **Unidades** (departamentos) | **TH** es la fuente oficial | TH → RS con `PUT /unidades` |
| **Plazas** (puestos de la estructura y su estado) | **TH** es la fuente oficial | TH → RS con `PUT /plazas` |
| **Concursos, postulaciones, evaluación** | **RS** | Se gestionan solo en RS (no se exponen datos de quienes no fueron seleccionados) |
| **Resultado de un concurso** (persona seleccionada, nómina de elegibles) | **RS** | RS → TH por **aviso automático (webhook)** y por consulta `GET /seleccionados` |
| **Ingreso de la persona** (nombramiento, número de empleado) | **TH** | TH → RS con `POST /seleccionados/{concurso}/ingreso` |

**Flujo completo:**

```
TH                                             RS (Reclutamiento)
 │  1. PUT /unidades, PUT /plazas  ─────────────▶ catálogo actualizado
 │                                               2. Talento Humano crea el concurso, recibe
 │                                                  postulaciones, evalúa y CIERRA el concurso
 │ ◀──────────── 3. webhook «concurso.adjudicado» (firmado)
 │  4. GET /seleccionados/{concurso} ───────────▶ (si hace falta el detalle o no llegó el aviso)
 │  5. GET /documentos/{id}/archivo ────────────▶ títulos, cédula, licencia escaneados
 │  6. Crea el expediente y el nombramiento en TH
 │  7. POST /seleccionados/{concurso}/ingreso ──▶ RS marca la plaza como Ocupada
```

---

## 2. Conexión

### 2.1 Dirección base

| Ambiente | URL base |
|---|---|
| Producción | `https://reclutamiento.crinnovasoft.com/api/integracion/v1` |
| Demo (datos ficticios, para probar) | `https://reclutamiento.crinnovasoft.com/demo/api/integracion/v1` |
| Instalación local (misma red) | `http://<servidor>:8081/api/integracion/v1` |

Producción y demo son bases de datos **separadas** y cada una tiene su propia llave. **Desarrolle y pruebe contra la demo.** La API **no** está disponible en el dominio público del portal (`portal.crinnovasoft.com`).

### 2.2 Autenticación

Cada solicitud lleva la llave de integración en un encabezado:

```http
Authorization: Bearer <INTEGRACION_LLAVE>
```

- La llave la genera el administrador de RS (mínimo 32 caracteres) y se entrega a TH **por un canal seguro**, nunca por correo ni chat.
- Guárdela en TH como secreto de configuración (variable de entorno o almacén de secretos), **nunca en el código ni en el navegador**. La API es solo de servidor a servidor.
- Llave ausente o incorrecta → `401`. API apagada en RS → `503`.

**Si el dominio usa Cloudflare Access:** pida al administrador un *Service Token* de Cloudflare Access para TH y agregue además estos encabezados:

```http
CF-Access-Client-Id: <id del service token>
CF-Access-Client-Secret: <secreto del service token>
```

### 2.3 Convenciones

| Tema | Regla |
|---|---|
| Formato | JSON UTF-8 (`Content-Type: application/json`) |
| Fechas | `AAAA-MM-DD` para fechas; ISO 8601 con zona para fechas y horas (`2026-12-19T21:37:00.000Z`) |
| Montos | La banda salarial es **texto** tal como se muestra (por ejemplo, `₡1 185 000 – ₡1 520 000`) |
| Códigos | `codigo` de unidad y plaza: letras, números, `.`, `_`, `-`; máximo 40 caracteres. Use **los mismos códigos que TH** |
| Tamaño | Máximo **1 MB** por solicitud; máximo **2000** elementos por `PUT` |
| Límite | **600 solicitudes por minuto** → `429` si se supera |
| Errores | Siempre `{ "error": "mensaje", "detalle": [...] }` con el código HTTP correspondiente |
| Bitácora | Toda llamada de TH queda registrada en RS (Visor de eventos, tipo «Integración») |

| Código | Significado |
|---|---|
| `200` | Correcto |
| `400` | Datos mal formados o faltantes |
| `401` | Llave inválida |
| `404` | El recurso no existe o no está disponible para integración |
| `409` | Conflicto de estado (por ejemplo, registrar un ingreso en un concurso desierto) |
| `422` | Validación: hay elementos inválidos y **no se guardó nada** |
| `429` | Demasiadas solicitudes: reintente después de un minuto |
| `500` / `502` / `503` | Error de RS: reintente con espera progresiva |

---

## 3. Operaciones

### 3.1 Verificar la conexión

`GET /estado`

```json
{ "ok": true, "api": "reclutamiento-integracion", "version": 1, "ambiente": "produccion", "hora": "2026-12-20T03:43:52.901Z" }
```

Úselo como prueba de salud. Confirme que `ambiente` es el esperado antes de sincronizar.

### 3.2 Unidades

**Leer:** `GET /unidades`

```json
{ "unidades": [ { "codigo": "UTI", "nombre": "Unidad de Tecnologías de Información" } ] }
```

**Crear o actualizar (TH → RS):** `PUT /unidades`

```json
{ "unidades": [
  { "codigo": "UFIN", "nombre": "Unidad Financiera" },
  { "codigo": "UTI",  "nombre": "Unidad de Tecnologías de Información" }
] }
```

Respuesta:

```json
{ "ok": true, "creados": 1, "actualizados": 1, "rechazados": [] }
```

- Es un *upsert* por `codigo`: crea las nuevas y actualiza el nombre de las existentes. **No borra** unidades que no vengan en la lista.
- Envíe siempre las unidades **antes** que las plazas.

### 3.3 Plazas

**Leer:** `GET /plazas`

```json
{ "plazas": [ {
  "codigo": "CRI-0112", "cargo": "Profesional en Desarrollo de Software", "clase": "Profesional 2",
  "unidad": "UTI", "estado": "Vacante", "ocupante": "", "jornada": "Tiempo completo",
  "bandaSalarial": "₡1 185 000 – ₡1 520 000", "vence": null
} ] }
```

**Crear o actualizar (TH → RS):** `PUT /plazas`

```json
{ "plazas": [ {
  "codigo": "P-900",
  "cargo": "Analista Financiero",
  "clase": "Profesional 2",
  "unidad": "UFIN",
  "estado": "Vacante",
  "ocupante": "",
  "jornada": "Tiempo completo",
  "bandaSalarial": "₡1 000 000 – ₡1 300 000",
  "vence": null
} ] }
```

| Campo | Obligatorio | Notas |
|---|---|---|
| `codigo` | Sí | Código de la plaza en TH |
| `cargo` | Sí | Nombre del puesto (se publica en el portal) |
| `clase` | Sí | Clase de puesto |
| `unidad` | Sí | Debe existir (envíela antes con `PUT /unidades`) |
| `estado` | Sí | Uno de: `Vacante`, `Ocupada`, `Vacante temporal`, `Temporalmente ocupada`, `Especial` |
| `ocupante` | No | Nombre de quien la ocupa; vacío si está vacante |
| `jornada` | No | Por ejemplo `Tiempo completo`, `Medio tiempo` |
| `bandaSalarial` | No | Texto; se muestra a las personas candidatas |
| `vence` | No | `AAAA-MM-DD`, para plazas temporales o interinatos |

**Validación «todo o nada»:** si un elemento es inválido, la respuesta es `422` y **no se guarda ninguno**:

```json
{ "error": "Hay elementos inválidos; no se guardó nada.",
  "detalle": [ { "indice": 1, "codigo": "P-901", "error": "la unidad «NOEXISTE» no existe; envíela antes con PUT /unidades" } ] }
```

Si prefiere guardar los válidos y recibir la lista de rechazados, agregue `"todoONada": false` al cuerpo.

> Solo las plazas en estado `Vacante` o `Vacante temporal` pueden someterse a concurso en RS. Mantenga el estado al día: es lo que define qué puede concursarse.

### 3.4 Concursos (solo lectura)

`GET /concursos` · filtro opcional `?estado=Recepción abierta | En selección | Cerrado`

```json
{ "concursos": [ {
  "id": "RS-2026-014", "plaza": "CRI-0112", "cargo": "Profesional en Desarrollo de Software", "unidad": "UTI",
  "tipo": "Externo", "estado": "Cerrado", "abre": "2026-11-05", "cierra": "2026-12-03",
  "resultado": "adjudicado", "postulaciones": 10
} ] }
```

Sirve para mostrar en TH el avance de los procesos. No incluye datos de personas.

### 3.5 Resultados de concursos (personas seleccionadas)

**Lista:** `GET /seleccionados?desde=AAAA-MM-DD&pendientes=true`

- `desde`: concursos cerrados a partir de esa fecha (opcional).
- `pendientes=true`: solo los que TH **todavía no** confirmó con `POST …/ingreso`. **Esta es la consulta recomendada para el respaldo periódico.**
- Devuelve hasta 200 resultados, del más antiguo al más reciente.

**Uno:** `GET /seleccionados/{concurso}` → `404` si el concurso no existe o no está cerrado.

```json
{
  "concurso": "RS-2026-014",
  "tipoConcurso": "Externo",
  "resultado": "adjudicado",
  "fechaCierre": "2026-12-20T03:44:08.512Z",
  "cerradoPor": "Andrea Solís (admin@demo)",
  "motivo": null,
  "plaza": {
    "codigo": "CRI-0112", "cargo": "Profesional en Desarrollo de Software", "clase": "Profesional 2",
    "unidad": "UTI", "unidadNombre": "Unidad de Tecnologías de Información",
    "jornada": "Tiempo completo", "bandaSalarial": "₡1 185 000 – ₡1 520 000"
  },
  "persona": {
    "idCandidato": "C-1067",
    "nombre": "Felipe Acuña Salazar",
    "identificacion": "1-1234-0567",
    "correo": "felipe@correo.cr",
    "telefono": "8888-0000",
    "provincia": "San José",
    "profesion": "Licenciado en Economía",
    "gradoAcademico": "Licenciatura",
    "documentos": [
      { "id": "C-1067-D1", "tipo": "titulo", "titulo": "Licenciatura en Economía", "grado": "Licenciatura",
        "emisor": "Universidad de Costa Rica", "fecha": "2020-12-22", "verificado": "verificado",
        "tieneArchivo": true, "urlArchivo": "/api/integracion/v1/documentos/C-1067-D1/archivo" },
      { "id": "C-1067-D2", "tipo": "experiencia", "puesto": "Analista", "emisor": "Banco Ejemplo",
        "desde": "2021-02-01", "hasta": null, "tieneArchivo": false }
    ]
  },
  "puntaje": 80,
  "nominaElegibles": [
    { "posicion": 1, "idCandidato": "C-1067", "nombre": "Felipe Acuña Salazar", "puntaje": 80 },
    { "posicion": 2, "idCandidato": "C-1045", "nombre": "María Rojas Vega", "puntaje": 74 }
  ],
  "ingreso": null
}
```

**Cómo leerlo:**

| Campo | Significado |
|---|---|
| `resultado` | `adjudicado` (hay persona seleccionada) o `desierto` (`persona` es `null` y `motivo` explica por qué) |
| `persona.idCandidato` | Identificador estable de la persona en RS. Guárdelo en TH para referencias futuras |
| `persona.identificacion` | Número de cédula declarado; la cédula escaneada viene en `documentos` con `tipo: "identificacion"` |
| `documentos[].tipo` | `identificacion`, `titulo`, `experiencia`, `colegiatura`, `licencia`, `curso`, `curriculum` |
| `documentos[].verificado` | `verificado` (la IA confirmó nombre y contenido), `pendiente` (falta verificación humana) o ausente |
| `puntaje` | Ajuste de la persona según los criterios del concurso (0–100) |
| `nominaElegibles` | Todas las personas elegibles en orden de puntaje (la seleccionada incluida). Sirve como **lista de sustitución** si la seleccionada no acepta |
| `ingreso` | `null` hasta que TH lo confirme; después, lo que TH registró |

> Los campos sin valor se omiten en `documentos`. Programe TH para tolerar campos ausentes y **campos nuevos** que se agreguen en el futuro.

### 3.6 Descargar un documento escaneado

`GET /documentos/{id}/archivo` → el archivo (PDF, PNG o JPG) con su `Content-Type`.

- Solo se pueden descargar documentos de **personas seleccionadas en concursos cerrados**. Cualquier otro → `404`.
- Cada descarga queda registrada en RS como acceso a datos personales.
- Use la `urlArchivo` relativa que viene en la respuesta, anteponiendo el dominio (y `/demo` en la demo).

### 3.7 Confirmar el ingreso (TH → RS)

`POST /seleccionados/{concurso}/ingreso`

```json
{ "estado": "nombrado", "fechaIngreso": "2027-01-04", "numeroEmpleado": "E-2045", "observacion": "Nombramiento en propiedad" }
```

| `estado` | Cuándo | Efecto en RS |
|---|---|---|
| `nombrado` | La persona fue nombrada. `fechaIngreso` es **obligatoria** | La plaza pasa a **Ocupada** con el nombre de la persona |
| `renuncio` | La persona no aceptó o renunció antes de ingresar | Se registra; la plaza no cambia |
| `no_se_presento` | No se presentó a tomar posesión | Se registra; la plaza no cambia |

Respuesta:

```json
{ "ok": true, "ingreso": { "estado": "nombrado", "fechaIngreso": "2027-01-04", "numeroEmpleado": "E-2045", "observacion": "Nombramiento en propiedad", "registrado": "2026-12-20T03:44:11.891Z" } }
```

- Se puede volver a enviar para corregir: el último envío reemplaza al anterior (operación **idempotente**).
- Concurso desierto → `409`.
- Después de confirmarlo, el concurso deja de aparecer en `GET /seleccionados?pendientes=true`.
- **Recomendación:** después de `nombrado`, envíe también la plaza actualizada con `PUT /plazas`, para que ambos sistemas coincidan.

---

## 4. Avisos automáticos (webhooks)

Cuando Talento Humano **cierra un concurso** en RS, RS envía de inmediato un `POST` a la dirección configurada para TH.

### 4.1 Eventos

| Evento | Cuándo |
|---|---|
| `concurso.adjudicado` | Se cerró el concurso con una persona seleccionada |
| `concurso.desierto` | Se cerró el concurso sin persona seleccionada |

### 4.2 Solicitud que recibe TH

```http
POST <INTEGRACION_WEBHOOK_URL>
Content-Type: application/json
X-Reclutamiento-Evento: concurso.adjudicado
X-Reclutamiento-Id: concurso-RS-2026-014-adjudicado
X-Reclutamiento-Fecha: 1797737048
X-Reclutamiento-Firma: sha256=6f1c…e9a2
```

```json
{
  "id": "concurso-RS-2026-014-adjudicado",
  "evento": "concurso.adjudicado",
  "ocurrido": "2026-12-20T03:44:08.512Z",
  "ambiente": "produccion",
  "datos": { "…": "exactamente el mismo objeto de GET /seleccionados/{concurso} (sección 3.5)" }
}
```

### 4.3 Qué debe hacer TH al recibirlo

1. **Verificar la firma** (abajo). Si no coincide → responder `401` y descartar.
2. **Rechazar avisos viejos:** si `X-Reclutamiento-Fecha` difiere más de 5 minutos de la hora actual, descartarlo.
3. **Evitar duplicados:** guardar el `id`. Si ya se procesó, responder `200` sin repetir nada.
4. **Responder `200` rápido** (en menos de 15 segundos) y procesar después, en segundo plano.

### 4.4 Verificación de la firma

`firma = "sha256=" + HMAC_SHA256(INTEGRACION_WEBHOOK_SECRETO, X-Reclutamiento-Fecha + "." + cuerpo_crudo)` en hexadecimal.

Calcúlela sobre el **cuerpo exacto recibido** (los bytes originales), antes de interpretar el JSON.

**C# (.NET):**

```csharp
using System.Security.Cryptography;
using System.Text;

static bool FirmaValida(string secreto, string fecha, string cuerpoCrudo, string firmaRecibida)
{
    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secreto));
    var calculada = "sha256=" + Convert.ToHexString(
        hmac.ComputeHash(Encoding.UTF8.GetBytes(fecha + "." + cuerpoCrudo))).ToLowerInvariant();
    return CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(calculada), Encoding.UTF8.GetBytes(firmaRecibida ?? ""));
}
```

**Node.js:**

```js
const crypto = require('crypto');
function firmaValida(secreto, fecha, cuerpoCrudo, firmaRecibida) {
  const calc = 'sha256=' + crypto.createHmac('sha256', secreto).update(fecha + '.' + cuerpoCrudo).digest('hex');
  const a = Buffer.from(calc), b = Buffer.from(String(firmaRecibida || ''));
  return a.length === b.length && crypto.timingSafeEqual(a, b);
}
```

### 4.5 Reintentos y respaldo

- Si TH no responde con `2xx`, RS reintenta a **1, 5 y 30 minutos**. Si los cuatro intentos fallan, queda registrado en la bitácora de RS.
- Los avisos pueden perderse (por ejemplo, si RS se reinicia durante los reintentos). Por eso **TH debe consultar periódicamente** `GET /seleccionados?pendientes=true` (recomendado: cada hora). El webhook da rapidez; la consulta da seguridad.

---

## 5. Recetas para implementar en TH

### 5.1 Sincronización inicial (una sola vez)

1. `GET /estado` → confirmar el ambiente.
2. `GET /unidades` y `GET /plazas` → comparar con TH y **mapear códigos** si RS ya tiene datos con otros códigos (las plazas iniciales de RS pueden tener códigos de prueba: acuerde con el administrador de RS cuáles se conservan).
3. `PUT /unidades` con todas las unidades de TH.
4. `PUT /plazas` con todas las plazas de TH (en lotes de hasta 2000).

### 5.2 Mantener los catálogos al día

- Cada vez que en TH se crea o cambia una unidad o una plaza (estado, ocupante, banda, cargo), envíe esa unidad o plaza con `PUT`.
- Además, una sincronización completa nocturna como red de seguridad.

### 5.3 Del resultado al nombramiento

```
Al recibir «concurso.adjudicado» (o al encontrarlo en /seleccionados?pendientes=true):
  1. Buscar a la persona en TH por persona.identificacion.
     - Si existe (colaborador actual o anterior): vincularla con persona.idCandidato.
     - Si no existe: crear el expediente con nombre, identificación, correo, teléfono y provincia.
  2. Descargar los documentos con tieneArchivo = true y adjuntarlos al expediente.
  3. Iniciar en TH el trámite de nombramiento para plaza.codigo.
  4. Cuando la persona ingrese (o no):
       POST /seleccionados/{concurso}/ingreso con nombrado | renuncio | no_se_presento.
  5. Si renunció o no se presentó: usar nominaElegibles (posición siguiente) según la normativa,
     o abrir un concurso nuevo en RS.
```

### 5.4 Concurso desierto

Al recibir `concurso.desierto`: registrar el `motivo` en TH y mantener la plaza vacante. No hay ingreso que confirmar.

---

## 6. Seguridad y datos personales (Ley 8968)

- La API solo entrega datos de **personas seleccionadas** en concursos cerrados. Los datos de quienes no fueron seleccionados **nunca salen** de RS.
- Use los datos recibidos únicamente para el nombramiento y el expediente laboral.
- Almacene la llave de integración y el secreto del webhook como secretos. Si se filtran, pida al administrador de RS que los cambie de inmediato.
- Use siempre **HTTPS** en producción, tanto para llamar a RS como para recibir el webhook.
- Cada llamada y cada descarga de documentos queda registrada en RS con fecha, hora y dirección de origen.

---

## 7. Configuración en RS (para el administrador de Reclutamiento)

En el archivo `.env` de la instalación de RS (no en el código):

```env
# Llave que usará TH para llamar a la API (mínimo 32 caracteres). Vacía = API apagada.
INTEGRACION_LLAVE=
# Dirección HTTPS de TH donde recibe los avisos, y secreto para firmarlos (opcionales)
INTEGRACION_WEBHOOK_URL=https://talentohumano.crinnovasoft.com/api/webhooks/reclutamiento
INTEGRACION_WEBHOOK_SECRETO=
```

Genere cada valor con un generador criptográfico (en PowerShell, con el sistema funcionando), ejecutando el comando una vez por valor:

```powershell
docker exec reclutamiento-api node -e "console.log(require('crypto').randomBytes(32).toString('base64url'))"
```

Copie el resultado al `.env`. Entregue a TH la llave y el secreto del webhook por un canal seguro.

Después ejecute `actualizar-reclutamiento.bat` (o `docker compose up -d api api-demo`) para aplicar los cambios. La demo usa las mismas variables: si quiere llaves distintas para la demo, dígaselo al desarrollador.

---

## 8. Lista de verificación de la integración

- [ ] TH obtiene `200` en `GET /estado` de la **demo**, con la llave de la demo.
- [ ] Una llave incorrecta devuelve `401`.
- [ ] `PUT /unidades` y `PUT /plazas` con datos reales de TH en la demo; los cambios se ven en RS (Plazas).
- [ ] Un `PUT /plazas` con una unidad inexistente devuelve `422` y no guarda nada.
- [ ] En la demo, cerrar un concurso (pestaña **Cierre**) dispara el webhook y TH valida la firma.
- [ ] Repetir el mismo webhook no duplica el expediente en TH.
- [ ] TH descarga un documento de la persona seleccionada.
- [ ] `POST …/ingreso` con `nombrado` deja la plaza **Ocupada** en RS.
- [ ] La consulta horaria de `GET /seleccionados?pendientes=true` funciona aunque el webhook esté apagado.
- [ ] Mismas pruebas en producción, con las llaves de producción, antes de activar el flujo real.

---

## 9. Preguntas frecuentes

**¿TH puede crear concursos o mover postulaciones por la API?** No en la versión 1. Los concursos se gestionan en RS por el personal de Talento Humano.

**¿Qué pasa si una plaza tiene un concurso abierto y TH la marca como Ocupada?** RS acepta el cambio; el concurso sigue su curso. Coordine para no ocupar plazas en concurso.

**¿Cómo sé qué cambió en el contrato?** Los cambios compatibles (campos nuevos) se agregan a la versión 1 sin aviso; programe TH para tolerarlos. Un cambio incompatible usaría una ruta nueva (`/v2`) y la versión 1 seguiría funcionando durante la transición.

**¿Dónde veo si TH está llamando bien?** En RS, **Control → Visor de eventos**, tipo «Integración».
