# Inc 20 — Clasificación de puestos — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. Steps use `- [ ]`.

**Goal:** Formalizar la clasificación de puestos (clase, especialidad, categoría salarial) y el código
presupuestario estructurado como catálogos de primera clase por institución, amarrados a `Plaza`,
parametrizados por régimen; con CRUD admin, importador de la Relación de Puestos y vistas.

**Architecture:** Enriquecer el catálogo existente `ClasePuesto`; agregar catálogos ricos
`EspecialidadPuesto` y `CategoriaSalarial`; agregar FKs compuestas + código presupuestario estructurado
a `Plaza` (espejado en `MovimientoPlaza`). Todo por institución con RLS. CRUD bajo `/catalogos/*`
reusando el permiso `catalogos.editar`. Importador CSV propio (RFC-4180). Frontend admin + selección
clasificada en el formulario de plaza.

**Tech Stack:** .NET 10 Minimal API, EF Core (migraciones), PostgreSQL + RLS; Angular 22 signals.

**Spec:** `docs/superpowers/specs/2026-12-20-gente360-inc20-clasificacion-puestos-design.md`
**Patrones:** `docs/superpowers/specs/inc20-patterns-reference.md`
**Código de referencia:** `backend/src/Gente360.Api/Endpoints/CatalogosEndpoints.cs` (CRUD catálogos),
`Dominio/Catalogos/ClasePuesto.cs`, `Dominio/Plazas/Plaza.cs` + `MovimientoPlaza.cs`.

## Global Constraints
- Migraciones EF (`-p Gente360.Infraestructura -s Gente360.Api`), **no** EnsureCreated. RLS: política
  `aislamiento_institucion` + `GRANT ... TO gente360_app` como **SQL crudo en la migración** (bloque
  `foreach` por tabla, patrón Inc 18); EF no las genera.
- Catálogos ricos: `HasAlternateKey(Id, InstitucionId)` + índice único `(InstitucionId, Codigo)`.
  FKs de `Plaza`/`Nombramiento`/catálogos entre sí son **compuestas** `(xId, InstitucionId)` con
  `OnDelete Restrict`.
- Enums **como texto**: `.HasConversion<string>().HasMaxLength(n)`; en API `Enum.TryParse(s, true, out)`
  + `Enum.IsDefined` + rechazar numéricos.
- Columnas nuevas en tablas existentes (`ClasePuesto`, `Plaza`, `MovimientoPlaza`) por migración
  EF-generada (`AddColumn` + `AddForeignKey`). **`MovimientoPlaza` espeja** toda columna clasificatoria
  nueva de `Plaza`.
- Gating: grupo `/catalogos` usa `RequierePermisoEscritura("catalogos","editar")` para escritura y
  lectura para autenticado (ya existe). **No** crear permiso nuevo.
- Errores: validación → 400 `Results.ValidationProblem`; duplicado / referencia existente → 409
  `Results.Conflict`; cruce de institución → 404. (El grupo catálogos **no** usa 422.)
- Bitácora vía `IBitacoraServicio.Registrar("<verbo_snake>", "<entidad>", id, …)`; verbos como
  `clase_puesto_alta`/`_editada`/`_desactivada`, `especialidad_*`, `categoria_salarial_*`,
  `plazas_importadas`.
- Angular 22 standalone, OnPush, signals; `@if/@for`; **nunca** `[(ngModel)]`
  (`[ngModel]`+`(ngModelChange)`); **tope CSS 8 KB/componente**; `Autorizacion.tienePermiso('catalogos.editar')`.
- Encoding: `.ts` y templates en backticks sin tildes literales (`\u00XX`); `.html`/`.md` con tildes.
- Compatibilidad: los campos de texto existentes (`Plaza.Clase`, `CategoriaSalarial`, `Partida`,
  `Nombramiento.Clase/Especialidad`) se **conservan**; las FKs nuevas son **nullable**; las plazas
  existentes con FKs nulas siguen funcionando.
- Pruebas backend: `PostgresFixture`/`DatosTenant`, auth por headers `X-Usuario`/`X-Institucion`; el
  permiso `catalogos.editar` debe existir en la tabla `permiso` del tenant de prueba.

## Review Focus
- **Fuga entre instituciones:** una `Plaza` no puede referenciar una clase/especialidad/categoría de
  otra institución (FK compuesta + validación → 404/400). Test en T3.
