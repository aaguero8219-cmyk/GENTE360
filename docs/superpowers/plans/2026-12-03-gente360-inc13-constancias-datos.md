# Incremento 13 — Autoservicio ampliado (constancias y actualización de datos) — plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dar al funcionario constancias (laboral/salarial/tiempo laborado) self-service con PDF
membretado, número oficial y QR + verificación pública; y un flujo de solicitud→aprobación de RH para
cambiar sus datos sensibles (identidad, emergencia, beneficiarios).

**Architecture:** Dos subsistemas sobre patrones ya existentes. **Constancias:** `ServicioConstancias`
resuelve los datos (nombramiento vigente, salario de plaza, antigüedad), un `GeneradorConstanciaPdf`
(QuestPDF + QRCoder) arma el PDF, se guarda en `IAlmacenObjetos` y se registra en dos tablas —
`constancia_emitida` (RLS) y `verificacion_constancia` (sin RLS, lectura pública por código).
**Datos:** entidad `SolicitudActualizacionDatos` con el patrón solicitud→bandeja→resolver de Permisos,
pero con aprobador **central** (permiso `actualizacion.aprobar` + población); al aprobar se aplican los
cambios a `persona` con bitácora antes/después.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL (RLS), QuestPDF (LicenseType.
Community) **[nuevo]**, QRCoder **[nuevo]**, xUnit + Testcontainers; Angular 22 standalone + signals,
Vitest (`ng test`).

**Spec:** `docs/superpowers/specs/2026-12-03-gente360-inc13-constancias-datos-design.md`

## Global Constraints

- **Encoding:** en `.cs`/`.ts`/`.js` **nunca** acentos/ñ literales — usar `\u00XX`; verificar sobre el
  **blob commiteado** (`git show HEAD:<ruta> | grep -nP "[^\x00-\x7F]"` debe salir vacío salvo el BOM de
  archivos de migración). En `.md`/`.json`/SQL van acentos reales; en HTML dentro de strings, entidades.
- **Multiinstitución doble barrera:** toda consulta de entidad tenant filtra `InstitucionId == inst`
  además de la RLS. AK compuesta `(id, institucion_id)` + FKs compuestas `HasPrincipalKey(new {Id,
  InstitucionId})`, `OnDelete Restrict`; FK a `institucion` = Cascade. **Excepción única:**
  `verificacion_constancia` **no** lleva RLS ni AK compuesta (ver T2).
- **Migraciones** (no `EnsureCreated`): RLS con `CREATE POLICY aislamiento_institucion ON {tabla} USING
  (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);`
  + `GRANT ... TO gente360_app;`. Permisos con `INSERT INTO permiso (recurso, accion) VALUES (...) ON
  CONFLICT (recurso, accion) DO NOTHING;` y su `Down` borra `rol_permiso` y `permiso`. Aplicar con
  `dotnet ef database update --project src/Gente360.Infraestructura --startup-project
  src/Gente360.Infraestructura` y la cadena **admin** (`ConnectionStrings:Gente360Admin`).
- **Reloj:** `IReloj.HoyCR()` para fecha de negocio; `TimeProvider` para marcas de tiempo. Nunca
  `DateTime.Now`.
- **Enums → string** en EF (`.HasConversion<string>().HasMaxLength(20)`); el JSON serializa enums como
  string (ya configurado globalmente).
- **Autorización:** `/me/*` usan `RequireAuthorization()` + patrón `Propia`/409 (sin permiso). Lo de RH
  usa `IAutorizacion.Puede(actor, recurso, accion)` + `AlcanceHelper`/`IAlcancePoblacion`. Separación de
  deberes: nadie resuelve/aprueba la propia solicitud.
- **Pruebas de no fuga:** cada tabla tenant nueva tiene su `*NoFugaTests` que prueba que un tenant no ve
  lo del otro.

## Review Focus

- **Fuga cross-tenant por `verificacion_constancia` (sin RLS):** el endpoint público lee por código entre
  instituciones **a propósito**, pero ningún endpoint autenticado debe exponer filas de otra institución;
  el registro público no debe contener salario, PDF ni snapshot. — Test en T3/T5: el payload público solo
  trae campos seguros; un código de otra institución se verifica igual (es su función) pero nunca filtra
  datos sensibles.
