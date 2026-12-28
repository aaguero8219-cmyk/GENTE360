# Manual de Puestos (Etapa 1: Manual descriptivo + Aprobación) — Plan de Implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Construir en Gente 360 el Manual de Puestos descriptivo por clase, versionado e inmutable, con flujo de aprobación (aprobar/rechazar/devolver) y firma (step-up o RUBRICA).

**Architecture:** Entidad `DescripcionPuesto` versionada ligada a `ClasePuesto` (una sola Vigente por clase vía índice único parcial), replicando el patrón de versionado de `Nombramiento` y el patrón por-feature de aprobación. Reutiliza step-up, RUBRICA, notificaciones event-sourced, QuestPDF y el patrón CRUD de clasificación. Frontend Angular 22 standalone + signals.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL con RLS nativa, Angular 22, xUnit + Testcontainers (postgres:17-alpine), Vitest, QuestPDF.

**Spec:** `docs/superpowers/specs/2026-12-24-manual-puestos-aprobacion-design.md`

## Global Constraints

- **Multi-tenant RLS:** toda tabla nueva lleva `InstitucionId` + `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ON <tabla> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT SELECT, INSERT, UPDATE, DELETE ON <tabla> TO gente360_app`. El rol `gente360_app` NO tiene BYPASSRLS. El SQL va dentro de la migración EF vía `migrationBuilder.Sql(...)`.
- **Migraciones EF Core** (no EnsureCreated). Cada tarea que agrega tablas/columnas crea su propia migración; nombre `Inc26*`.
- **Encoding:** en literales C# y en templates Angular (backticks `.ts`) NO tildes ni ñ directas → `\uXXXX`. HTML externo puede usar entidades HTML. `.md`/`.json`/comentarios XML-doc pueden llevar tildes reales.
- **Angular 22:** `@if`/`@for` + signals. Nunca `[(ngModel)]`; usar `[ngModel]="x()" (ngModelChange)="x.set($event)"`. Alias `@core`, `@shared/*`, `@features/*`. JWT en `localStorage`.
- **Bitácora:** toda mutación se registra con `IBitacoraServicio.Registrar(accion, entidad, id, anterior, ct)`.
- **Validación de enums por string:** usar el helper `TryEnum<T>` (rechaza vacío, numérico y no definido), como en `ClasificacionEndpoints`.
- **Separación de deberes:** quien redacta una versión no puede aprobarla; si es el único aprobador, cae a su jefatura directa (ver Task 3).
- **Secretos:** RUBRICA se invoca por `IClienteRubrica`; ningún secreto en repo/BD/logs. RUBRICA solo se ofrece si `RubricaOpciones.Habilitado`.
- **Permisos:** recurso `manual-puestos` con acciones `.ver`/`.gestionar`/`.aprobar`; admin de institución = bypass. Grants a roles reales son configuración de negocio: sembrar en QA demo, NO en prod CRINNOVASOFT.

## Review Focus

- **Fuga entre instituciones (RLS):** cualquier endpoint o consulta nuevos que olviden el filtro por institución, o una tabla nueva sin POLICY/GRANT. Un usuario de la institución A no debe ver ni tocar manuales de B. (Tests de RLS en cada tarea de datos.)
- **Concurrencia de versiones:** dos "Nueva Versión" simultáneas sobre la misma clase no deben producir dos filas con el mismo `Version` ni dos versiones abiertas. (Guard + índice único parcial `ux_descripcion_puesto_abierta`; Task 4.)
- **Inmutabilidad del historial:** no debe existir forma (endpoint o repo) de editar o borrar un `HistorialManualPuesto` o sus cambios. (Task 6: solo lectura.)
- **Separación de deberes en autoaprobación:** cuando el único aprobador configurado es el redactor, el trámite debe enrutarse a la jefatura directa, nunca permitir autoaprobación. (Task 3 + Task 5.)
- **Regresión del motor de notificaciones:** tras extender `Plantilla(...)`/`GeneradorEventos`, los tipos existentes (vacaciones, acciones, permisos, HE) deben producir exactamente el mismo título/cuerpo/destinatarios. (Task 7: test de no-regresión sobre al menos un tipo existente.)

---

## Task 1: Catálogo de Grados Académicos por institución + Tipo de Categoría (RQ 08-02)

