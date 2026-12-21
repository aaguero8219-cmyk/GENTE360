# Inc 21 — Organigrama funcional (diseño)

**Fecha:** 2026-12-21
**Sistema:** Gente 360 (Core HR, .NET 10 Minimal API + EF Core/Npgsql + PostgreSQL RLS multi-tenant, Angular 22).
**Programa:** Expediente 360 (último incremento tras 20, 22, 23; el 21 se difirió y se retoma aquí).
**Insumos:** `docs/estudios/2026-12-19-expediente-360-programa-roadmap.md` (V2, Inc 21, R6) y `docs/estudios/2026-12-19-clasificacion-organigrama-servicio-civil-investigacion.md` (Parte B y C). Recon del código real (2026-12-21).

## Intención y porqué

El sistema debe regirse por un organigrama que gobierne **quién aprueba** cada trámite. Hoy la `Unidad` es un árbol simple (`PadreId`) sin tipo ni nivel, la jefatura es un solo `JefaturaPersonaId` sin historia (y el admin del front la borra al editar), y no existe ninguna forma de preguntar "¿cuál es la cadena de aprobadores para este trámite, de esta persona, a esta fecha?". El motor `IServicioAprobacionJerarquica` sólo responde *elegibilidad* (sí/no), nunca devuelve la cadena. Inc 21 construye el organigrama "funcional": metadatos de unidad, jefatura con vigencia e historia, suplencia/delegación, una **API de resolución** de la cadena, un **snapshot** de la cadena resuelta para auditoría, y detección de huecos, con un **editor/visor** en el front.

## Objetivos

- Enriquecer `Unidad` con **tipo** (catálogo parametrizable) y **nivel jerárquico**.
- **Jefatura con vigencia e historia** (quién dirigió cada unidad y cuándo), sin desestabilizar a los lectores actuales de `JefaturaPersonaId`.
- **Delegación/suplencia** con fechas (manual) y resolución **consciente de ausencias**: si el titular está de vacaciones/incapacidad vigente, la cadena aplica el suplente.
- **API de resolución** `GET /aprobadores?tramite=&solicitante=&fecha=` que devuelve la cadena ordenada de aprobadores resuelta, reusando el motor existente, marcando huecos y sin auto-aprobación.
- **Snapshot** de la cadena resuelta al aprobar vacaciones y permisos (familias que hoy no guardan nada), para reconstruir "por qué aprobó cada quién" (R6).
- **Detección de huecos** para RRHH: unidades sin jefatura vigente, sin tipo, cadenas que no resuelven.
- Front: admin de unidades enriquecido (tipo/nivel, jefatura con fechas, delegaciones) + **árbol visual** + panel de huecos + visor de cadena.

## No-objetivos (v1) y por qué

- **No** se versiona el árbol creando filas nuevas por versión: `persona`, `nombramiento`, `plaza`, `solicitud_hora_extra`, `aprobador_vacaciones` todas apuntan por FK compuesta a `unidad.id`. La identidad del nodo se mantiene estable; lo que se versiona es la **jefatura** y los metadatos de autoridad encima (R3 del roadmap: no desestabilizar el motor actual).
- **No** se cambia el motor de elegibilidad `EsElegibleAsync` ni la familia B (acciones de personal / horas extra, que ya tienen cadenas fijas por persona y su propio snapshot). La API de resolución es una superficie **aditiva y de sólo lectura**; el gating y las bandejas vigentes siguen igual.
- **No** se jala la jefatura a la plaza (sigue por persona, R3). Plaza-based = refinamiento posterior.

## Anti-objetivos (fuera, diferido con ruling)

Se dejan para un incremento siguiente, anotados en el PR: delegaciones **auto-creadas** desde las boletas de ausencia (v1 sólo *aplica* delegaciones manuales y detecta ausencia al resolver, no crea filas); **editor drag-drop** completo (v1 trae árbol visual + edición inline, no arrastre); unificación de la familia B en la API de resolución; roles de aprobación por tipo de trámite generalizados (`rol_aprobador_unidad` — v1 reusa el `aprobador_vacaciones` existente como única fuente de designados); conflicto de interés/parentesco; escalamiento por SLA; pasos paralelos/informativos.

## Restricciones

