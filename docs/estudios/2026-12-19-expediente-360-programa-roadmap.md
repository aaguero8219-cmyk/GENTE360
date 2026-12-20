# Programa Expediente 360 — Roadmap (clasificación, organigrama, nombramientos, reportes, aprobaciones firmadas)

> Consolidación de las solicitudes del usuario (2026-12-19) + mapeo del código real + investigación
> Servicio Civil/organigrama. Define qué se reusa, qué falta y el orden de incrementos. Insumos:
> [investigación clasificación/organigrama](2026-12-19-clasificacion-organigrama-servicio-civil-investigacion.md).

## Lo que pidió el usuario
1. Subir a la plataforma el **documento de respaldo** de todo título/curso reconocido y de cualquier
   elemento del expediente que lo requiera.
2. **Reporte exportable a XLS y PDF** con históricos de: nombramientos (todos los períodos +
   cantidad de tiempo), incapacidades, cursos reconocidos (año de reconocimiento + período de
   vencimiento) y vacaciones completo.
3. **Toda aprobación** debe exigir **clave del usuario o firma electrónica**.
4. El sistema debe **regirse por la clasificación de puestos del Servicio Civil**: categorías,
   códigos presupuestarios, clase de puestos, **amarrados al organigrama** para determinar quién
   aprueba. Crear un **organigrama "super funcional"**.

## Lo que YA existe en Gente360 (reutilizar, no reconstruir)
- **Nombramientos**: `Dominio/Expediente/Nombramiento.cs` efectivo-fechado (`VigenciaDesde/Hasta`,
  `Puesto`, `Clase`, `Especialidad`, `UnidadId`, `Jornada`, `Condicion`, `NumeroAccionPersonal`,
  `PlazaId`); constraint de exclusión 1-vigente. **Acciones de Personal** con cadenas de aprobación
  (`Expediente/AccionesPersonal/`, `AprobacionAccion`, `PasoAprobacionTipo`). **Plazas**
  (`Dominio/Plazas/Plaza.cs`, `MovimientoPlaza`).
- **Incapacidades**: `Expediente/Incapacidades/` + `IReportesConsulta.IncapacidadesDetalleAsync` (report-ready).
- **Atestados** (formación): `Expediente/Atestados/` — `GradoAcademico`, `Capacitacion`,
  `Certificacion` (única con `FechaVencimiento`), `ExperienciaLaboral`, `Idioma`, con scaffold de
  verificación (`EstadoVerificacion`). Pestaña "Atestados" en frontend.
- **Vacaciones** (Inc 17): histórico completo por `ISaldoVacacionesServicio.CalcularAsync` +
  `IPeriodoVacacionesRepositorio`. Endpoint `GET /personas/{id}/vacaciones/saldo`.
- **Documentos/uploads**: `Documento` + `IAlmacenObjetos` + multipart `POST /personas/{id}/documentos`
  (cap 10 MB, allow-list de extensiones, `NivelConfidencialidad`), `TiposDocumentalesPersona`
  (ensure-at-runtime). Uploader `documento-carga.ts`.
- **PDF**: QuestPDF (LicenseType.Community) con generadores reutilizables
  (`GeneradorResolucionAccionPdf`, `GeneradorConstanciaPdf`).
- **Reportes**: `IReportesConsulta` + `/reportes/*` (JSON + CSV con BOM via `CsvEscribir`),
  gated `reportes.ver`; front `reportes.api.ts` + `ApiService.descargar`.
- **Organigrama**: `Catalogos/Unidad.cs` **jerárquico** (`PadreId`, `Ancestros/Descendientes`),
  jefatura **por persona** (`JefaturaPersonaId`). **Motor de aprobación jerárquica**
  `IServicioAprobacionJerarquica` (aprobador-designado por unidad/ancestros o respaldo central).
- **Aprobaciones**: acciones (`/aprobar` — ya redirige a RUBRICA si firma activa), horas extra,
  vacaciones. **Auth**: JWT + MFA/TOTP (`Otp.NET`), reverificación de clave
  (`HashContrasena.Verificar`, BCrypt), **firma electrónica RUBRICA** (`Dominio/Firma/`,
  `IClienteRubrica`, `SolicitudFirma`, callback).
- **Seguridad/bitácora**: `permiso`/`Rol`/`IAutorizacion.Puede`, `RequierePermiso`/`ActorConPermiso`,
  `IBitacoraServicio.Registrar` (append-only).

## Vacíos reales (lo nuevo a construir)
- **V1 Clasificación**: clase/especialidad/categoría son **texto libre** en `Plaza`/`Nombramiento`;
  `Partida` es un solo string. Falta **catálogo clasificado** (ClaseDePuesto, Especialidad,
  CategoriaSalarial) + **código presupuestario estructurado**, parametrizable por **régimen**.