**Corrección (2026-12-25):** el "mantenimiento de grados académicos" del RQ es un catálogo **editable por institución** (decisión del usuario), NO el catálogo global de solo lectura `Catalogos.NivelAcademico` ni el atestado por persona `GradoAcademico`. Se crea un catálogo nuevo per-institución. (Una corrección revierte el intento previo que tocó el atestado `GradoAcademico`.)

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/CatalogoGradoAcademico.cs`, `TipoCategoriaGrado.cs`
- Create: `backend/src/Gente360.Api/Endpoints/CatalogoGradoAcademicoEndpoints.cs` (grupo `/manual-puestos/catalogo-grados`)
- Modify: `Gente360DbContext.cs` (DbSet + config), `Program.cs` (registro), `Sembrador.cs` (sembrar un set inicial SOLO en QA demo, NO en prod CRINNOVASOFT)
- Revert: los cambios al atestado hechos antes — `Expediente/Atestados/GradoAcademico.cs`, `AtestadosEndpoints.cs`, la columna `tipo_categoria` de `grado_academico` en su migración, y los `tipoCategoria` agregados a los 3 tests de atestados; eliminar el test viejo `GradoAcademicoTipoCategoriaTests`.
- Create: migración `<ts>_Inc26CatalogoGradoAcademico.cs` (tabla + RLS)
- Test: `backend/tests/.../ManualPuestos/CatalogoGradoAcademicoTests.cs`

**Interfaces:**
- Produces: `enum TipoCategoriaGrado { Profesional, NoProfesional }`; `CatalogoGradoAcademico { Id:long, InstitucionId:long, Nombre:string, TipoCategoria:TipoCategoriaGrado, Activo:bool }`; tabla `catalogo_grado_academico` con RLS; endpoints CRUD `GET/POST/PUT/DELETE /manual-puestos/catalogo-grados` (DELETE = baja lógica `Activo=false`).
- Consumes: patrón `ClasificacionEndpoints` (ContextoInstitucionPeticion, `TryEnum<T>`, `IBitacoraServicio`, baja lógica); permiso `manual-puestos.gestionar` (o `catalogos.editar`).

- [ ] **Step 1:** Revertir los cambios al atestado `GradoAcademico` (entidad, endpoint, columna de migración, ediciones a los 3 tests, test viejo) para dejar el atestado como estaba en `main`.
- [ ] **Step 2:** Escribir tests del catálogo nuevo: crear/listar/editar/baja lógica vía endpoints; `TryEnum` rechaza vacío/numérico/no definido para `TipoCategoria`; RLS: una fila de institución A no es visible con `app.institucion_id` = B.
- [ ] **Step 3:** Correr; fallan.
- [ ] **Step 4:** Crear entidad + enum; migración `Inc26CatalogoGradoAcademico` (tabla + plantilla RLS); endpoints CRUD con el patrón de clasificación + bitácora; registrar en `Program.cs`; sembrar set inicial en QA demo.
- [ ] **Step 5:** Correr; pasan. Commit.

---

## Task 2: DescripcionPuesto + ItemDescripcionPuesto — dominio, esquema, versionado (RQ 08-04 datos)

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/DescripcionPuesto.cs`, `ItemDescripcionPuesto.cs`, `EstadoDescripcionPuesto.cs`, `TipoItemDescripcion.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + config)
- Create: migración `<ts>_Inc26ManualDescripcion.cs`
- Test: `backend/tests/.../ManualPuestos/DescripcionPuestoEsquemaTests.cs`

**Interfaces:**
- Produces:
  - `enum EstadoDescripcionPuesto { Borrador, Pendiente, EnFirma, Aprobado, Rechazado, Devuelto, Vigente, Inhabilitada }`
  - `enum TipoItemDescripcion { CompetenciaTransversal, CompetenciaGrupo, Experiencia, Capacitacion, Legal, Otro }`
  - `DescripcionPuesto { Id:long, InstitucionId:long, ClasePuestoId:long, Version:int, Estado, CodigoClase, Proposito, ResultadosEsperados, ImpactoGestion, RelacionesTrabajo, ActivosEquipoMateriales, IndependenciaFuncional, SupervisionEjercida?, MedioAmbiente, ExigenciasFisicas?, CatalogoGradoAcademicoId?:long, PolizaFidelidad:bool, PersonalACargo, Categoria?, Observacion?, CreadoPor:long, FechaCreacion:DateTimeOffset, AprobadoPor?:long, FechaAprobacion?:DateTimeOffset }` (campos de texto `string`; el builder fija longitudes).
  - `ItemDescripcionPuesto { Id:long, InstitucionId:long, DescripcionPuestoId:long, Tipo:TipoItemDescripcion, Orden:int, Texto:string }` (FK cascade).
  - Tablas `descripcion_puesto`, `item_descripcion_puesto` con RLS, más índices únicos parciales `ux_descripcion_puesto_vigente` (WHERE estado='Vigente') y `ux_descripcion_puesto_abierta` (WHERE estado IN ('Borrador','Pendiente','Devuelto')), ambos sobre `(institucion_id, clase_puesto_id)`.
- Consumes: `ClasePuesto` (FK), patrón de versionado de `Nombramiento`.

- [ ] **Step 1:** Escribir tests de esquema (Testcontainers): (a) insertar dos filas `Vigente` para la misma clase viola `ux_descripcion_puesto_vigente`; (b) insertar dos filas abiertas (Borrador/Pendiente) para la misma clase viola `ux_descripcion_puesto_abierta`; (c) un `ItemDescripcionPuesto` se borra en cascada al borrar su `DescripcionPuesto`; (d) una fila de institución A no es visible con `app.institucion_id` = B (RLS).
- [ ] **Step 2:** Correr; deben fallar (tablas no existen).
- [ ] **Step 3:** Crear entidades y enums; configurar en DbContext (FK, enums como string o int según convención del repo — seguir la del resto); crear migración `Inc26ManualDescripcion` con ambas tablas, la plantilla RLS (ver Global Constraints) para `descripcion_puesto` e `item_descripcion_puesto`, y los dos índices únicos parciales vía `migrationBuilder.Sql`.
- [ ] **Step 4:** Correr; deben pasar.
- [ ] **Step 5:** Commit.

---

## Task 3: Parámetros del Manual + resolución de aprobador (RQ 08-01)

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/ParametrosManualPuestos.cs`, `IResolutorAprobadorManual.cs`
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/ResolutorAprobadorManual.cs`
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosParametrosEndpoints.cs`
- Modify: DbContext + migración `<ts>_Inc26ParametrosManual.cs`
- Modify: `Program.cs` (registrar endpoints + DI del resolutor)
- Modify: `backend/src/Gente360.Infraestructura/Semilla/Sembrador.cs` (sembrar el recurso `manual-puestos` con acciones `.ver`/`.gestionar`/`.aprobar`)
- Test: `backend/tests/.../ManualPuestos/ResolutorAprobadorManualTests.cs`, `ParametrosManualEndpointsTests.cs`

