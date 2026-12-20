# Inc 20 — Clasificación de puestos (diseño)

**Programa:** Expediente 360 (ver `docs/estudios/2026-12-19-expediente-360-programa-roadmap.md`).
**Investigación de respaldo:** `docs/estudios/2026-12-19-clasificacion-organigrama-servicio-civil-investigacion.md`.
**Fecha:** 2026-12-20. **Rama:** `feat/inc20-clasificacion-puestos` (off `main` 2bfbfa2).

## Intención y porqué
Hoy la clasificación de un puesto vive como **texto libre** en `Plaza` (`Clase`, `CategoriaSalarial`,
`Partida`) y en `Nombramiento` (`Clase`, `Especialidad`). El usuario pide que el sistema **se rija por
la clasificación de puestos** (clase de puestos, categorías, códigos presupuestarios) y que esta quede
**amarrada al organigrama** para gobernar aprobaciones. Este incremento construye la **base
clasificatoria**: catálogos de primera clase, por institución, con integridad referencial y
parametrizados por régimen. Es fundacional para Inc 21 (organigrama) y Inc 24 (reportes).

## Objetivos
1. **Catálogos por institución (RLS), versionados por vigencia:**
   - `ClaseDePuesto` (clase ancha/angosta, estrato, nivel, régimen, categoría salarial asociada).
   - `EspecialidadPuesto` (disciplina dentro de una clase; requisitos).
   - `CategoriaSalarial` (código de categoría, nivel salarial, salario base o monto global).
2. **Código presupuestario estructurado** en `Plaza`: `Programa`, `Subprograma`, `Actividad`,
   `Partida` (ya existe), `Subpartida`, `FuenteFinanciamiento` — como columnas nullable nuevas.
3. **Amarre de `Plaza` al catálogo:** FKs nullable `ClaseDePuestoId`, `EspecialidadId`,
   `CategoriaSalarialId` (se conservan los campos de texto para compatibilidad y para mostrar el valor
   histórico).
4. **`RegimenClasificacion`** parametrizable (ServicioCivil | Institucional | Otro), en `ClaseDePuesto`
   y como valor por defecto a nivel de institución.
5. **CRUD admin** de los tres catálogos (endpoints + UI), gated por permiso nuevo
   `clasificacion.administrar`; lectura `clasificacion.ver`; con bitácora.
6. **Importador de Relación de Puestos** (carga CSV → upsert idempotente de catálogos y plazas),
   para cargar el dato real del IFAM sin fabricarlo en código.
7. **Mostrar** clase/especialidad/categoría/código presupuestario en las vistas de plaza y
   nombramiento, y permitir **selección clasificada** al crear/editar una plaza.

## No-objetivos (en este incremento)
- Cambios al organigrama (`Unidad`) y al motor de aprobación — eso es **Inc 21**.
- Step-up/firma en aprobaciones — **Inc 22**.
- Cálculo salarial / nómina (Gente360 **no** hace nómina).
- Sembrar datos reales del IFAM en código o en prod (se cargan vía importador cuando el usuario provea
  la Relación de Puestos).
- Reescribir `Nombramiento`: su clase/especialidad de texto se conserva como **snapshot** del acto; el
  puesto autoritativo clasificado es la `Plaza` (a la que el nombramiento ya liga por `PlazaId`).

## Restricciones
- .NET 10 Minimal API + EF Core (migración en `Migraciones`, **no** EnsureCreated); RLS con política
  `aislamiento_institucion` + `GRANT` como SQL crudo en la migración (patrón del repo).
- PostgreSQL; enums con la convención del repo (ver patterns-reference).
- Angular 22 standalone + signals + OnPush; `@if/@for`; **nunca** `[(ngModel)]`
  (`[ngModel]`+`(ngModelChange)`); tope **12 KB** CSS por componente; `Autorizacion.tienePermiso`.
- Encoding: en `.ts` y en templates en backticks, **sin tildes literales** (`\u00XX`); en `.html`
  externos y `.md`, tildes reales.
- Pruebas backend con `PostgresFixture`/`DatosTenant` (auth por headers `X-Usuario`/`X-Institucion`;
  el permiso debe existir en la tabla `permiso`).

## Entidades (campos propuestos)

