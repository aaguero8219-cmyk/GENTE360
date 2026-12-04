# Incremento 14 — Firma digital vía RÚBRICA · Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Integrar GENTE360 a RÚBRICA como sistema integrado y firmar con tarjeta las constancias oficiales (RH) y las resoluciones de acciones de personal (la cadena de aprobadores en secuencia), guardando el PDF firmado en el expediente.

**Architecture:** Una tubería de firma reutilizable (cliente RÚBRICA + entidad `SolicitudFirma` + endpoint de callback con HMAC) sobre la que se montan dos flujos (constancia oficial y resolución de acción). El PDF firmado llega por callback y se guarda como `Documento` vía `IAlmacenObjetos`. Verificación pública = RÚBRICA.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL (RLS), QuestPDF 2026.8.0, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-03-gente360-inc14-firma-digital-rubrica-design.md` (léelo; las §12 son decisiones firmes).

## Global Constraints

- **Migraciones**, nunca `EnsureCreated`. Toda tabla nueva con `institucion_id`: RLS doble barrera —
  política `aislamiento_institucion ON <tabla> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` **y** filtro explícito `InstitucionId == inst`
  en cada consulta; AK compuesta `(Id, InstitucionId)`; FKs compuestas (principalColumns `[id, institucion_id]`, Restrict); FK a `institucion` = Cascade.
- **Encoding**: en `.cs`/`.ts`/`.js` NUNCA tildes/ñ literales → `\uXXXX`. Verificar el blob commiteado:
  `git show HEAD:<path> | grep -nP "[^\x00-\x7F]"` **y** `... | grep -nP "u00c3|u00e2"` (ambos vacíos).
  `.md`/`.json`/SQL con tildes reales; `.html` con entidades HTML salvo dentro de `{{ }}`.
- **Enum→string** en EF: `.HasConversion<string>().HasMaxLength(...)`. Listas/snapshots en `jsonb`.
- **Reloj**: `IReloj.HoyCR()` para fechas; `TimeProvider` para instantes. Nunca `DateTime.Now`.
- **Secretos fuera del repo**: `Rubrica:ClaveApi` y `Rubrica:SecretoAvisos` en user-secrets/env;
  `appsettings.json` solo placeholders y `Rubrica:Habilitado=false`.
- **Frontend**: standalone + signals (zoneless, OnPush); JWT `g360_token`; `Autorizacion.tienePermiso`;
  rutas bajo Shell con `permisoGuard` salvo la de retorno de firma (fuera de Shell). `ApiService` tiene
  `descargar(ruta, archivo)`.
- **Apagado por defecto**: con `Rubrica:Habilitado=false`, los endpoints de firma responden 503 y los
  flujos previos (constancia simple con QR del Inc 13, aprobación de acciones) siguen intactos.

## Review Focus

- **HMAC sobre los bytes crudos del `resumen`** (T4): si el callback re-serializa el JSON antes de
  calcular el HMAC, firma distinto y rechaza entregas válidas; debe guardar y firmar los bytes recibidos.
- **Evento repetido** (T4): RÚBRICA reintenta hasta 24h; un segundo callback con el mismo `eventoId`
  debe responder 200 sin re-crear el `Documento` ni re-ejecutar el cierre.
- **Institución del callback** (T4): resolver `inst` de `referenciaExterna` tras el HMAC y fijar el
  contexto antes de leer; una fila escrita en otra institución es una fuga.
- **Acción firmada pero nombramiento no aplicable** (T9): conflicto al aplicar → `FirmadaPendienteAplicar`
  con la resolución firmada guardada y camino de remediación; nunca 500 ni estado colgado.
- **RÚBRICA responde 400 al crear el paquete** (T6/T8): el emitir/proponer falla en firme y NO cambia de
  estado (no se confía solo en la baranda local de cédula).
- **SoD**: el proponente de una acción no puede ser firmante de su propia resolución (T8).

## File Structure

- `Gente360.Dominio/Firma/`: `SolicitudFirma`, `EnumsFirma` (`TipoFirma`, `EstadoFirma`),
  `ISolicitudFirmaRepositorio`, `IClienteRubrica` + DTOs (`DatosPaquete`, `PaqueteCreado`, `EstadoPaqueteRubrica`), `ICierreFirma` (seam por tipo), `RubricaOpciones`.
- `Gente360.Infraestructura/Firma/`: `ClienteRubrica` (HttpClient), `SolicitudFirmaRepositorio`,
  migración `*_Firma`.
- `Gente360.Api/Endpoints/`: `RubricaCallbackEndpoints` (callback), `ConstanciasOficialesEndpoints`,
  `MisConstanciasOficialesEndpoints`. Acciones: se modifica `AccionesPersonalEndpoints`.
- `Gente360.Dominio/Constancias/`: `SolicitudConstanciaOficial`, enums, repo iface. Generador: variante
  sin QR en `GeneradorConstanciaPdf`.
- `Gente360.Dominio/Expediente/AccionesPersonal/`: estados nuevos; `IGeneradorResolucionAccionPdf`.
  `Gente360.Infraestructura/.../GeneradorResolucionAccionPdf.cs`.
- `Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (+4 tipos); `GeneradorEventos`.
- Frontend `features/firma/` (retorno), `features/constancias/` (oficiales), `features/acciones-personal/` (firma).