- **Desactivar catálogo referenciado:** desactivar una clase/categoría usada por plazas activas no debe
  romper nada → baja lógica con 409 o soft-delete que preserva históricos. Test en T2.
- **Enum inválido/numérico:** `Regimen`/`Tipo` con valor inválido o numérico → 400, no excepción. Test en T2.
- **Importador fila mala:** una fila inválida del CSV no aborta el import completo; se reporta y se
  continúa; inyección de fórmula neutralizada; códigos duplicados hacen upsert (no duplican). Test en T4.
- **Snapshot incompleto:** un movimiento de plaza debe capturar las columnas clasificatorias nuevas en
  `MovimientoPlaza` (si no, el histórico queda incompleto). Test en T3.

---

### Task 1: Dominio + esquema de clasificación

**Files:**
- Modify: `backend/src/Gente360.Dominio/Catalogos/ClasePuesto.cs` (enriquecer)
- Create: `backend/src/Gente360.Dominio/Catalogos/EspecialidadPuesto.cs`,
  `backend/src/Gente360.Dominio/Catalogos/CategoriaSalarial.cs`,
  `backend/src/Gente360.Dominio/Catalogos/RegimenClasificacion.cs` (enum),
  `backend/src/Gente360.Dominio/Catalogos/TipoCategoriaSalarial.cs` (enum)
- Modify: `backend/src/Gente360.Dominio/Plazas/Plaza.cs`, `Plazas/MovimientoPlaza.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`
- Create: migración `Inc20Clasificacion`
- Test: `backend/tests/Gente360.Pruebas/.../ClasificacionEsquemaTests.cs`

**Interfaces (Produces):**
- `ClasePuesto` enriquecida: + `Estrato` (string), `NivelNumerico` (int?), `Subnivel` (string?),
  `EsClaseAncha` (bool), `ClaseAnchaPadreId` (long?), `Regimen` (`RegimenClasificacion`),
  `CategoriaSalarialId` (long?), `FuenteNormativa` (string?), `VigenteDesde` (DateOnly),
  `VigenteHasta` (DateOnly?). (Mantiene Id, InstitucionId, Codigo, Nombre, Activo. Deja de ser
  `ICatalogoSimple` si los campos requeridos rompen `MapSimple`; su CRUD se reescribe en T2.)
- `EspecialidadPuesto`: Id, InstitucionId, Codigo, Nombre, ClaseDePuestoId (long?),
  RequisitosAcademicos (string?), ColegioProfesionalRequerido (bool), VigenteDesde, VigenteHasta?, Activo.
- `CategoriaSalarial`: Id, InstitucionId, CodigoCategoria (string), NivelSalarial (string?),
  Tipo (`TipoCategoriaSalarial`), SalarioBase (decimal?), MontoGlobal (decimal?),
  ResolucionEscala (string?), VigenteDesde, VigenteHasta?, Activo.
- `RegimenClasificacion { ServicioCivil, Institucional, Otro }`;
  `TipoCategoriaSalarial { BaseMasPluses, Global }`.
- `Plaza` + `MovimientoPlaza`: + `ClaseDePuestoId` (long?), `EspecialidadId` (long?),
  `CategoriaSalarialId` (long?), `Programa` (string?), `Subprograma` (string?), `Actividad` (string?),
  `Subpartida` (string?), `FuenteFinanciamiento` (string?).

- [ ] Step 1: Escribir el test de esquema `ClasificacionEsquemaTests`: (a) insertar clase/especialidad/
  categoría en institución A y verificar que una conexión con `app.institucion_id` de B no las ve
  (RLS); (b) verificar `HasAlternateKey(Id, InstitucionId)` y el único `(InstitucionId, Codigo)`
  (insertar código duplicado en misma institución → excepción de unicidad). Patrón:
  `DocumentosIngresoEsquemaTests`/`NoFugaTests`.
- [ ] Step 2: Correr el test → FALLA (entidades/tablas no existen).
- [ ] Step 3: Crear enums + entidades; enriquecer `ClasePuesto`, `Plaza`, `MovimientoPlaza`.
- [ ] Step 4: Config Fluent en `Gente360DbContext`: DbSets, `HasAlternateKey(Id, InstitucionId)`, único
  `(InstitucionId, Codigo)`, enums `HasConversion<string>()`, FKs compuestas
  `(CategoriaSalarialId, InstitucionId)`→categoria, `(ClaseDePuestoId, InstitucionId)`→clase, etc.
  (`OnDelete Restrict`).