**Interfaces:**
- Produces:
  - `ParametrosManualPuestos { Id, InstitucionId (único), PersonaAprobadoraId:long }`; tabla `parametros_manual_puestos` con RLS.
  - `interface IResolutorAprobadorManual { Task<long?> ResolverAsync(long inst, long? redactorPersonaId, DateOnly fecha, CancellationToken ct); }` — devuelve la persona aprobadora efectiva: la configurada; si está **inactiva** o es **== redactor**, la jefatura directa de esa persona (vía organigrama); `null` si no hay (hueco).
  - Endpoints `GET /manual-puestos/parametros`, `PUT /manual-puestos/parametros` (permiso `.gestionar`/admin).
  - Recurso de permisos `manual-puestos` (acciones `.ver`/`.gestionar`/`.aprobar`) sembrado en `Sembrador`, disponible para que las tareas 3-6 apliquen sus guards de ruta. Grants a roles reales = configuración de negocio (QA demo sí, prod CRINNOVASOFT no).
- Consumes: `IResolutorCadenaAprobacion`/repos de jefatura del organigrama; `ContextoInstitucionPeticion`; `IBitacoraServicio`.

- [ ] **Step 1:** Escribir tests del resolutor: (a) aprobador activo y distinto del redactor → devuelve el configurado; (b) aprobador inactivo → jefatura directa; (c) aprobador == redactor → jefatura directa; (d) sin jefatura → `null`. Más test de endpoint GET/PUT con RLS y bitácora.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Crear entidad + migración `Inc26ParametrosManual` (tabla + RLS + unique en `institucion_id`); implementar `ResolutorAprobadorManual` resolviendo jefatura por organigrama; crear endpoints con `TryEnum` n/a, `ContextoInstitucionPeticion`, bitácora; registrar en `Program.cs`.
- [ ] **Step 4:** Correr; pasan.
- [ ] **Step 5:** Commit.