---

### Task 1: RubricaOpciones + IClienteRubrica

**Files:**
- Create: `Gente360.Dominio/Firma/RubricaOpciones.cs`, `IClienteRubrica.cs` (+ DTOs `DatosPaquete(string Titulo, string ReferenciaExterna, IReadOnlyList<string> Firmantes, string UrlRetorno, DateOnly? FechaLimite, PosicionSello? Posicion)`, `PaqueteCreado(string Codigo, string UrlFirma)`, `EstadoPaqueteRubrica(string Estado, IReadOnlyList<DocEstado> Documentos)`).
- Create: `Gente360.Infraestructura/Firma/ClienteRubrica.cs`.
- Create test: `Gente360.Pruebas/Unidad/ClienteRubricaTests.cs` (con `HttpMessageHandler` falso).

**Interfaces:**
- Produces: `IClienteRubrica` con
  `Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)`,
  `Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct)`,
  `Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct)`,
  `Task CancelarAsync(string codigo, CancellationToken ct)`.
  `RubricaOpciones { bool Habilitado; string BaseUrl; string ClaveApi; string SecretoAvisos; string UrlRetornoBase; string CodigoSistema; }` (sección `Rubrica`).
- Consumes: nada.

- [ ] **Step 1:** Test: `CrearPaqueteAsync` arma `multipart/form-data` con parte `archivos` (el PDF) y parte `datos` (JSON con `referenciaExterna`, `firmantes`, `urlRetorno`), pone la clave de API en la cabecera que exige RÚBRICA, y parsea `{codigo, urlFirma}` de una respuesta 201. Usar un `HttpMessageHandler` que capture la petición y devuelva un 201 fijo.
- [ ] **Step 2:** Test: `ObtenerEstadoAsync` hace `GET /api/integracion/paquetes/{codigo}` y mapea estado + documentos; `CancelarAsync` hace el `POST .../cancelar`; `DescargarDocumentoAsync` baja los bytes de `.../documentos/{orden}`.
- [ ] **Step 3:** Correr los tests → fallan (clase inexistente).
- [ ] **Step 4:** Implementar `RubricaOpciones`, `IClienteRubrica` + DTOs, y `ClienteRubrica` (typed `HttpClient`, `AllowAutoRedirect=false`, base `BaseUrl`, cabecera de clave de API según `ClaveDeApi` de RÚBRICA). Registrar en DI **solo si `Habilitado`**. Leer de RÚBRICA `Features/Integracion/ClaveDeApi.cs` para el nombre/el esquema exacto de la cabecera.
- [ ] **Step 5:** Correr los tests → pasan. **Commit.**