- [ ] Step 5: `dotnet ef migrations add Inc20Clasificacion`; editar la migración para agregar el bloque
  **RLS/GRANT** crudo (`foreach` por tabla nueva, patrón Inc 18) tras el `CreateTable`; verificar que
  los `AddColumn` de `ClasePuesto`/`Plaza`/`MovimientoPlaza` y las FKs compuestas quedaron. Down:
  revertir columnas + `DropTable` de las nuevas. **Sin** seed de permiso (se reusa `catalogos.editar`).
- [ ] Step 6: `dotnet ef database update --connection "<admin>"` y correr el test → PASA.
- [ ] Step 7: Commit `feat(inc20): esquema de clasificacion (clase enriquecida, especialidad, categoria, plaza)`.

### Task 2: Endpoints CRUD de catálogos de clasificación

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/CatalogosEndpoints.cs` (o nuevo
  `ClasificacionEndpoints.cs` montado junto a catálogos)
- Test: `backend/tests/Gente360.Pruebas/.../ClasificacionEndpointsTests.cs`

**Interfaces (Consumes):** entidades de T1. **(Produces):** rutas
`/catalogos/clases-puesto` (reescrita de `MapSimple` a mapper rico), `/catalogos/especialidades`,
`/catalogos/categorias-salariales` — cada una GET list, GET `{id}`, POST, PUT `{id}`, DELETE `{id}`
(baja lógica). DTOs ricos.

- [ ] Step 1: Tests: (a) POST crea y GET lista (en institución); (b) POST código duplicado → 409;
  (c) GET `{id}` de otra institución → 404; (d) `Regimen`/`Tipo` inválido o numérico → 400;
  (e) DELETE de una clase referenciada por una plaza activa → 409 (o baja lógica que la deja
  inactiva sin romper la plaza); (f) escritura sin `catalogos.editar` → 403.
- [ ] Step 2: Correr → FALLA.
- [ ] Step 3: Implementar mappers `MapClasesPuesto`/`MapEspecialidades`/`MapCategoriasSalariales`
  (estilo `MapUnidades`): validación de campos (400), parse de enums, unicidad (409 por
  `UniqueViolation`), FK inválida (400/404), baja lógica en DELETE con guarda de referencia (409),
  bitácora. Reusar helpers `Guardar`/`Invalido` de `CatalogosEndpoints`.
- [ ] Step 4: Correr → PASA; `dotnet build` limpio.
- [ ] Step 5: Commit `feat(inc20): CRUD de clases, especialidades y categorias salariales`.

### Task 3: Plaza clasificada (alta/movimiento + snapshot)

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/PlazasEndpoints.cs` + repo/servicio de plazas
- Test: `backend/tests/Gente360.Pruebas/.../PlazaClasificadaTests.cs`

**Interfaces (Consumes):** catálogos de T1/T2. **(Produces):** payloads de alta/movimiento de plaza
aceptan `ClaseDePuestoId?`, `EspecialidadId?`, `CategoriaSalarialId?`, `Programa?`, `Subprograma?`,
`Actividad?`, `Subpartida?`, `FuenteFinanciamiento?`; se persisten en `Plaza` y se **espejan** en el
`MovimientoPlaza` generado.

- [ ] Step 1: Tests: (a) crear plaza con clasificación válida → persiste y el movimiento inicial la
  espeja; (b) un movimiento posterior captura el estado clasificado en `MovimientoPlaza`; (c)
  referenciar una clase/categoría de **otra institución** → 400/404 (no se persiste); (d) FKs nulas
  siguen permitidas (compatibilidad).
- [ ] Step 2: Correr → FALLA.
- [ ] Step 3: Extender los DTOs y la lógica de alta/movimiento de plaza; validar que las FKs
  pertenecen a la institución; setear las columnas en `Plaza` y en el snapshot `MovimientoPlaza`.
- [ ] Step 4: Correr → PASA; `dotnet build` limpio.
- [ ] Step 5: Commit `feat(inc20): plaza clasificada (clase/especialidad/categoria + codigo presupuestario)`.