- **V2 Organigrama "super funcional"**: a `Unidad` le falta tipo/nivel, **versionado con vigencia**,
  **snapshot de la cadena resuelta por aprobación**, **suplencia/delegación** (automática desde
  vacaciones/incapacidades + manual), roles múltiples por unidad, **API de resolución de
  aprobadores**, **editor visual**, detección de huecos. El motor jerárquico existe → se extiende.
- **V3 Cursos reconocidos**: faltan `FechaReconocimiento`/año y `FechaVencimiento` en
  `GradoAcademico`/`Capacitacion`; y **amarrar un `Documento` de respaldo a una fila específica**
  (hoy `Documento` liga solo persona+tipo). → link polimórfico `EntidadTipo/EntidadId` (patrón
  `SolicitudFirma`).
- **V4 Reporte histórico XLS+PDF**: nuevas consultas `IReportesConsulta` + endpoints `/reportes/*`;
  **XLS no existe** → agregar **ClosedXML** (.xlsx); PDF via QuestPDF.
- **V5 Step-up en aprobaciones**: **gate reutilizable** (clave o TOTP o firma RUBRICA) aplicado a
  **todo** `/aprobar` (acciones, vacaciones, horas extra, permisos), con bitácora del método.

## Orden de incrementos (SDD, uno a la vez, rama+PR cada uno)
- **Inc 19** (en curso): documentos de ingreso — cerrando (fix + PR).
- **Inc 20 — Clasificación de puestos**: catálogos ClaseDePuesto/Especialidad/CategoriaSalarial +
  código presupuestario estructurado + `RegimenClasificacion`; `Plaza`/`Nombramiento` referencian
  catálogo (se conserva el texto para compatibilidad); CRUD admin. (Fundacional, contenido.)
- **Inc 21 — Organigrama funcional**: extender `Unidad` (tipo/nivel, versionado+vigencia),
  snapshot de cadena por aprobación, suplencia/delegación (auto+manual), roles por unidad,
  **API `GET /aprobadores?tramite=&solicitante=&fecha=`**, editor visual, detección de huecos.
  Reusa `IServicioAprobacionJerarquica`.
- **Inc 22 — Step-up en aprobaciones**: gate reutilizable clave/TOTP/firma en todo `/aprobar`;
  enrutamiento por organigrama (Inc 21); bitácora `aprobacion_firmada`/`stepup_fallido`.
- **Inc 23 — Formación + respaldos**: campos año-reconocimiento/vencimiento en cursos reconocidos;
  link polimórfico de `Documento` a atestado/nombramiento; subida de respaldo desde cada fila;
  alerta de vencimiento (patrón Inc 19).
- **Inc 24 — Reporte histórico exportable**: consultas + endpoints + ClosedXML (XLS) + QuestPDF
  (PDF) para nombramientos, incapacidades, cursos reconocidos y vacaciones; botones en el front.

## Decisiones (rulings)
- **R1 Régimen parametrizable**: `RegimenClasificacion` (ServicioCivil | Institucional | Otro); no
  cablear Servicio Civil. *Costo si mal*: columna/catálogo extra sin uso; reversible.
- **R2 XLS = ClosedXML (.xlsx)**, se mantiene CSV. *Costo si mal*: dependencia nueva; MIT, estándar.
- **R3 Jefatura v1 sigue por persona** (como hoy) + se añade versionado y suplencia encima; la
  jefatura por plaza se evalúa como refinamiento posterior para no desestabilizar el motor actual.
  *Costo si mal*: un traslado de titular puede requerir reasignar jefatura manualmente (mitigado por
  suplencia/delegación). Reversible.
- **R4 Catálogos se siembran parametrizados/vacíos**; la **Relación de Puestos real del IFAM** se
  carga como dato cuando el usuario la provea (no se fabrica en prod). Inc 20 incluye importador.
- **R5 Step-up transversal**: un solo gate, aplicado a todos los `/aprobar`; método según
  configuración por institución (clave y/o firma). *Costo si mal*: fricción en aprobaciones;
  es requisito explícito del usuario.
- **R6 Snapshot de cadena**: cada aprobación guarda la versión del organigrama y la cadena resuelta
  (reconstrucción/auditoría).

## Pendientes de insumo (no bloquean; se cargan como datos)
- Relación de Puestos real del IFAM (plazas, códigos presupuestarios, clases).
- Manuales DGSC vigentes (clases anchas, especialidades) si aplica el régimen Servicio Civil.
- Estructura exacta del clasificador presupuestario de Hacienda.