---

### Task 2: Catálogo de notificaciones (4 tipos) + plantillas

**Files:**
- Modify: `Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs`.
- Modify: el generador de eventos/plantillas (buscar `GeneradorEventos`) — armar asunto/cuerpo y
  deep-link de cada tipo nuevo.
- Modify test: `Gente360.Pruebas/Unidad/CatalogoTiposNotificacionTests.cs` (conteo 12 → 16).

**Interfaces:**
- Produces: tipos `constancia_oficial_solicitada` (→ `RolConPermiso("constancias","emitir")`, correo),
  `constancia_oficial_firmada` (→ `PersonaDeLaEntidad`, correo),
  `accion_personal_para_firma` (→ los aprobadores de la cadena, correo),
  `firma_no_completada` (→ solicitante/RH, correo). Deep-links: `/mis-constancias`, `/constancias/oficiales/bandeja`, `/acciones-personal/{id}`.

- [ ] **Step 1:** Test: `CatalogoTiposNotificacion.Todos` cubre los 16 tipos sin duplicados, cada uno con destino; los 4 nuevos existen con el destino indicado.
- [ ] **Step 2:** Correr → falla (espera 12).
- [ ] **Step 3:** Agregar los 4 `EspecTipo` nuevos. Para `accion_personal_para_firma` el destino es una regla que resuelve a los aprobadores de la cadena del tipo de aprobación (si no hay una regla que calce, agregar `ReglaDestino.AprobadoresDeLaCadena`; documentarlo). Armar las plantillas y deep-links en `GeneradorEventos`.
- [ ] **Step 4:** Correr los tests del catálogo + los de generación de eventos → pasan. **Commit.**

---

### Task 3: SolicitudFirma — entidad, migración (RLS) y repositorio

**Files:**
- Create: `Gente360.Dominio/Firma/{SolicitudFirma.cs, EnumsFirma.cs, ISolicitudFirmaRepositorio.cs}`.
- Create: `Gente360.Infraestructura/Firma/SolicitudFirmaRepositorio.cs`; migración `*_Firma`.
- Modify: `Gente360DbContext` (DbSet + configuración).
- Create test: `Gente360.Pruebas/Integracion/SolicitudFirmaTests.cs`.

**Interfaces:**
- Produces: `SolicitudFirma { long Id; long InstitucionId; TipoFirma Tipo; string ReferenciaExterna; string? CodigoRubrica; EstadoFirma Estado; string FirmantesJson; string EntidadTipo; long EntidadId; long? DocumentoFirmadoId; Guid? EventoId; DateTimeOffset FechaCreacion; DateTimeOffset? FechaCierre; }`.
  `TipoFirma { ConstanciaOficial, ResolucionAccion }`; `EstadoFirma { Enviada, Firmada, NoCompletada, Cancelada }`.
  `ISolicitudFirmaRepositorio`: `CrearEnviadaAsync`, `PorReferenciaAsync(inst, referencia)`, `MarcarFirmadaAsync(inst, id, documentoId, eventoId)`, `MarcarNoCompletadaAsync(inst, id, eventoId)`, `MarcarCanceladaAsync`.

- [ ] **Step 1:** Test: RLS por sí sola impide ver filas de otra institución; el índice único `(InstitucionId, ReferenciaExterna)` rechaza la referencia repetida; las transiciones de estado persisten + escriben bitácora en la misma transacción.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar entidad + enums; migración con la tabla, RLS doble barrera, AK `(Id, InstitucionId)`, FK a institución Cascade, índice único filtrado `(InstitucionId, ReferenciaExterna)`, `GRANT SELECT,INSERT,UPDATE`. Repositorio con bitácora.
- [ ] **Step 4:** Correr → pasan. **Commit.**