- **Enumeración de códigos en el endpoint público:** el `codigo` debe ser aleatorio de 128 bits y el
  endpoint ir rate-limited. — Test en T5: código inexistente → 404 sin distinguir "no existe" de "otra
  cosa"; el generador produce códigos de alta entropía.
- **Separación de deberes y estado en aprobación de datos:** nadie aprueba su propia solicitud; solo se
  resuelve desde `Solicitada`; aplicar es atómico con la bitácora. — Test en T8/T9.
- **Salario ausente en constancia salarial:** nombramiento vigente sin plaza/monto → 409 claro, no un PDF
  con "₡0" ni excepción. — Test en T4/T5.
- **"Una sola solicitud pendiente por persona":** segunda solicitud con una `Solicitada` abierta → 409; el
  índice parcial único lo respalda. — Test en T8.

---

## Task 1: Dominio de constancias

**Files:**
- Create: `backend/src/Gente360.Dominio/Constancias/ConstanciaEmitida.cs`,
  `VerificacionConstancia.cs`, `Enums.cs`, `DatosConstancia.cs`, `IConstanciaRepositorio.cs`,
  `IVerificacionConstanciaRepositorio.cs`, `IGeneradorConstanciaPdf.cs`, `IServicioConstancias.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/ConstanciaDominioTests.cs`

**Interfaces — Produces:**
- `enum TipoConstancia { Laboral, Salarial, TiempoLaborado }`,
  `enum EstadoConstancia { Vigente, Anulada }`.
- `class ConstanciaEmitida { long Id; long InstitucionId; long PersonaId; TipoConstancia Tipo;
  string Numero; string Codigo; string HuellaSha256; string ReferenciaObjeto; string
  ContenidoSnapshotJson; EstadoConstancia Estado; long EmitidoPor; DateTimeOffset FechaEmision;
  long? AnuladoPor; DateTimeOffset? FechaAnulacion; string? MotivoAnulacion; }`
- `class VerificacionConstancia { string Codigo; long InstitucionId; string InstitucionNombre;
  string PersonaNombre; TipoConstancia Tipo; DateOnly FechaEmision; string HuellaSha256; bool Vigente; }`
- `record DatosConstancia(...)` — modelo **plano** ya resuelto para el generador: institución (nombre),
  persona (nombre completo, tipo+número identificación), puesto/clase/jornada/condición/unidad,
  `FechaIngreso`, salario base (decimal?, solo salarial), antigüedad (años/meses, solo tiempo laborado),
  `Numero`, `Codigo`, `FechaEmision`, `UrlVerificacion`.
- `interface IGeneradorConstanciaPdf { byte[] Generar(DatosConstancia datos); }` (sin dependencia de
  QuestPDF en el dominio).
- `IConstanciaRepositorio`: `CrearAsync(ConstanciaEmitida c, VerificacionConstancia v, long actorId, ct)`
  (ambas tablas + número + bitácora en 1 tx), `ListarDePersonaAsync(inst, personaId, ct)`,
  `ObtenerAsync(inst, id, ct)`, `AnularAsync(ConstanciaEmitida c, long actorId, string motivo, ct)`.
- `IVerificacionConstanciaRepositorio`: `ObtenerPorCodigoAsync(string codigo, ct)` (sin institución).
- `IServicioConstancias`: `EmitirAsync(long inst, long personaId, TipoConstancia tipo, long actorId, ct)
  → (ConstanciaEmitida? c, IResult? error)` o un resultado tipado equivalente.

- [ ] **Step 1:** Escribir `ConstanciaDominioTests`: `TipoConstancia`/`EstadoConstancia` tienen los
  valores esperados; `ConstanciaEmitida`/`VerificacionConstancia` por defecto `Estado=Vigente` /
  `Vigente=true`; `DatosConstancia` es construible con los campos del spec §5.1.5. (Interfaces sin
  implementación: solo compilan.)
- [ ] **Step 2:** Correr el test → falla (tipos no existen).
- [ ] **Step 3:** Crear las entidades, enums, `DatosConstancia` y las interfaces (sin impl).
- [ ] **Step 4:** Correr el test → pasa. Verificar encoding del blob.
- [ ] **Step 5:** Commit `feat(inc13): dominio y contratos de constancias`.

## Task 2: Migración de constancias + config EF