---

## Task 4: CRUD de descripción + "Nueva Versión" (RQ 08-03/08-04 backend)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosEndpoints.cs` (grupo `/manual-puestos`)
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/DescripcionPuestoRepositorio.cs` + interfaz en Dominio
- Modify: `Program.cs`
- Test: `backend/tests/.../ManualPuestos/DescripcionPuestoEndpointsTests.cs`

**Interfaces:**
- Produces:
  - `GET /manual-puestos/clases/{claseId}/descripcion` (vigente o borrador en curso).
  - `PUT /manual-puestos/clases/{claseId}/descripcion` (guardar borrador; valida campos obligatorios de 08-04; `Categoria` se deriva del `TipoCategoria` del `CatalogoGradoAcademico` seleccionado (Task 1) y es de solo lectura; ítems con `Texto` no vacío).
  - `POST /manual-puestos/clases/{claseId}/descripcion/nueva-version` → crea fila `Pendiente` (Version=anterior+1) validando el candado de concurrencia; registra bitácora `manual_puesto_nueva_version` con detalle = resumen; NO consolida historial ni inhabilita la vigente.
- Consumes: Task 2 (entidades), Task 1 (grado/categoría), Task 3 (parámetros no obligatorio aquí).

- [ ] **Step 1:** Tests: (a) PUT crea/edita borrador y rechaza obligatorios vacíos; (b) `Categoria` se deriva del grado (no editable); (c) ítems sin texto → 4xx; (d) `nueva-version` crea Pendiente con Version correcto y escribe bitácora; (e) segundo `nueva-version` con una versión abierta → 409 (candado); (f) RLS: no se puede operar sobre clase de otra institución.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Implementar endpoints + repositorio siguiendo patrón `ClasificacionEndpoints` (ContextoInstitucionPeticion, TryEnum, bitácora, baja/validación compartida); derivación de Categoría; guard de concurrencia (consulta + índice parcial de Task 2).
- [ ] **Step 4:** Correr; pasan.
- [ ] **Step 5:** Commit.

---

## Task 5: Aprobación step-up — aprobar/rechazar/devolver + consolidación de historial (RQ 08-09 clave, RQ 08-08 escritura)

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/HistorialManualPuesto.cs`, `CambioHistorialManualPuesto.cs`
- Modify: `ManualPuestosEndpoints.cs` (bandeja + aprobar/rechazar/devolver)
- Modify: DbContext + migración `<ts>_Inc26HistorialManual.cs`
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/CalculadorDiffManual.cs` (campos modificados vs versión reemplazada)
- Test: `backend/tests/.../ManualPuestos/AprobacionManualTests.cs`

**Interfaces:**
- Produces:
  - `HistorialManualPuesto { Id, InstitucionId, ClasePuestoId, Numero:int, DescripcionPuestoId, Fecha, UsuarioId }`; `CambioHistorialManualPuesto { Id, HistorialId, Campo, ValorAnterior?, ValorNuevo? }`; tablas con RLS.
  - `GET /manual-puestos/aprobacion` (bandeja de Pendientes: Consecutivo, Nombre del cargo, Estado).
  - `POST /manual-puestos/aprobacion/{id}/aprobar` (rama step-up): exige `IVerificadorStepUp.VerificarAsync(http, actor, inst, "manual_puesto", id, ct)`; valida separación de deberes (actor ≠ redactor salvo admin — y el enrutado ya cayó a jefatura si el aprobador era el redactor); transición `Pendiente`→`Vigente`, vigente anterior→`Inhabilitada`, consolida `HistorialManualPuesto` con el diff recalculado, bitácora `manual_puesto_aprobado`.
  - `POST .../{id}/rechazar` (justificación obligatoria, máx. media página) → `Rechazado`, bitácora `manual_puesto_rechazado` con la justificación en el detalle.
  - `POST .../{id}/devolver` (justificación obligatoria) → la versión vuelve a `Borrador`, bitácora `manual_puesto_devuelto` con la observación en el detalle.
- Consumes: `IVerificadorStepUp`; Task 2/3/4.

- [ ] **Step 1:** Tests: (a) aprobar con step-up válido → Vigente + vigente anterior Inhabilitada + Historial con solo los campos modificados; (b) aprobar sin step-up válido → 400/403 sin cambiar estado; (c) el redactor no puede aprobar su propia versión (separación de deberes); (d) rechazar guarda estado Rechazado y la justificación en bitácora, sin tocar la Vigente; (e) devolver deja la versión en Borrador editable; (f) RLS.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Crear entidades de historial + migración `Inc26HistorialManual` (tablas + RLS); `CalculadorDiffManual`; endpoints de bandeja y acciones; integrar `IVerificadorStepUp`; escribir bitácora con detalle (incluida la justificación).
- [ ] **Step 4:** Correr; pasan.
- [ ] **Step 5:** Commit.

---

## Task 6: Historial — ver históricos, detalle y reporte PDF (RQ 08-08 lectura)

**Files:**
- Modify: `ManualPuestosEndpoints.cs` (GET históricos + detalle + pdf)
- Create: `backend/src/Gente360.Dominio/ManualPuestos/IGeneradorHistorialManualPuestoPdf.cs`
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/GeneradorHistorialManualPuestoPdf.cs` (QuestPDF)
- Modify: `Program.cs` (DI del generador)
- Test: `backend/tests/.../ManualPuestos/HistorialManualLecturaTests.cs`