- Encoding: en `.cs` y en templates Angular inline (backticks/HTML en `.ts`) sólo entidades `\uXXXX`/HTML, sin tildes/ñ literales. En `.md`/`.json`/`templateUrl` externos, tildes reales.
- Migraciones EF (no EnsureCreated): `backend/src/Gente360.Infraestructura/Migraciones/`, nombre `Inc21Organigrama`. RLS por tabla nueva con el `foreach` estándar (`ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion` + `GRANT` a `gente360_app`). Tablas por institución: `institucion_id`, `HasAlternateKey(Id, InstitucionId)`, FKs compuestas `(xxx_id, institucion_id)` `OnDelete Restrict`.
- Effective-dating fuerte (copiar de `Nombramiento`): `DateOnly VigenciaDesde`, `DateOnly? VigenciaHasta` rango `[desde, hasta)`; `CREATE EXTENSION IF NOT EXISTS btree_gist`; `EXCLUDE USING gist (... daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)`; check `ck_*_rango`. "Vigente a fecha": `desde <= fecha && (hasta == null || hasta > fecha)`. Hoy = `IReloj.HoyCR()`.
- Permiso catálogo global, sembrado en la migración con `INSERT INTO permiso ... ON CONFLICT (recurso, accion) DO NOTHING` y `Down` que limpia `rol_permiso` y `permiso`.
- Multi-tenant "doble barrera": RLS por conexión + filtro explícito `InstitucionId == inst` en cada query EF.
- Pruebas: xUnit + Testcontainers (`PostgresFixture` postgres:17-alpine aplica todas las migraciones con `MigrateAsync`; `FabricaApi` con `EsquemaPrueba` por cabeceras). Subconjunto con `dotnet test backend/tests/Gente360.Pruebas --filter <Clase>`.

## Aproximaciones consideradas

1. **Versionar el árbol completo** (filas nuevas por versión de `Unidad`). Rechazada: 5 tablas más FK a `unidad.id`; obligaría a re-FK a `(unidad_id, version)` en media base y a reescribir el motor. Alto riesgo, contra R3.
2. **Reemplazar el motor de elegibilidad por la nueva API de resolución** (que todo `/aprobar` la consuma). Rechazada para v1: el motor gobierna gating y bandejas vivas de vacaciones/permisos; cambiarlo arriesga romper aprobaciones en producción. Se hará cuando la API esté probada (incremento posterior).
3. **Aditiva, nodo estable, jefatura/delegación versionadas, API de resolución de sólo lectura** (elegida). La identidad de unidad no cambia; jefatura pasa a tabla efectivo-fechada con `JefaturaPersonaId` mantenido como "valor actual" cacheado para no romper lectores; delegación manual con overlay de ausencia; API nueva que compone designados existentes + jefatura vigente + delegación + huecos; snapshot aditivo. Bajo riesgo, entrega el valor del organigrama funcional.

## Diseño

### Entidades y tablas nuevas