**Files:**
- Create: migración `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Constancias.cs`
  (vía `dotnet ef migrations add`).
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`
  (método `ConfigurarConstancias` + llamarlo en `OnModelCreating`; `DbSet`s).
- Test: `backend/tests/Gente360.Pruebas/Integracion/ConstanciasEsquemaTests.cs`

**Interfaces — Consumes:** entidades de T1. **Produces:** tablas `constancia_emitida` (RLS),
`verificacion_constancia` (sin RLS), permiso `constancias.emitir`.

- [ ] **Step 1:** En `Gente360DbContext`: `ConfigurarConstancias(mb)` siguiendo el patrón de
  `ConfigurarNotificaciones` (columnas snake_case, `UseIdentityAlwaysColumn`, `Tipo`/`Estado`
  `HasConversion<string>().HasMaxLength(20)`, `contenido_snapshot_json` `jsonb`). `constancia_emitida`:
  FK a `institucion` (Cascade), **AK compuesta `(Id, InstitucionId)`**, FK compuesta a `persona`
  `(PersonaId, InstitucionId)` Restrict, índice único `(InstitucionId, Numero)`, índice `(InstitucionId,
  PersonaId)`. `verificacion_constancia`: `HasKey(Codigo)`, FK simple a `institucion`, **sin AK
  compuesta**. Agregar `DbSet<ConstanciaEmitida>`/`DbSet<VerificacionConstancia>`.
- [ ] **Step 2:** `dotnet ef migrations add Constancias --project src/Gente360.Infraestructura
  --startup-project src/Gente360.Infraestructura`. Editar el `Up`: a **`constancia_emitida`** aplicarle
  `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ... USING (...)` + `GRANT SELECT,
  INSERT, UPDATE ON constancia_emitida TO gente360_app;` (UPDATE para anular). A
  **`verificacion_constancia`** **NO** aplicarle RLS; solo `GRANT SELECT, INSERT, UPDATE ON
  verificacion_constancia TO gente360_app;` (SELECT lo usa el endpoint público; UPDATE para `vigente`).
  Agregar `INSERT INTO permiso (recurso, accion) VALUES ('constancias','emitir') ON CONFLICT (recurso,
  accion) DO NOTHING;`. En `Down`: borrar `rol_permiso`+`permiso` de `constancias.emitir` y las tablas.
- [ ] **Step 3:** `ConstanciasEsquemaTests` (Testcontainers): las tablas existen; `verificacion_constancia`
  **no** tiene RLS habilitada (consulta `pg_class.relrowsecurity = false`) y `constancia_emitida` **sí**;
  el permiso `constancias.emitir` está en el catálogo.
- [ ] **Step 4:** Correr los tests de integración → pasan. Revisar que el `.cs` de migración solo tiene el
  BOM como no-ASCII.
- [ ] **Step 5:** Commit `feat(inc13): migración y esquema de constancias`.

## Task 3: Repositorios de constancias

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Constancias/ConstanciaRepositorio.cs`,
  `VerificacionConstanciaRepositorio.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ConstanciasRepositorioTests.cs`,
  `ConstanciasNoFugaTests.cs`

**Interfaces — Consumes:** T1, T2. **Produces:** impl de `IConstanciaRepositorio` /
`IVerificacionConstanciaRepositorio`.

- [ ] **Step 1:** Tests: `CrearAsync` numera `CONST-<año>-000001` y escribe **ambas** tablas en una
  transacción; una segunda constancia del mismo año incrementa a `000002`; colisión forzada en
  `(institucion_id, numero)` → reintenta una vez (simular con un número ya tomado). `AnularAsync` pone
  `Estado=Anulada` y `verificacion_constancia.vigente=false`. `VerificacionConstanciaRepositorio.
  ObtenerPorCodigoAsync` lee **sin** fijar `app.institucion_id` (contexto sin institución) y devuelve la
  fila. `ConstanciasNoFugaTests`: institución B no ve `constancia_emitida` de A por los repos
  autenticados.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar. `ConstanciaRepositorio.CrearAsync`: calcular `Numero` = `max+1` del año
  dentro de la tx; insertar `ConstanciaEmitida` + `VerificacionConstancia` + bitácora
  `constancia_emitida` (ValorNuevo con numero/codigo/tipo); `catch (DbUpdateException ... 23505)` →
  reintentar **una** vez. `AnularAsync`: `ExecuteUpdate` de estado + un `UPDATE verificacion_constancia
  SET vigente=false WHERE codigo=...` + bitácora `constancia_anulada`, en una tx.
  `VerificacionConstanciaRepositorio`: usa el `DbContext` de la petición (que, sin institución fijada,
  igual lee esta tabla porque no tiene RLS). Registrar en `Program.cs`.