---

### Task 4: Callback `/integracion/rubrica/entrega` + almacenamiento del firmado + seam `ICierreFirma`

**Files:**
- Create: `Gente360.Api/Endpoints/RubricaCallbackEndpoints.cs`.
- Create: `Gente360.Dominio/Firma/ICierreFirma.cs` (seam por tipo) + registro.
- Create: helper de almacenamiento de `Documento` firmado (vía `IAlmacenObjetos` + `IDocumentoRepositorio`).
- Modify: migración/seed de **tipos documentales** `constancia-firmada` y `resolucion-accion-firmada` (idempotente, por institución).
- Create test: `Gente360.Pruebas/Integracion/RubricaCallbackTests.cs`.

**Interfaces:**
- Consumes: `ISolicitudFirmaRepositorio` (T3), `IClienteRubrica`/`RubricaOpciones` (T1), `IAlmacenObjetos`+`IDocumentoRepositorio`.
- Produces: `ICierreFirma { TipoFirma Tipo { get; } Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct); Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct); }` — implementado por T6 (constancia) y T9 (acción); el callback resuelve por `Tipo`.
  Const.: `RubricaCallback.CabeceraFirma = "X-Rubrica-Firma"`, `CabeceraEvento = "X-Rubrica-Evento"`.

- [ ] **Step 1:** Test: HMAC inválido → 401 sin tocar nada; `X-Rubrica-Evento` ≠ `resumen.eventoId` → 400; evento repetido (solicitud ya en estado terminal con ese `EventoId`) → 200 sin re-crear Documento ni re-cerrar.
- [ ] **Step 2:** Test: entrega `Completada` guarda cada `documento-{orden}` por `IAlmacenObjetos`, crea un `Documento` del tipo documental correcto con la huella del resumen verificada contra los bytes, marca la `SolicitudFirma` Firmada e invoca `ICierreFirma.CerrarCompletadaAsync`; la institución se fija desde `referenciaExterna` (una entrega de la institución A no escribe en B). Entrega no-Completada → `MarcarNoCompletadaAsync` + `CerrarNoCompletadaAsync`.
- [ ] **Step 3:** Correr → fallan.
- [ ] **Step 4:** Implementar el endpoint `AllowAnonymous` siguiendo §6.4 del spec (orden exacto: leer multipart conservando los **bytes crudos** del `resumen`; HMAC-SHA256 en tiempo constante con `SecretoAvisos` UTF-8; comparar evento; parsear `inst` de `referenciaExterna` y fijar `IContextoInstitucion` imperativamente; leer `SolicitudFirma`; idempotencia por `EventoId`; almacenar y cerrar; 2xx). Actor = sistema (`UsuarioId` nulo). Sembrar los tipos documentales. Registrar un `ICierreFirma` por tipo (en T4 un doble no-op para el test; T6 y T9 ponen los reales).
- [ ] **Step 5:** Correr → pasan. **Commit.**

---

### Task 5: SolicitudConstanciaOficial — entidad, migración, repositorio

**Files:**
- Create: `Gente360.Dominio/Constancias/{SolicitudConstanciaOficial.cs, EnumsConstanciaOficial.cs, ISolicitudConstanciaOficialRepositorio.cs}`.
- Create: `Gente360.Infraestructura/Constancias/SolicitudConstanciaOficialRepositorio.cs`; migración.
- Create test: `Gente360.Pruebas/Integracion/ConstanciaOficialRepoTests.cs`.