- **`TipoUnidad`** (catálogo por institución, parametrizable): `Id`, `InstitucionId`, `Codigo` (max 50), `Nombre` (max 200), `NivelDefault` (int), `Orden` (int), `Activo`. Índice único `(InstitucionId, Codigo)`. Se siembra parametrizable (Junta Directiva, Dirección, Departamento, Unidad, Proceso/Área) como demo; en prod se cargan los reales.
- **`Unidad`** gana: `long? TipoUnidadId` (FK compuesta a `tipo_unidad`), `int NivelJerarquico` (default 0; derivable de la profundidad pero almacenado para consulta/orden). Columnas `tipo_unidad_id`, `nivel_jerarquico`.
- **`JefaturaUnidad`** (efectivo-fechada): `Id`, `InstitucionId`, `UnidadId`, `PersonaId`, `DateOnly VigenciaDesde`, `DateOnly? VigenciaHasta`, `string? Observacion`, `long? RegistradoPor`, `DateTimeOffset FechaCreacion`. EXCLUDE sin solape por `(institucion_id, unidad_id, daterange)`; check `ck_jefatura_unidad_rango`. Es la fuente de verdad de la jefatura con historia. `Unidad.JefaturaPersonaId` se mantiene como **valor actual cacheado** (se actualiza al asignar/cerrar la jefatura vigente a hoy), para que los lectores actuales (`ResolutorDestinatarios`, `GeneradorVencimientos`, `Sembrador`) sigan funcionando sin cambios.
- **`DelegacionAprobacion`** (efectivo-fechada, manual): `Id`, `InstitucionId`, `PersonaDeleganteId`, `PersonaSuplenteId`, `AlcanceDelegacion Alcance` (`Todos` | `PorTramite`), `string? TipoTramite` (cuando `PorTramite`: "vacaciones"|"permisos"|...), `DateOnly VigenciaDesde`, `DateOnly? VigenciaHasta`, `MotivoDelegacion Motivo` (`Vacaciones`|`Incapacidad`|`Permiso`|`Recargo`|`Permanente`), `OrigenDelegacion Origen` (`Manual`; `AutoAusencia` reservado, no se crea en v1), `decimal? LimiteMonto`, `string? Observacion`, `long? RegistradoPor`, `DateTimeOffset FechaCreacion`. Índices por `(institucion_id, persona_delegante_id, vigencia_desde)` y `(institucion_id, persona_suplente_id)`. Sin EXCLUDE (se permiten varias delegaciones por tipo distinto); validación en servicio: no autodelegación (delegante != suplente), rango válido, no dos `Todos` solapadas.
- **`SnapshotCadenaAprobacion`** (aditiva, auditoría, patrón polimórfico `EntidadTipo/EntidadId`): `Id`, `InstitucionId`, `EntidadTipo` (max 50: "vacaciones"|"permisos"), `EntidadId` (long), `DateOnly FechaResolucion`, `string CadenaJson` (la cadena resuelta serializada: lista de pasos con orden, unidadId, rol, personaId titular, personaId efectivo, esSuplente, motivoSalto), `long? RegistradoPor`, `DateTimeOffset FechaCreacion`. Índice `(institucion_id, entidad_tipo, entidad_id)`. Append-only (GRANT SELECT, INSERT).

### Servicio de resolución

Nuevo `IResolutorCadenaAprobacion` (Dominio) + implementación (Infraestructura) que compone, para `(tramite, solicitanteId, fecha)`:

1. Unidad del solicitante = `Persona.UnidadId` (coherente con `EsElegibleAsync`, que usa ese campo; ruling R-21-5).
2. Cadena de jefaturas: jefatura **vigente a la fecha** de la unidad del solicitante (de `JefaturaUnidad`), luego la de cada unidad ancestro, hasta la raíz. Si la plaza/persona que dirige está vacante → subir un nivel (marcar el salto).
3. Designados: `aprobador_vacaciones` de la unidad/ancestros (reusa `IAprobadorVacacionesRepositorio.UnidadesDePersonaAsync` y el árbol como el motor actual).
4. Overlay de delegación/suplencia: para cada aprobador resuelto, si a la fecha tiene una `DelegacionAprobacion` vigente aplicable al trámite, **o** está de vacaciones/incapacidad vigente con una delegación activa, se sustituye por el suplente (se registra titular + efectivo + esSuplente + motivo).
5. Nunca auto-aprobación: si un paso resuelve al propio solicitante, se salta al siguiente nivel y se registra el salto.
6. Huecos: si algún nivel no resuelve a nadie, el paso se marca `SinAprobador` (nunca se pierde en silencio).

Devuelve `CadenaAprobacionResuelta(string Tramite, long SolicitanteId, DateOnly Fecha, IReadOnlyList<PasoCadenaResuelto> Pasos, bool TieneHuecos)` con `PasoCadenaResuelto(int Orden, long? UnidadId, string Rol, long? PersonaTitularId, long? PersonaEfectivaId, bool EsSuplente, string? Nota)`.

### Endpoints (grupo `/organigrama`, recurso nuevo `organigrama`)