- [ ] **Step 4:** Correr → pasan. Encoding.
- [ ] **Step 5:** Commit `feat(inc13): repositorios de constancias`.

## Task 4: Generador de PDF + servicio de constancias

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Constancias/GeneradorConstanciaPdf.cs`,
  `ServicioConstancias.cs`, `ConstanciasOpciones.cs`
- Modify: `backend/src/Gente360.Infraestructura/Gente360.Infraestructura.csproj` (QuestPDF, QRCoder),
  `backend/src/Gente360.Api/Program.cs` (DI + `QuestPDF.Settings.License = LicenseType.Community;` +
  opciones + bind de `Constancias`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ServicioConstanciasTests.cs`,
  `backend/tests/Gente360.Pruebas/Unidad/GeneradorConstanciaPdfTests.cs`

**Interfaces — Consumes:** T1, T3, `IPersonaRepositorio`, `INombramientoRepositorio`,
`IPlazaRepositorio`, `IPeriodoNoComputableRepositorio`/`CalculadoraAntiguedad`, `IInstitucionRepositorio`,
`IReloj`, `IAlmacenObjetos`, `CalculadoraHuella`. **Produces:** `IGeneradorConstanciaPdf`,
`IServicioConstancias`.

- [ ] **Step 1:** `GeneradorConstanciaPdfTests`: `Generar(DatosConstancia)` devuelve bytes que empiezan
  con `%PDF`; el PDF contiene el `Numero` y el `Codigo` (extraer texto con una verificación simple o
  aserción de longitud > 0 si no hay extractor; mínimo: no lanza y produce > 1KB). `ServicioConstanciasTests`
  (Testcontainers, con datos sembrados): emitir **Laboral** para persona con nombramiento vigente →
  crea `ConstanciaEmitida` Vigente, guarda el PDF (referencia no vacía), huella = SHA-256 del PDF
  guardado; emitir **Salarial** sin plaza/monto → error 409; emitir **TiempoLaborado** → datos de
  antigüedad correctos; snapshot JSON contiene los datos mostrados.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Agregar paquetes QuestPDF y QRCoder al `.csproj`. `GeneradorConstanciaPdf`: documento
  QuestPDF con membrete (nombre institución; logo opcional si hay), cuerpo formal por tipo (§5.1.5),
  número + fecha, y un QR (QRCoder → PNG → `.Image(bytes)`) con `datos.UrlVerificacion`.
  `ServicioConstancias.EmitirAsync`: resolver nombramiento vigente (`INombramientoRepositorio`), salario
  (`IPlazaRepositorio` por `PlazaId` → `MontoBase`; si falta en Salarial → 409), antigüedad
  (`CalculadoraAntiguedad`), institución (nombre), armar `DatosConstancia` con `Codigo` =
  `RandomNumberGenerator` 16 bytes base64url, `UrlVerificacion` = `ConstanciasOpciones.UrlVerificacionBase`
  + codigo; generar PDF, `CalculadoraHuella.Sha256`, `IAlmacenObjetos.GuardarAsync`, `IConstanciaRepositorio.
  CrearAsync`. En `Program.cs`: `QuestPDF.Settings.License = LicenseType.Community;`, DI, bind de
  `ConstanciasOpciones` (sección `Constancias`, `UrlVerificacionBase` con default).
- [ ] **Step 4:** Correr → pasan. Encoding del blob.
- [ ] **Step 5:** Commit `feat(inc13): generador PDF (QuestPDF+QR) y servicio de constancias`.

## Task 5: Endpoints de constancias (autoservicio, RH, verificación pública)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/MisConstanciasEndpoints.cs`,
  `ConstanciasEndpoints.cs` (RH), `ConstanciasPublicasEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (map + política rate-limit del público)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ConstanciasApiTests.cs`

**Interfaces — Consumes:** T3, T4, `ActorHelper`/`Propia`, `IAutorizacion`, `AlcanceHelper`. **Produces:**
endpoints del §6.