### `ClaseDePuesto` (Dominio/Clasificacion/)
`Id` (long), `InstitucionId` (long), `Codigo` (string, único por institución), `Nombre` (string),
`Estrato` (string; p. ej. Operativo/Calificado/Técnico/Profesional/Gerencial — libre para soportar
régimen institucional), `NivelNumerico` (int?), `Subnivel` (string?), `EsClaseAncha` (bool),
`ClaseAnchaPadreId` (long?, autoref para clase angosta→ancha), `Regimen` (`RegimenClasificacion`),
`CategoriaSalarialId` (long?), `FuenteNormativa` (string?), `VigenteDesde` (DateOnly),
`VigenteHasta` (DateOnly?), `Activo` (bool = true).

### `EspecialidadPuesto` (Dominio/Clasificacion/)
`Id`, `InstitucionId`, `Codigo`, `Nombre`, `ClaseDePuestoId` (long?, especialidad dentro de una
clase; nullable para especialidades transversales), `RequisitosAcademicos` (string?),
`ColegioProfesionalRequerido` (bool), `VigenteDesde`, `VigenteHasta?`, `Activo`.

### `CategoriaSalarial` (Dominio/Clasificacion/)
`Id`, `InstitucionId`, `CodigoCategoria` (string), `NivelSalarial` (string?), `Tipo`
(`TipoCategoriaSalarial`: BaseMasPluses | Global), `SalarioBase` (decimal?), `MontoGlobal` (decimal?),
`ResolucionEscala` (string?), `VigenteDesde`, `VigenteHasta?`, `Activo`.

### Enums
- `RegimenClasificacion { ServicioCivil, Institucional, Otro }`
- `TipoCategoriaSalarial { BaseMasPluses, Global }`

### Cambios a `Plaza` (columnas nullable nuevas; se conservan Clase/CategoriaSalarial/Partida texto)
FKs: `ClaseDePuestoId` (long?), `EspecialidadId` (long?), `CategoriaSalarialId` (long?).
Código presupuestario: `Programa` (string?), `Subprograma` (string?), `Actividad` (string?),
`Subpartida` (string?), `FuenteFinanciamiento` (string?). (`Partida` ya existe.)

## Reglas
- **Unicidad:** `Codigo` único por institución en cada catálogo.
- **Vigencia:** un catálogo con `VigenteHasta < hoy` o `Activo=false` no se ofrece para nuevas plazas,
  pero se mantiene para no romper plazas históricas que lo referencian.
- **Integridad:** FKs de `Plaza` hacia catálogos **de la misma institución** (FK compuesta
  `(xId, InstitucionId)` si los catálogos tienen `AlternateKey(Id, InstitucionId)`; ver
  patterns-reference — si no, FK simple con validación en repositorio como hace Inc 18/19 para
  `documento`). Decisión final según el patrón confirmado.
- **Borrado:** los catálogos **no** se borran si están referenciados por una plaza; se desactivan
  (`Activo=false`). El endpoint de borrado hace soft-delete o rechaza con 409 si hay referencias.
- **Régimen:** si una institución opera por manual institucional, `Regimen=Institucional`; el sistema
  no impone la nomenclatura del Servicio Civil.

## Admin CRUD + permisos
- Nuevo permiso `clasificacion.ver` (lectura de catálogos) y `clasificacion.administrar` (CRUD),
  sembrados por migración con `ON CONFLICT DO NOTHING`. Admin-institución mantiene bypass.
- Endpoints (grupo `/clasificacion/...`): list/get/create/update/deactivate para clase, especialidad
  y categoría. Validación de campos → 422; conflicto (código duplicado / referencia existente) → 409.
  Bitácora `clase_puesto_alta`/`_editada`/`_desactivada`, etc.
- RLS: toda consulta filtra `InstitucionId`; el motor RLS de Postgres respalda.

## Importador de Relación de Puestos
- Endpoint `POST /clasificacion/importar` (multipart CSV, gated `clasificacion.administrar`).
- Formato CSV documentado (encabezados: código clase, nombre clase, estrato, régimen, código
  categoría, salario, número de plaza, programa/subprograma/actividad/partida/subpartida, fuente,
  unidad, condición…). Upsert idempotente por `Codigo` de catálogo y `Numero` de plaza.
- Reporte de resultado: filas creadas/actualizadas/omitidas + errores por fila (no aborta todo por una
  fila mala; estrategia de validación por fila, como el patrón de CSV seguro del repo).
- **No** se siembra ningún dato por defecto: el catálogo arranca vacío; el usuario importa el real.

## Frontend
- **Sección admin "Clasificación"** (ruta protegida por `clasificacion.administrar`): tres pestañas o
  listas (Clases, Especialidades, Categorías) con alta/edición/baja y un botón **Importar CSV**.