- `GET /organigrama/tipos-unidad`, `POST`, `PUT /{id}`, `DELETE /{id}` (baja lógica) — gated `organigrama.gestionar` para escritura, lectura libre autenticada (igual que catálogos).
- `GET /organigrama/arbol` — árbol de unidades con tipo, nivel y jefatura vigente (para el visor).
- `GET /organigrama/unidades/{id}/jefaturas` (historia), `POST /organigrama/unidades/{id}/jefaturas` (asignar con fechas; cierra la vigente si procede y actualiza el cache `JefaturaPersonaId`), `DELETE /organigrama/jefaturas/{id}` (cerrar/anular).
- `GET /organigrama/delegaciones` (por persona o institución), `POST /organigrama/delegaciones`, `DELETE /organigrama/delegaciones/{id}` — gated `organigrama.gestionar`.
- `GET /aprobadores?tramite=&solicitante=&fecha=` — la API de resolución. Gated `organigrama.ver` (o que el actor pueda ver a la persona). `fecha` opcional (default `HoyCR()`).
- `GET /organigrama/huecos` — unidades activas sin jefatura vigente, sin tipo; opcional: personas cuyas cadenas no resuelven. Gated `organigrama.ver`.
- Snapshot: al aprobar **vacaciones** y **permisos** (en sus endpoints `/aprobar` existentes), tras resolver se persiste un `SnapshotCadenaAprobacion` (aditivo, no cambia el flujo). `GET /organigrama/snapshots?entidadTipo=&entidadId=` para leerlo.

Permisos nuevos sembrados en la migración: `organigrama.ver`, `organigrama.gestionar`.

### Frontend

- Extender `features/parametrizacion/catalogos.ts` (o nuevo `features/organigrama/`): editar **tipo/nivel** de unidad; **arreglar el bug** que borra la jefatura al editar (el PUT de unidad ya no toca jefatura; la jefatura se maneja por su propio endpoint con fechas).
- Nueva pantalla `features/organigrama/`: **árbol visual** (nodos con unidad + tipo + jefatura vigente, expandible, CSS/SVG), edición inline de jefatura (asignar persona + fecha), panel de **delegaciones** (alta/baja con fechas), panel de **huecos**, y visor "**ver cadena de aprobadores**" que llama a `GET /aprobadores`.
- API service nuevo `core/api/organigrama.api.ts` (patrón `ApiService`, signals, standalone, OnPush, aliases `@core`/`@features`). Guard `permisoGuard('organigrama.ver')`.

## Lo que queda al implementador

Nombres idiomáticos de variables locales, estructura interna de los componentes Angular, estilos (reusar clases globales `.ph/.tabs/.card/.tbl/.badge/.nota/.btn/.inp`), y el detalle del SVG/CSS del árbol. Las firmas, nombres de tabla/columna, enums, endpoints, permisos y casos de prueba van fijados en el plan.

## Rulings

- **R-21-1** Nodo de unidad estable; se versiona jefatura/autoridad encima, no el árbol. *Costo si mal:* un rediseño de versión total exigiría re-FK; improbable, el nodo estable es suficiente para auditar por fecha.
- **R-21-2** Motor `EsElegibleAsync` y familia B intactos; API de resolución aditiva y de sólo lectura. *Costo si mal:* dos caminos de "quién aprueba" conviven hasta que un incremento futuro los unifique; aceptable y explícito.
- **R-21-3** Jefatura efectivo-fechada con `Unidad.JefaturaPersonaId` como cache del valor vigente a hoy. *Costo si mal:* el cache puede quedar rezagado si una vigencia futura entra sin recomputar; se recomputa al asignar/cerrar y en un repaso diario reusable del patrón de vencimientos.
- **R-21-4** Delegación v1 sólo manual; el resolutor aplica suplencia al detectar ausencia vigente, pero no crea filas automáticas. *Costo si mal:* RRHH debe registrar la delegación; es el comportamiento pedido como mínimo seguro.
- **R-21-5** Unidad del solicitante = `Persona.UnidadId` (coherente con el motor actual), no la del nombramiento vigente. *Costo si mal:* si ambas divergen, la cadena usa la de `Persona`; se documenta y se puede migrar a nombramiento después.
- **R-21-6** Snapshot sólo en vacaciones y permisos (familia A, que hoy no guarda nada); familia B ya tiene sus filas `aprobacion_*`. *Costo si mal:* cobertura parcial de auditoría de cadena; la familia B ya es auditable.
- **R-21-7** Recurso nuevo `organigrama` (ver/gestionar); el CRUD base de unidades sigue bajo `catalogos.editar`. *Costo si mal:* un permiso extra; reversible.