- [ ] **Step 1:** Tests de API: `POST /me/constancias {tipo:"Laboral"}` para usuario ligado → 200 con
  `{id,numero,codigo}`; `GET /me/constancias` lista la propia; `GET /me/constancias/{id}/pdf` → 200
  `application/pdf`; usuario sin persona → 409. RH: `POST /personas/{id}/constancias` con permiso
  `constancias.emitir` + población → 200; sin permiso → 403; `POST .../anular {motivo}` → la verificación
  pública pasa a anulada. Público: `GET /publico/constancias/{codigo}` de una vigente → 200 con **solo**
  `{institucion,persona,tipo,fechaEmision,estado,huella}` (sin salario/PDF/snapshot); código inexistente
  → 404; sin token no da 401 (es anónimo). Verifica también que una constancia **de otra institución** se
  consulta igual por código (es su función) y no filtra datos sensibles.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar los tres grupos. `/me/constancias`: patrón `Propia`/409 (copiar de
  `MisPermisosEndpoints`). RH: `ActorConPermiso(http,ctx,"constancias","emitir")` + `AlcanceHelper.
  EnAlcanceAsync`. Público: grupo `/publico/constancias` con `.AllowAnonymous()` + `.RequireRateLimiting(
  <política>)`; mapearlo junto a los demás (va tras `UseAuthorization` pero con AllowAnonymous). En
  `Program.cs` agregar una política de rate-limit por IP para el público (como las de `/auth`), map de
  `MapMisConstancias`/`MapConstancias`/`MapConstanciasPublicas`.
- [ ] **Step 4:** Correr → pasan. Encoding.
- [ ] **Step 5:** Commit `feat(inc13): endpoints de constancias y verificación pública`.

## Task 6: Dominio de actualización de datos

**Files:**
- Create: `backend/src/Gente360.Dominio/Expediente/Actualizaciones/SolicitudActualizacionDatos.cs`,
  `Enums.cs`, `CambiosDatos.cs` (DTOs de forma: `ContactoEmergencia`, `Beneficiario`, `CambiosDatos`),
  `ISolicitudActualizacionRepositorio.cs`
- Modify: `backend/src/Gente360.Dominio/Expediente/IPersonaRepositorio.cs`
  (agregar `ActualizarDatosAsync`)
- Test: `backend/tests/Gente360.Pruebas/Unidad/ActualizacionDominioTests.cs`

**Interfaces — Produces:**
- `enum EstadoSolicitudActualizacion { Solicitada, Aprobada, Rechazada, Cancelada }`.
- `class SolicitudActualizacionDatos { long Id; long InstitucionId; long PersonaId; string CambiosJson;
  string ValoresAnterioresJson; string? Justificacion; EstadoSolicitudActualizacion Estado; long
  SolicitadoPor; DateTimeOffset FechaCreacion; long? ResueltoPor; DateTimeOffset? FechaResolucion;
  string? MotivoResolucion; }`
- `record ContactoEmergencia(string Nombre, string Parentesco, string Telefono)`,
  `record Beneficiario(string Nombre, string Identificacion, string Parentesco, decimal Porcentaje)`,
  `record CambiosDatos(string? Nombre, string? PrimerApellido, string? SegundoApellido, DateOnly?
  FechaNacimiento, string? TipoIdentificacion, string? NumeroIdentificacion,
  IReadOnlyList<ContactoEmergencia>? ContactosEmergencia, IReadOnlyList<Beneficiario>? Beneficiarios)` —
  todos opcionales; null = "no cambia".
- `ISolicitudActualizacionRepositorio`: `CrearAsync`, `ListarDePersonaAsync`, `ObtenerAsync`,
  `HayPendienteAsync(inst, personaId, ct)`, `BandejaAsync(inst, AlcanceVisible central, pagina, tamano,
  ct)`, `ResolverAsync(sol, accion, actorId, ct)`.
- `IPersonaRepositorio.ActualizarDatosAsync(inst, personaId, CambiosDatos cambios, long actorId, ct)`.

- [ ] **Step 1:** `ActualizacionDominioTests`: enum completo; `CambiosDatos` serializa/deserializa a JSON
  con solo los campos presentes; la suma de `Porcentaje` de beneficiarios se puede validar (helper o en el
  endpoint). Interfaces compilan.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Crear entidad, enum, DTOs e interfaces (sin impl).
- [ ] **Step 4:** Correr → pasa. Encoding.
- [ ] **Step 5:** Commit `feat(inc13): dominio de actualización de datos`.