**Interfaces:**
- Produces: `SolicitudConstanciaOficial { Id; InstitucionId; PersonaId; TipoConstancia Tipo; EstadoConstanciaOficial Estado; long SolicitadaPor; long? EmitidaPor; long? SolicitudFirmaId; long? DocumentoFirmadoId; DateTimeOffset FechaSolicitud; DateTimeOffset? FechaFirma; string? MotivoRechazo; }` (reusa `TipoConstancia` del Inc 13).
  `EstadoConstanciaOficial { Solicitada, EnFirma, Firmada, Rechazada }`.
  Repo: `CrearSolicitadaAsync` (una pendiente por (persona,tipo) → excepción `ConstanciaOficialDuplicadaException`), `BandejaAsync`, `MisAsync(personaId)`, `MarcarEnFirmaAsync`, `MarcarFirmadaAsync`, `RechazarAsync`, `ObtenerAsync`.

- [ ] **Step 1:** Test: RLS aisla; una segunda solicitud pendiente del mismo (persona,tipo) choca (índice único filtrado `WHERE estado='Solicitada'`); transiciones + bitácora.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar entidad/enums/migración (RLS doble barrera, índice único filtrado de pendiente) + repositorio con bitácora.
- [ ] **Step 4:** Correr → pasan. **Commit.**

---

### Task 6: Constancia oficial — endpoints + PDF sin QR + crear paquete + cierre

**Files:**
- Create: `Gente360.Api/Endpoints/{MisConstanciasOficialesEndpoints.cs, ConstanciasOficialesEndpoints.cs}`.
- Modify: `GeneradorConstanciaPdf` (+ variante sin QR de GENTE360).
- Create: `Gente360.Infraestructura/Constancias/CierreConstanciaOficial.cs` (`ICierreFirma` para `ConstanciaOficial`).
- Create test: `Gente360.Pruebas/Integracion/ConstanciaOficialFlujoTests.cs` (con `IClienteRubrica` falso).

**Interfaces:**
- Consumes: T1 (`IClienteRubrica`), T3 (`ISolicitudFirmaRepositorio`), T5 (repo), T2 (notifs).
- Produces: `ICierreFirma` para `ConstanciaOficial`.

- [ ] **Step 1:** Test: `POST /me/constancias/oficiales {tipo}` crea Solicitada + notifica a RH; una segunda pendiente → 409. `GET /me/constancias/oficiales` lista las propias.
- [ ] **Step 2:** Test: `POST /constancias/oficiales/{id}/emitir` (permiso `constancias.emitir`) genera el PDF (variante sin QR), resuelve la cédula del RH actuante (`Usuario.PersonaId`→`Persona.NumeroIdentificacion`), llama a `CrearPaqueteAsync` (cliente falso) con esa cédula y una `urlRetorno` dentro de la base, crea `SolicitudFirma`, pasa a `EnFirma` y devuelve `urlFirma`. Si el cliente devuelve 400 → el endpoint falla en firme y la solicitud **queda en Solicitada** (no EnFirma). Si el RH no tiene `PersonaId`/cédula → 422 con mensaje. `rechazar` → Rechazada.
- [ ] **Step 3:** Test: `CierreConstanciaOficial.CerrarCompletadaAsync` liga el `Documento` firmado, pasa a Firmada y notifica al funcionario; `CerrarNoCompletadaAsync` deja un rastro y avisa.
- [ ] **Step 4:** Correr → fallan.
- [ ] **Step 5:** Implementar endpoints, variante de PDF sin QR, cierre, registro del `ICierreFirma`. `referenciaExterna = g360-{inst}-const-{solicitudId}-{intento}` (intento = nº de `SolicitudFirma` previas de esa solicitud + 1).
- [ ] **Step 6:** Correr → pasan. **Commit.**

---

### Task 7: Acción — estados nuevos + generador de PDF de resolución

**Files:**
- Modify: `Gente360.Dominio/Expediente/AccionesPersonal/Enums.cs` (`EstadoSolicitudAccion` += `EnFirma`, `FirmadaPendienteAplicar`).
- Create: `Gente360.Dominio/Expediente/AccionesPersonal/IGeneradorResolucionAccionPdf.cs`;
  `Gente360.Infraestructura/.../GeneradorResolucionAccionPdf.cs` (QuestPDF).