**Interfaces:**
- Produces:
  - `GET /manual-puestos/clases/{claseId}/historial` → lista (Numero, Fecha, UsuarioId→nombre) ordenada; soporta filtro por texto.
  - `GET /manual-puestos/historial/{numero}` → detalle: solo campos modificados (Fecha, Usuario, Campo, ValorAnterior, ValorNuevo).
  - `GET /manual-puestos/historial/{numero}/pdf` → PDF descargable (QuestPDF), mismo estilo que `GeneradorExpedienteHistoricoPdf`.
  - **Sin** endpoints de UPDATE/DELETE de historial (inmutable).
- Consumes: Task 5 (tablas de historial), QuestPDF.

- [ ] **Step 1:** Tests: (a) listar históricos de una clase devuelve las versiones consolidadas (no las Rechazado); (b) detalle muestra solo campos modificados; (c) el PDF se genera con contenido no vacío (bytes, content-type); (d) no existe ruta para editar/borrar historial; (e) RLS.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Implementar endpoints de lectura + `GeneradorHistorialManualPuestoPdf` con QuestPDF; registrar DI.
- [ ] **Step 4:** Correr; pasan.
- [ ] **Step 5:** Commit.

---

## Task 7: Notificaciones — tipos nuevos, regla de aprobador, remitente y justificación (RQ 08-01 aviso, RQ 08-09 correos)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (4 tipos + `ReglaDestino.AprobadorManualPuestos`)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs` (`MapaAccionTipos` + `Plantilla` con parámetro de detalle opcional)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/ResolutorDestinatarios.cs` (caso `AprobadorManualPuestos` + `SujetoAsync` para el manual)
- Test: `backend/tests/.../Notificaciones/NotificacionesManualTests.cs`, y un test de **no-regresión** de un tipo existente.

**Interfaces:**
- Produces:
  - Tipos: `manual_puesto_nueva_version` (→ `AprobadorManualPuestos`), `manual_puesto_aprobado`/`_rechazado`/`_devuelto` (→ `Solicitante` + `RolConPermiso("manual-puestos","aprobar")`).
  - `ReglaDestino.AprobadorManualPuestos`: resuelve vía `IResolutorAprobadorManual` (Task 3) con fallback a jefatura.
  - `Plantilla(...)` extendido de forma retrocompatible con un parámetro de **detalle opcional** (el detalle de la bitácora); los tipos existentes no lo usan; los de rechazo/devolución renderizan la justificación.
  - `SujetoAsync` resuelve el remitente desde `DescripcionPuesto.CreadoPor` (usuario→persona).
- Consumes: Task 3 (resolutor), Task 5/4 (acciones de bitácora y su detalle).