## Task 7: Migración de actualización de datos + config EF

**Files:**
- Create: migración `<ts>_ActualizacionDatos.cs`
- Modify: `Gente360DbContext.cs` (`ConfigurarActualizaciones` + `DbSet`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ActualizacionEsquemaTests.cs`

**Interfaces — Consumes:** T6.

- [ ] **Step 1:** `ConfigurarActualizaciones(mb)`: `solicitud_actualizacion_datos` con snake_case,
  `cambios_json`/`valores_anteriores_json` `jsonb`, `Estado` `HasConversion<string>().HasMaxLength(20)`,
  FK `institucion` Cascade, **AK compuesta**, FK compuesta a `persona` Restrict, índice `(institucion_id,
  persona_id)`. `DbSet`.
- [ ] **Step 2:** `dotnet ef migrations add ActualizacionDatos ...`. En el `Up`: RLS + policy + `GRANT
  SELECT, INSERT, UPDATE ON solicitud_actualizacion_datos TO gente360_app;`; **índice parcial único**
  `CREATE UNIQUE INDEX ux_actualizacion_pendiente ON solicitud_actualizacion_datos (institucion_id,
  persona_id) WHERE estado = 'Solicitada';` (una pendiente por persona); `INSERT INTO permiso VALUES
  ('actualizacion','aprobar') ON CONFLICT DO NOTHING;`. `Down`: limpiar `rol_permiso`/`permiso` + tabla.
- [ ] **Step 3:** `ActualizacionEsquemaTests`: tabla con RLS; el índice parcial único existe; permiso
  `actualizacion.aprobar` en el catálogo.
- [ ] **Step 4:** Correr → pasan. Blob (solo BOM).
- [ ] **Step 5:** Commit `feat(inc13): migración y esquema de actualización de datos`.

## Task 8: Repositorios de actualización + aplicar a persona

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Expediente/SolicitudActualizacionRepositorio.cs`
- Modify: `backend/src/Gente360.Infraestructura/Expediente/PersonaRepositorio.cs`
  (`ActualizarDatosAsync`), `Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ActualizacionRepositorioTests.cs`,
  `ActualizacionNoFugaTests.cs`

**Interfaces — Consumes:** T6, T7. **Produces:** impl de los repos de T6.

- [ ] **Step 1:** Tests: `CrearAsync` guarda `Solicitada` con snapshot de valores anteriores;
  `HayPendienteAsync` true tras crear; insertar una segunda pendiente viola `ux_actualizacion_pendiente`
  (el endpoint lo evita con `HayPendienteAsync`, el índice es la red de seguridad). `BandejaAsync` filtra
  por `AlcanceVisible` (central) y solo `Solicitada`. `ResolverAsync` pone estado + resuelto_por +
  bitácora. `PersonaRepositorio.ActualizarDatosAsync` aplica **solo** los campos no nulos de `CambiosDatos`
  (incluye reserializar `ContactosEmergenciaJson`/`BeneficiariosJson`) con bitácora
  `persona_datos_actualizados` (ValorAnterior/ValorNuevo). `ActualizacionNoFugaTests`: B no ve lo de A.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar (patrón de `SolicitudPermisoRepositorio`). `BandejaAsync` toma `AlcanceVisible`
  y arma el `WHERE` por unidades (o total). `ActualizarDatosAsync`: `ExecuteUpdate` de los campos
  presentes + los jsonb; bitácora en la misma tx. DI en `Program.cs`.
- [ ] **Step 4:** Correr → pasan. Encoding.
- [ ] **Step 5:** Commit `feat(inc13): repositorios de actualización y aplicación a persona`.

## Task 9: Endpoints de actualización de datos

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/MisActualizacionesEndpoints.cs`,
  `ActualizacionesEndpoints.cs` (RH)
- Modify: `Program.cs` (map)
- Test: `backend/tests/Gente360.Pruebas/Integracion/ActualizacionApiTests.cs`

**Interfaces — Consumes:** T8, `Propia`, `IAutorizacion`, `IAlcancePoblacion`/`AlcanceHelper`.

- [ ] **Step 1:** Tests: `POST /me/actualizaciones {cambios,justificacion}` → 200 `Solicitada`; segunda
  con una pendiente → 409; cambios inválidos (nombre vacío, porcentajes > 100, identificación mal) → 422.
  `GET /me/actualizaciones` lista; `POST /me/actualizaciones/{id}/cancelar` cancela la propia.
  `GET /actualizaciones/bandeja` requiere `actualizacion.aprobar` (403 sin él) y trae el diff;
  `POST /actualizaciones/{id}/aprobar` aplica a persona (verifica el cambio en `/me/persona`); aprobar la
  propia → 409 (separación de deberes); `rechazar` sin motivo → 422.
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Implementar. `/me/actualizaciones`: `Propia`/409 + validación de `CambiosDatos` (topes,
  formatos, suma de porcentajes). RH: `ActorConPermiso(http,ctx,"actualizacion","aprobar")` + población;
  bandeja con `IAlcancePoblacion.ResolverAsync`; aprobar = cargar persona, aplicar `ActualizarDatosAsync`,
  `ResolverAsync` en una tx lógica; separación de deberes; solo desde `Solicitada`. Map en `Program.cs`.
- [ ] **Step 4:** Correr → pasan. Encoding.
- [ ] **Step 5:** Commit `feat(inc13): endpoints de actualización de datos`.

## Task 10: Frontend — constancias (autoservicio + verificación pública)

**Files:**
- Modify: `frontend/src/app/core/api/autoservicio.api.ts`, `shared/layout/shell.ts` (nav),
  `app.routes.ts` (rutas; `/verificar/:codigo` **fuera** del Shell), `features/portal/portal.ts`/`.html`
  (tarjeta)
- Create: `frontend/src/app/core/api/constancias-publico.api.ts`,
  `features/constancias/mis-constancias.ts`(+`.html`,`.spec.ts`),
  `features/constancias/verificar.ts`(+`.html`,`.spec.ts`)
- Test: specs Vitest de los componentes

**Interfaces — Consumes:** endpoints de T5.

- [ ] **Step 1:** Specs: `MisConstanciasComponent` emite por tipo (llama `emitirConstancia`), lista y
  descarga; muestra el código. `VerificarComponent` con un `codigo` de ruta pinta auténtica / no
  encontrada / anulada según el api público (mockear `ApiService`/HttpClient).
- [ ] **Step 2:** Correr `ng test` (los specs nuevos) → fallan.
- [ ] **Step 3:** Extender `autoservicio.api.ts` (`emitirConstancia(tipo)`, `misConstancias()`,
  `descargarConstancia(id,nombre)` vía `descargar`). `constancias-publico.api.ts`: `verificar(codigo)`
  contra `/publico/constancias/{codigo}` **sin** token. Componentes signals/OnPush, `@if`/`@for`, nunca
  `[(ngModel)]`. Ruta `/verificar/:codigo` como **ruta hermana** del login (fuera de `ShellComponent` y
  `authGuard`); `/mis-constancias` dentro del Shell. Nav "Mis constancias" en Autoservicio; tarjeta en el
  portal. CSS ≤ 8kB por componente.
- [ ] **Step 4:** Correr `ng test` → pasan; `ng build` ok.
- [ ] **Step 5:** Commit `feat(inc13): frontend de constancias y verificación pública`.

## Task 11: Frontend — emisión de constancias por RH (en el expediente)

**Files:**
- Create: `frontend/src/app/core/api/constancias.api.ts` (RH),
  `features/constancias/constancias-persona.ts`(+`.html`,`.spec.ts`)
- Modify: `features/expediente/expediente.ts`/`.html` (sección/acción "Constancias" en el detalle de la
  persona)
- Test: spec del componente

**Interfaces — Consumes:** endpoints RH de T5.

- [ ] **Step 1:** Spec: `ConstanciasPersonaComponent` lista/emite/anula para una `personaId`; oculto si el
  usuario no tiene `constancias.emitir` (la API igual autoriza).
- [ ] **Step 2:** `ng test` → falla.
- [ ] **Step 3:** `constancias.api.ts` (emitir/listar/descargar/anular por persona). Componente embebido en
  el expediente 360 (recibe `personaId`), con guarda visual por permiso (`Autorizacion.tienePermiso
  ('constancias.emitir')`). Nav "Constancias" no hace falta si vive en el expediente; si se agrega, con
  `permiso: 'constancias.emitir'`.
- [ ] **Step 4:** `ng test` → pasa; build ok.
- [ ] **Step 5:** Commit `feat(inc13): emisión de constancias por RH en el expediente`.

## Task 12: Frontend — actualización de datos (solicitud + bandeja)

**Files:**
- Create: `frontend/src/app/core/api/actualizaciones.api.ts`,
  `features/actualizaciones/mis-datos.ts`(+`.html`,`.spec.ts`),
  `features/actualizaciones/bandeja-actualizaciones.ts`(+`.html`,`.spec.ts`)
- Modify: `shell.ts` (nav), `app.routes.ts`
- Test: specs

**Interfaces — Consumes:** endpoints de T9.

- [ ] **Step 1:** Specs: `MisDatosComponent` arma `CambiosDatos` (datos personales + listas de emergencia/
  beneficiarios), envía la solicitud, muestra el estado de la pendiente y permite cancelar; valida
  porcentajes ≤ 100 en el cliente. `BandejaActualizacionesComponent` muestra el diff actual vs. propuesto
  y aprueba/rechaza (reusa `MotivoFormComponent`).
- [ ] **Step 2:** `ng test` → falla.
- [ ] **Step 3:** Implementar api + componentes (signals/OnPush, `@if`/`@for`, binding de signals sin
  `[(ngModel)]`). Rutas: `/mis-datos` (Autoservicio, solo auth), `/actualizaciones/bandeja` (sin
  `permisoGuard` de ruta — la API filtra y da 403, como `permisos/bandeja`; nav con `permiso:
  'actualizacion.aprobar'`). Nav: "Mis datos" (Autoservicio), "Aprobar datos" (Gestión Humana).
- [ ] **Step 4:** `ng test` → pasan; build ok.
- [ ] **Step 5:** Commit `feat(inc13): frontend de actualización de datos (solicitud + bandeja)`.

## Task 13: Notificaciones de actualización de datos (reusa Inc 12, desacoplable)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs`,
  `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs` (mapa acción→tipo)
- Test: `backend/tests/Gente360.Pruebas/Unidad/GeneradorVocabularioTests.cs` (ampliar),
  integración del worker si aplica

**Interfaces — Consumes:** T8/T9 (acciones de bitácora), catálogo Inc 12.

- [ ] **Step 1:** Tests: `CatalogoTiposNotificacion.Para("actualizacion_datos_solicitada")` y
  `("actualizacion_datos_resuelta")` existen con los destinos esperados; el mapa de `GeneradorEventos`
  liga `actualizacion_solicitada`→`actualizacion_datos_solicitada` y
  `actualizacion_aprobada`/`actualizacion_rechazada`→`actualizacion_datos_resuelta`; el vocabulario de
  acciones de bitácora del repo de T8 está cubierto por el catálogo (el test de vocabulario existente).
- [ ] **Step 2:** Correr → falla.
- [ ] **Step 3:** Agregar al `_todos` del catálogo: `("actualizacion_datos_solicitada", Aviso,
  [new ReglaDestino.RolConPermiso("actualizacion","aprobar")], SoloCorreo)` y
  `("actualizacion_datos_resuelta", Info, [Persona], SoloCorreo)`. Agregar las entradas al mapa
  acción→tipo de `GeneradorEventos`.
- [ ] **Step 4:** Correr → pasan. Suite backend completa verde.
- [ ] **Step 5:** Commit `feat(inc13): notificaciones de actualización de datos`.

---

## Notas de ejecución

- **Orden y división:** T1–T5 (constancias) y T6–T9 (datos) son subsistemas independientes; T10–T12
  (frontend) dependen de sus respectivos backends; T13 depende de T8/T9. Si se quisiera partir en dos
  incrementos, T1–T5 + T10/T11 forman "constancias" (trae el PDF reutilizable) y T6–T9 + T12 + T13 forman
  "actualización de datos".
- **Modelos sugeridos (subagent-driven):** opus para T2, T3, T4, T7, T8 (esquema/transaccional/generador);
  sonnet para T1, T6 (contratos), T5, T9 (endpoints) y T10–T13 (frontend/mecánico). Revisión whole-branch
  final en el modelo más capaz.
- **Demo de cierre:** emitir una constancia salarial del jefe demo, verificar su código en `/publico`,
  anularla y re-verificar; solicitar un cambio de beneficiarios como funcionario y aprobarlo como RH,
  confirmando el antes/después en `/me/persona` y la bitácora.