- Create test: `Gente360.Pruebas/Unidad/GeneradorResolucionAccionTests.cs`.

**Interfaces:**
- Produces: `IGeneradorResolucionAccionPdf.Generar(DatosResolucion datos) -> byte[]` con `DatosResolucion` plano (institución, número de acción, persona, puesto/clase/unidad destino, tipo de acción, fecha efectiva, vigencia, justificación, firmantes para el área de firmas).

- [ ] **Step 1:** Test: el PDF generado empieza con `%PDF`, y su texto contiene el número de acción, el nombre de la persona y el tipo de acción (extraer texto o verificar tamaño > 0 + cabecera; seguir el patrón de los tests del generador de constancias del Inc 13).
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Agregar los estados; implementar el generador (QuestPDF, encabezado institucional + área de firmas donde caen los sellos de RÚBRICA).
- [ ] **Step 4:** Correr → pasan. **Commit.**

---

### Task 8: Acción — flujo a firma por la cadena (propose) + retiro del aprobar por clic

**Files:**
- Modify: `Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs` y
  `Gente360.Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs`.
- Create test: `Gente360.Pruebas/Integracion/AccionFirmaFlujoTests.cs`.

**Interfaces:**
- Consumes: T1, T3, T7 (generador), T2 (notifs).
- Produces: acción en `EnFirma` con `SolicitudFirma` ligada; `rechazar` conservado.

- [ ] **Step 1:** Test: al proponer una acción, se genera la resolución y se crea un paquete RÚBRICA (cliente falso) con **los aprobadores de la cadena como firmantes en orden**; la acción queda `EnFirma`; se notifica `accion_personal_para_firma` a la cadena. **SoD**: si el proponente está en la cadena → la creación se rechaza (409). **Precondición**: si algún aprobador no tiene `PersonaId`/cédula → no se crea el paquete, la acción no entra en `EnFirma`, se avisa a RH con el detalle (422).
- [ ] **Step 2:** Test: con **`Rubrica:Habilitado=false` el flujo viejo de aprobación por clic sigue igual** (no se crea paquete, no se genera resolución; proponer/aprobar/rechazar como hoy). Solo con `Habilitado=true` se activa la firma por cadena. Es lo que cumple "apagado por defecto = flujos previos intactos".
- [ ] **Step 3:** Test: con la firma activa, el `aprobar` por clic deja de resolver (redirige a `urlFirma` / 409 "se firma en RÚBRICA"); `rechazar` (aprobador de la cadena o admin) cancela el paquete RÚBRICA y deja la acción `Rechazada` con motivo; el proponente no puede rechazar (SoD) salvo cancelación propia como hoy. El detalle expone la `urlFirma` y, bajo demanda, el avance vía `ObtenerEstadoAsync` (cliente falso) sin depender de callbacks por firmante.
- [ ] **Step 4:** Correr → fallan.
- [ ] **Step 5:** Implementar con el gate `Habilitado`. `referenciaExterna = g360-{inst}-accion-{id}-{intento}`. Reusar la cadena `PasoAprobacionTipo` (en `Orden`) para los firmantes. **Actualizar los tests existentes de acciones** que asumían aprobar-por-clic para que corran con `Habilitado=false` (comportamiento viejo) o se adapten al nuevo con `Habilitado=true`.
- [ ] **Step 6:** Correr → pasan. **Commit.**

---

### Task 9: Acción — cierre (Aprobada / FirmadaPendienteAplicar) + endpoint de aplicar

**Files:**
- Create: `Gente360.Infraestructura/AccionesPersonal/CierreResolucionAccion.cs` (`ICierreFirma` para `ResolucionAccion`).
- Modify: `AccionesPersonalEndpoints` (`POST /acciones-personal/{id}/aplicar`), repositorio.
- Create test: `Gente360.Pruebas/Integracion/AccionCierreTests.cs`.