- En la vista/fichero de **Plaza**: selección clasificada (combos de clase/especialidad/categoría) y
  campos de código presupuestario; mostrar los valores clasificados en la ficha del nombramiento.
- Reusar `ApiService`, el uploader multipart (patrón `documento-carga.ts`) para el importador, y
  `Autorizacion.tienePermiso` para gating.

## Enfoques considerados
1. **Catálogos nuevos + FKs en Plaza, conservando texto (elegido).** Da integridad y gobierno sin
   romper datos/flujos existentes; migración incremental.
2. Solo tabla de lookup sobre el texto actual (rechazado: no da integridad referencial ni el gobierno
   pedido).
3. Reemplazo total de los campos de texto (rechazado: rompe datos y flujos; se migra gradualmente).

## Reconciliación con el código existente (tras extraer patrones — decisiones finales)
- **`ClasePuesto` YA existe** (`Dominio/Catalogos/ClasePuesto.cs`, `ICatalogoSimple`: Id, InstitucionId,
  Codigo, Nombre, Activo), con CRUD genérico `MapSimple<ClasePuesto>` en
  `/catalogos/clases-puesto`. **NO está ligada a `Plaza`** (`Plaza.Clase` es texto libre). →
  **Decisión R7: ENRIQUECER `ClasePuesto`** (agregar Estrato, NivelNumerico?, Subnivel?, EsClaseAncha,
  ClaseAnchaPadreId?, Regimen, CategoriaSalarialId?, FuenteNormativa?, VigenteDesde, VigenteHasta?) y
  migrar su CRUD de `MapSimple<T>` a un mapper propio `MapClasesPuesto` (estilo `MapUnidades`).
  No crear una `ClaseDePuesto` nueva (sería duplicado).
- **Gating R8: reusar `catalogos.editar`** (escritura) + lectura para usuario autenticado, como todos
  los catálogos del grupo `/catalogos`. **NO** se crea permiso `clasificacion.*` (evita permiso
  paralelo; el importador también va bajo `catalogos.editar`).
- **`EspecialidadPuesto` y `CategoriaSalarial`: catálogos ricos nuevos** bajo `/catalogos/especialidades`
  y `/catalogos/categorias-salariales`, cada uno con su mapper propio (no `MapSimple`).
- **AK R9:** cada catálogo rico lleva `HasAlternateKey(Id, InstitucionId)` + índice único
  `(InstitucionId, Codigo)` + política RLS `aislamiento_institucion` + `GRANT` (bloque SQL crudo
  `foreach`, patrón Inc 18). Las FKs de `Plaza`/`Nombramiento` a catálogos son **compuestas**
  `(xId, InstitucionId)`.
- **Enums R10: como texto** (`.HasConversion<string>().HasMaxLength(n)`); parse en API con
  `Enum.TryParse(..., true)` + `IsDefined` + rechazo de numéricos. (`RegimenClasificacion`,
  `TipoCategoriaSalarial`.)
- **`MovimientoPlaza` espeja R11:** las columnas nuevas de `Plaza` (ClaseDePuestoId, EspecialidadId,
  CategoriaSalarialId, Programa/Subprograma/Actividad/Subpartida/FuenteFinanciamiento) se **agregan
  también a `MovimientoPlaza`** (snapshot append-only); los endpoints de alta/movimiento de plaza las
  setean. `Plaza` no tiene PUT: cambia por movimientos tipados.
- **Columnas en tablas existentes R12:** se agregan con migración EF-generada (`AddColumn` +
  `AddForeignKey` compuesta), no SQL idempotente (ese patrón idempotente es del otro proyecto GRH).
- **CSS R13:** tope real **8 KB error / 4 KB warning** por componente (`angular.json`), no 12 KB.
- **Importador R14:** no hay lector CSV en el repo → parser RFC-4180 propio (reusar la defensa
  anti-inyección de `CsvEscribir` como referencia de escritura; la lectura es nueva).
- **Errores R15:** 400 `ValidationProblem` (validación), 409 (código duplicado / referencia
  existente), 404 (cruce de institución). (El repo de catálogos **no** usa 422.)

## Qué queda al implementador
- Forma exacta de endpoints y DTOs según `inc20-patterns-reference.md` y `CatalogosEndpoints.cs`.
- Detalles de formulario y validación en el frontend (tope CSS 8 KB).
- Columnas exactas y encabezados del CSV del importador (documentar en el endpoint).