### Task 4: Importador de la Relación de Puestos (CSV)

**Files:**
- Create: `backend/src/Gente360.Dominio/Clasificacion/LectorCsv.cs` (parser RFC-4180),
  `backend/src/Gente360.Infraestructura/Clasificacion/ImportadorRelacionPuestos.cs`
- Modify: `CatalogosEndpoints.cs` (POST `/catalogos/importar`)
- Test: `.../ImportadorRelacionPuestosTests.cs`

**Interfaces (Produces):** `POST /catalogos/importar` (multipart, `catalogos.editar`) → upsert
idempotente de clases/especialidades/categorías (por `Codigo`) y plazas (por `Numero`); respuesta
`{ creados, actualizados, omitidos, errores:[{fila, mensaje}] }`.

- [ ] Step 1: Tests: (a) CSV válido → crea catálogos+plazas y reporta conteos; (b) reimportar el mismo
  CSV → actualiza, no duplica (idempotente por código/numero); (c) una fila inválida no aborta el
  resto y aparece en `errores`; (d) celda con prefijo de fórmula (`=`,`+`,`-`,`@`) se maneja sin
  inyección.
- [ ] Step 2: Correr → FALLA.
- [ ] Step 3: Implementar el parser RFC-4180 (comillas, comas embebidas, CRLF) y el importador
  (validación por fila, upsert, acumulación de errores); endpoint multipart con el patrón de
  `DocumentosEndpoints` para leer el archivo (cap de tamaño, `.DisableAntiforgery()`).
- [ ] Step 4: Correr → PASA; `dotnet build` limpio.
- [ ] Step 5: Commit `feat(inc20): importador de la relacion de puestos (CSV idempotente)`.

### Task 5: Frontend — administración de Clasificación

**Files:**
- Create: `frontend/src/app/features/clasificacion/clasificacion.ts` + `.html` (+ subcomponentes
  por catálogo si conviene), `frontend/src/app/core/api/clasificacion.api.ts`
- Modify: rutas (registrar la sección protegida por `catalogos.editar`), menú/navegación
- Test: `frontend/src/app/features/clasificacion/clasificacion.spec.ts`

**Interfaces (Consumes):** endpoints de T2/T4. **(Produces):** `ClasificacionApi` (list/crear/editar/
baja para clases/especialidades/categorías + `importar(FormData)`).

- [ ] Step 1: Spec (Vitest + `provideHttpClient`/testing): monta y lista clases (GET), crear emite POST,
  el botón Importar sube `FormData`, y sin `catalogos.editar` no se ven los botones de escritura.
- [ ] Step 2: Correr → FALLA.
- [ ] Step 3: Implementar componente(s) standalone OnPush con signals; formularios
  `[ngModel]`+`(ngModelChange)`; uploader de CSV (patrón `documento-carga.ts`); gating
  `Autorizacion.tienePermiso('catalogos.editar')`; CSS < 8 KB.
- [ ] Step 4: `npm test -- --include='**/clasificacion.spec.ts'` PASA; `npx ng build` OK.
- [ ] Step 5: Commit `feat(inc20): frontend de administracion de clasificacion + importador`.

### Task 6: Frontend — selección clasificada en Plaza y vista en Nombramiento

**Files:**
- Modify: el formulario/componente de Plaza (combos de clase/especialidad/categoría + código
  presupuestario) y la ficha de Nombramiento (mostrar los valores clasificados)
- Modify: `frontend/src/app/core/api/*` según corresponda
- Test: spec del formulario de plaza

**Interfaces (Consumes):** `ClasificacionApi` (T5) + endpoints de plaza (T3).

- [ ] Step 1: Spec: el formulario de plaza carga los catálogos (GET) y envía los IDs clasificados +
  código presupuestario en el alta/movimiento; la ficha de nombramiento muestra clase/especialidad/
  categoría cuando están presentes.
- [ ] Step 2: Correr → FALLA.
- [ ] Step 3: Implementar combos (signals), envío de IDs + código presupuestario, y la vista en
  nombramiento; `[ngModel]`+`(ngModelChange)`; CSS < 8 KB.
- [ ] Step 4: `npm test` del spec PASA; `npx ng build` OK.
- [ ] Step 5: Commit `feat(inc20): seleccion clasificada en plaza y vista en nombramiento`.