**Interfaces:**
- Consumes: T4 (seam), T7 (estados), la lógica existente de aplicar nombramiento (`Finalizar`).
- Produces: `ICierreFirma` para `ResolucionAccion`.

- [ ] **Step 1:** Test: `CerrarCompletadaAsync` liga la resolución firmada como `Documento`, pone `ResueltoPor`/`FechaResolucion`, y aplica el nombramiento → acción `Aprobada` (con `NombramientoResultanteId`). Notifica `accion_personal_resuelta`.
- [ ] **Step 2:** Test: si aplicar el nombramiento choca (p.ej. `PlazaOcupadaAlAplicar`), la resolución firmada se guarda igual, la acción queda `FirmadaPendienteAplicar` con el conflicto registrado, y se avisa a RH; nunca 500. `POST /acciones-personal/{id}/aplicar` (RH, tras resolver el conflicto) re-aplica → `Aprobada`; si vuelve a chocar, se mantiene `FirmadaPendienteAplicar` con el nuevo motivo.
- [ ] **Step 3:** Test: `CerrarNoCompletadaAsync` deja la acción `Rechazada` con motivo "firma no completada" y permite re-proponer; `firma_no_completada` notifica.
- [ ] **Step 4:** Correr → fallan.
- [ ] **Step 5:** Implementar el cierre (extraer la aplicación del nombramiento de `Finalizar` a un servicio reutilizable si hace falta) + el endpoint de aplicar + registro del `ICierreFirma`.
- [ ] **Step 6:** Correr → pasan. **Commit.**

---

### Task 10: Frontend — constancia oficial + página de retorno de firma

**Files:**
- Create: `core/api/constancias-oficiales.api.ts`; `features/constancias/{mis-constancias-oficiales, bandeja-constancias-oficiales}`; `features/firma/retorno-firma.ts`.
- Modify: `app.routes.ts` (ruta `/firma/retorno` FUERA del Shell; rutas RH bajo Shell con `permisoGuard('constancias','emitir')`), `shell.ts` (nav), autoservicio del expediente (botón "solicitar constancia oficial").
- Create tests: `*.spec.ts` (Vitest).

- [ ] **Step 1:** Tests (Vitest): el funcionario solicita una constancia oficial y ve su estado; al "emitir", RH abre la `urlFirma` (ventana) y la fila pasa a EnFirma; la página de retorno muestra "firma en proceso". Señales, OnPush, sin `[(ngModel)]`.
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar api + componentes + rutas + nav. Acentos con `\uXXXX` en `.ts`.
- [ ] **Step 4:** Correr → pasan. **Commit.**

---

### Task 11: Frontend — acciones de personal con firma

**Files:**
- Modify: `core/api/*acciones*.api.ts`; los componentes de acciones de personal (detalle/seguimiento).
- Create tests: `*.spec.ts`.

- [ ] **Step 1:** Tests: el detalle de una acción `EnFirma` muestra "firmar en RÚBRICA" (abre `urlFirma`) y el avance de la cadena bajo demanda; el aprobar-por-clic ya no aparece; `rechazar` sigue; una acción `FirmadaPendienteAplicar` muestra el conflicto y el botón "aplicar" para RH.
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar. Acentos con `\uXXXX`.
- [ ] **Step 4:** Correr → pasan. **Commit.**

---

## Notas de ejecución
- **Modelo por tarea:** T1/T2/T10/T11 (mecánicas/front) → modelo barato-medio; T3/T5/T7 (esquema/generador) → medio; T4/T6/T8/T9 (callback/transaccional/flujo) → el más capaz. Revisión de rama completa → el más capaz.
- Tras cada tarea, **verificar el blob** de los archivos `.cs`/`.ts` tocados por el gotcha de encoding.
- Antes de recompilar, no hay `.exe` bloqueado (es GENTE360, no GRH); `dotnet test` del backend usa Testcontainers (Docker `gente360-pg`).