- [ ] **Step 1:** Tests: (a) una acción de bitácora `manual_puesto_nueva_version` genera notificación al aprobador resuelto (y a su jefatura si aplica el fallback); (b) `manual_puesto_rechazado` genera correo al remitente + grupo con la justificación en el cuerpo; (c) **no-regresión**: un tipo existente (p.ej. `accion_personal_para_firma`) produce exactamente el mismo título/cuerpo/destinatarios que antes; (d) el remitente se resuelve desde `CreadoPor`.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Agregar los 4 tipos y la regla; extender `MapaAccionTipos`; extender la firma de `Plantilla(...)`/el paso en `GeneradorEventos` con detalle opcional (default conserva salida); agregar casos en `ResolutorDestinatarios`; plantillas (asuntos/cuerpos/deep-links) de 08-09.
- [ ] **Step 4:** Correr; pasan (incluida la no-regresión).
- [ ] **Step 5:** Commit.

---

## Task 8: Firma digital RUBRICA — rama EnFirma + cierre por callback (RQ 08-09 firma digital)

**Files:**
- Modify: `ManualPuestosEndpoints.cs` (rama RUBRICA en `aprobar`)
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/GeneradorManualPuestoPdf.cs` (+ interfaz) para el documento a firmar
- Modify: cierre de firma para el tipo `manual_puesto` (`ICierreFirma`/`RubricaCallbackEndpoints` o el punto de extensión polimórfico `EntidadTipo`)
- Test: `backend/tests/.../ManualPuestos/AprobacionRubricaTests.cs`

**Interfaces:**
- Produces:
  - En `aprobar`, si el aprobador elige firma digital y `RubricaOpciones.Habilitado`: generar PDF del manual, `IClienteRubrica.CrearPaqueteAsync`, ligar `SolicitudFirma` (polimórfica `EntidadTipo="manual_puesto"`+`EntidadId`), transición a `EnFirma`; el `aprobar` por clic responde 409 con `urlFirma`.
  - Callback de RUBRICA cierra: `EnFirma`→`Vigente` (misma consolidación que la rama step-up: historial, inhabilitar anterior, correos), idempotente.
  - Si `RubricaOpciones.Habilitado=false`, la rama no se ofrece (solo step-up).
- Consumes: `IClienteRubrica`, `SolicitudFirma`, `ICierreFirma`; Task 5 (consolidación compartida — refactor a un método reutilizable).

- [ ] **Step 1:** Tests: (a) aprobar con firma digital (RUBRICA habilitada) crea paquete y deja la versión `EnFirma`, devuelve `urlFirma`; (b) el callback de cierre lleva la versión a `Vigente` y consolida historial igual que step-up; (c) callback repetido es idempotente (no duplica historial ni inhabilita dos veces); (d) con RUBRICA deshabilitada, la opción de firma digital no está disponible.
- [ ] **Step 2:** Correr; fallan.
- [ ] **Step 3:** Refactor de la consolidación de Task 5 a un método/servicio reutilizable; implementar la rama RUBRICA y el cierre por callback para `EntidadTipo="manual_puesto"`; `GeneradorManualPuestoPdf`.
- [ ] **Step 4:** Correr; pasan.
- [ ] **Step 5:** Commit.

---

## Task 9: Frontend — contenedor con pestañas + pestaña "Estructura de la clase" (RQ 08-03/08-04 UI)

**Files:**
- Create: `frontend/src/app/features/manual-puestos/manual-puestos.routes.ts`, `manual-puestos-contenedor.component.ts`, `estructura-clase.component.ts`, `manual-puestos.service.ts`
- Modify: rutas raíz + menú de navegación
- Test: `frontend/src/app/features/manual-puestos/*.spec.ts` (Vitest)

**Interfaces:**
- Consumes: endpoints de Task 4 (GET/PUT descripción, POST nueva-version) y el catálogo de grados.
- Produces: la pestaña funcional "Estructura de la clase del puesto"; las otras tres pestañas (organizacional, salarial legal, específicos) se dibujan **deshabilitadas** ("próximamente").

- [ ] **Step 1:** Test de componente: renderiza las 4 pestañas (3 deshabilitadas); el formulario de clase muestra los subtítulos de 08-04 (Responsabilidades, Contexto funcional, Condiciones, Competencias, Requisitos, Información adicional) con tablas editables para ítems; `Categoria` es de solo lectura; el check "Nueva Versión" tiene el tooltip "Se marca si genera una nueva versión."; signals + `[ngModel]`/`(ngModelChange)`.
- [ ] **Step 2:** Correr; falla.
- [ ] **Step 3:** Implementar contenedor, servicio y formulario con signals; guardar borrador (PUT) y enviar nueva versión (POST); validaciones de obligatorios/ítems no vacíos; respetar la regla de encoding (`\uXXXX` en backticks).
- [ ] **Step 4:** Correr; pasa (suite enfocada del feature).
- [ ] **Step 5:** Commit.

---

## Task 10: Frontend — pantalla "Aprobación de Manual de Puestos" (RQ 08-09 UI)

**Files:**
- Create: `frontend/src/app/features/manual-puestos/aprobacion-manual.component.ts` + servicio (métodos aprobar/rechazar/devolver)
- Modify: rutas + menú
- Test: `*.spec.ts`

**Interfaces:**
- Consumes: endpoints de Task 5 (bandeja, aprobar/rechazar/devolver) y Task 8 (rama RUBRICA: redirección a `urlFirma`).
- Produces: bandeja (Consecutivo, Nombre del cargo, Acciones, Estado) + modal de firma (step-up con clave; firma digital solo si está habilitada) + modales de rechazo y devolución con justificación obligatoria (máx. media página).

- [ ] **Step 1:** Test: la bandeja lista pendientes; Aprobar abre modal con las opciones de firma disponibles; Rechazar/Devolver exigen justificación no vacía; al aprobar por clave se envían las cabeceras `X-StepUp-Metodo`/`X-StepUp-Codigo`; al elegir firma digital se redirige a `urlFirma`.
- [ ] **Step 2:** Correr; falla.
- [ ] **Step 3:** Implementar componente + servicio con signals; modales; manejo del 409/`urlFirma`.
- [ ] **Step 4:** Correr; pasa.
- [ ] **Step 5:** Commit.

---

## Task 11: Frontend — "Ver históricos" + PDF y "Parámetros del Manual" (RQ 08-08/08-01 UI)

**Files:**
- Create: `frontend/src/app/features/manual-puestos/historico-manual.component.ts`, `parametros-manual.component.ts` (+ reuso del servicio)
- Modify: rutas + menú
- Test: `*.spec.ts`

**Interfaces:**
- Consumes: endpoints de Task 6 (históricos/detalle/pdf) y Task 3 (parámetros).
- Produces:
  - "Ver históricos": tabla de versiones (Número, Modificado, Modificado por, Acción=descargar PDF, Filtro) + detalle de versión (solo campos modificados).
  - "Parámetros del Manual de Puestos": modal de selección de colaborador (ID, Nombre completo, Puesto, Unidad; un único seleccionado) + mensaje de confirmación.

- [ ] **Step 1:** Test: la tabla de históricos filtra y ofrece descargar PDF; el detalle muestra solo campos modificados; el modal de parámetros lista colaboradores activos con las 4 columnas y permite seleccionar uno; al guardar muestra "El aprobador del Manual de Puestos ha sido asignado correctamente."
- [ ] **Step 2:** Correr; falla.
- [ ] **Step 3:** Implementar ambos componentes con signals; descarga del PDF; modal de colaborador.
- [ ] **Step 4:** Correr; pasa.
- [ ] **Step 5:** Commit.

---

## Task 12: Frontend — mantenimiento del Catálogo de Grados Académicos (RQ 08-02 UI)

**Contexto:** la Task 1 crea el catálogo per-institución `CatalogoGradoAcademico` (Nombre + Tipo de Categoría), editable por RH. Esta tarea es su pantalla de mantenimiento. El manual (Task 9) selecciona de este catálogo.

**Files:**
- Create: `frontend/src/app/features/manual-puestos/catalogo-grados.component.ts` (+ métodos en el servicio del feature)
- Modify: rutas + menú ("Recursos Humanos > Mantenimiento > Grados académicos")
- Test: `*.spec.ts`

**Interfaces:**
- Consumes: endpoints CRUD de Task 1 (`/manual-puestos/catalogo-grados`), valores `Profesional`/`NoProfesional`.

- [ ] **Step 1:** Test de componente: lista los grados del catálogo; alta/edición con Nombre + selector obligatorio Tipo de Categoría (Profesional / No profesional); baja lógica; signals + `[ngModel]`/`(ngModelChange)`.
- [ ] **Step 2:** Correr; falla.
- [ ] **Step 3:** Implementar el componente de mantenimiento con signals; encoding `\uXXXX` en backticks.
- [ ] **Step 4:** Correr; pasa.
- [ ] **Step 5:** Commit.
