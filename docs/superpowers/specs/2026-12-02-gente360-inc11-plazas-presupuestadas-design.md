# Gente 360 — Incremento 11: Gestión de plazas presupuestadas — diseño

**Fecha:** 2026-12-02
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan (`docs/superpowers/plans/2026-12-02-gente360-inc11-plazas-presupuestadas.md`)

## 1. Intención y por qué

Dar a RH el **maestro de plazas presupuestadas**: la lista de puestos que el presupuesto autoriza
por unidad (número de plaza, clase, jornada, condición presupuestaria, categoría/monto y partida),
con su **estado de vida** (activa / congelada / eliminada) y su **ocupación** real (quién la ocupa
hoy, o si está vacante). Cada **nombramiento pasa a ocupar una plaza vacante**: al nombrar se valida
que la plaza exista, esté activa, calce con el nombramiento y esté vacante; al cerrar el nombramiento
la plaza vuelve a quedar vacante. Las modificaciones de la plaza son **movimientos tipados con
historial** append-only (crear, trasladar, reclasificar, cambiar presupuesto, congelar, reactivar,
eliminar). RH gestiona y ve el **control de dotación** (plazas vs. ocupadas vs. vacantes, y
presupuesto autorizado vs. ocupado); la **jefatura ve las plazas de su población en solo lectura**
dentro de "Mi equipo". Es la base estructural y presupuestaria para un futuro módulo de planillas.

Decisiones del usuario: (1) **enlace obligatorio y validado** nombramiento↔plaza (toca el alta de
nombramientos y Acciones de personal); (2) la plaza lleva **información presupuestaria** (categoría/
monto + partida); (3) mantenimiento por **movimientos tipados + historial** append-only; (4) **RH
gestiona + jefatura ve en solo lectura** sus plazas en Mi equipo.

## 2. Modelo de dominio

### 2.1 Plaza (maestro — estado actual)
Entidad nueva `Plaza` (tabla `plaza`, con RLS + clave alterna compuesta `(id, institucion_id)`, como
el resto). Campos:

- `Id` (long, identity), `InstitucionId` (long).
- `Numero` (string, obligatorio) — número de plaza presupuestaria; **único por institución**
  (índice único `(institucion_id, numero)`).
- `Clase` (string, obligatorio) — clase de puesto (string libre, en paridad con `Nombramiento.Clase`).
- `Jornada` (string, obligatorio) — en paridad con `Nombramiento.Jornada`.
- `UnidadId` (long?, FK compuesta a `unidad`) — unidad a la que pertenece la plaza.
- `Condicion` (enum `Condicion` existente: Propiedad/Interino/Confianza/PlazoFijo) — **naturaleza
  presupuestaria** de la plaza (p. ej. "plaza en propiedad").
- `CategoriaSalarial` (string?) — categoría (p. ej. "Profesional de Servicio Civil 2").
- `MontoBase` (decimal?) — monto base mensual presupuestado (para el agregado de dotación
  presupuestaria).
- `Partida` (string?) — partida presupuestaria.
- `Estado` (enum nuevo `EstadoPlaza`: **Activa, Congelada, Eliminada**) — estado de vida.
- `FechaCreacion` (DateTimeOffset).

La fila `plaza` guarda el **estado actual** (desnormalizado) para consultas y restricciones rápidas.

### 2.2 MovimientoPlaza (historial append-only)
Entidad nueva `MovimientoPlaza` (tabla `movimiento_plaza`, RLS + AK compuesta + FK compuesta a
`plaza`). Cada cambio de una plaza inserta un movimiento inmutable (snapshot del estado **después**
del movimiento), en la misma transacción que actualiza la fila `plaza`:

- `Id`, `InstitucionId`, `PlazaId` (FK compuesta).
- `Tipo` (enum nuevo `TipoMovimientoPlaza`: **Creacion, Traslado, Reclasificacion, CambioPresupuesto,
  Congelamiento, Reactivacion, Eliminacion**).
- `Fecha` (DateOnly) — fecha efectiva del movimiento (default `IReloj.HoyCR()`).
- `Justificacion` (string, obligatorio).
- Snapshot después del movimiento: `UnidadId?`, `Clase`, `Jornada`, `Condicion`, `CategoriaSalarial?`,
  `MontoBase?`, `Partida?`, `Estado`.
- `RegistradoPor` (long?, usuario), `FechaCreacion` (DateTimeOffset).

El historial es append-only (el rol de app no tiene UPDATE/DELETE sobre `movimiento_plaza`; igual que
bitácora). Reconstruye el estado de la plaza en cualquier punto.

### 2.3 Ocupación (enlace con Nombramiento)
La ocupación **no es una tabla nueva**: se modela sobre el `Nombramiento`, que ya es append-only con
rango de vigencia `[VigenciaDesde, VigenciaHasta)`.

- `Nombramiento` gana `PlazaId` (long?, FK compuesta a `plaza`). Columna **nullable** (los
  nombramientos históricos previos a este incremento quedan con `null`), pero **obligatoria en toda
  alta nueva** (ver §4).
- **Una plaza tiene a lo sumo un ocupante vigente a la vez**, garantizado por una restricción de
  exclusión nueva sobre `nombramiento`, con el mismo patrón `btree_gist` ya usado para persona:
  ```sql
  ALTER TABLE nombramiento ADD CONSTRAINT ex_nombramiento_plaza_ocupacion
      EXCLUDE USING gist (
          institucion_id WITH =,
          plaza_id WITH =,
          daterange(vigencia_desde, vigencia_hasta, '[)') WITH &&)
      WHERE (plaza_id IS NOT NULL);
  ```
- **Ocupación derivada**: "plaza ocupada hoy" = existe un nombramiento con ese `plaza_id` vigente a la
  fecha de corte; "vacante" = ninguno. No se guarda un flag de ocupación en `plaza` (evita que se
  desincronice). **Cerrar el nombramiento (fijar `VigenciaHasta`) libera la plaza automáticamente** —
  no requiere escritura adicional; por eso `CesarAsync` **no cambia**.

## 3. Reglas e invariantes (rulings)

1. **Calce = Unidad + Clase + Jornada** (NO Condición). Al ocupar una plaza, el nombramiento debe
   tener la misma `UnidadId`, `Clase` y `Jornada` que la plaza. La **Condición NO entra en el calce**:
   en el sector público una plaza en propiedad puede estar ocupada por un interino; el nombramiento
   lleva su propia condición, independiente de la de la plaza. *(A confirmar con IFAM.)*
2. **Alta obligada a plaza activa y vacante.** Toda alta de nombramiento (directa o por aplicación de
   una acción de personal) exige `PlazaId`; la plaza debe existir en la institución, estar `Activa`
   (no Congelada ni Eliminada) y calzar; la vacante la garantiza el EXCLUDE (atómico, sin carreras).
3. **Movimientos estructurales exigen plaza vacante.** `Traslado` (cambia Unidad) y `Reclasificacion`
   (cambia Clase/Jornada) solo se permiten si la plaza **no tiene ocupante vigente**, para no romper el
   calce del ocupante (cuyo nombramiento es inmutable). `CambioPresupuesto` (categoría/monto/partida) y
   `Congelamiento` se permiten ocupada o vacante. `Eliminacion` solo si vacante. *(A confirmar.)*
4. **Congelar** pone `Estado=Congelada`: bloquea **nuevas** ocupaciones; el ocupante vigente (si lo
   hay) continúa hasta que se cierre su nombramiento. `Reactivar`: Congelada→Activa.
5. **Eliminar** es terminal y **soft** (`Estado=Eliminada`): nunca se borra la fila (auditoría). Una
   plaza Eliminada no admite más movimientos salvo lectura.
6. **Sin plaza no hay dato presupuestario en el nombramiento.** El monto/categoría viven en la plaza,
   no en el nombramiento (el nombramiento solo referencia la plaza).
7. **Doble barrera** multiinstitución: toda consulta filtra `InstitucionId == inst` además de la RLS.
8. **Encoding:** en `.cs`/`.ts` nunca acentos/ñ literales (`\u00XX`), verificado sobre el blob
   commiteado con ambos greps. `.md`/`.json`/SQL con acentos reales.

## 4. Impacto en flujos existentes (lo que "toca")

### 4.1 Alta directa de nombramiento
- `INombramientoRepositorio`:
  - `enum ResultadoNombramiento` gana `PlazaInvalida` (no existe / no activa / no calza) y
    `PlazaOcupada` (vacante perdida).
  - `Nombramiento` (entidad) gana `PlazaId` (long?).
- `NombramientoRepositorio.CrearAsync`: dentro de la transacción existente, **antes** de insertar:
  cargar la plaza (misma institución); validar `Estado==Activa` y calce (Unidad/Clase/Jornada) → si no,
  `PlazaInvalida`; setear `datos.PlazaId`. El `catch ExclusionViolation` se **afina por
  `ConstraintName`**: `ex_nombramiento_sin_solape` → `Solapado`; `ex_nombramiento_plaza_ocupacion` →
  `PlazaOcupada`.
- Endpoint `POST /personas/{id}/nombramientos`: `NombramientoAlta` gana `long? PlazaId` **obligatorio**;
  `Validar(...)` lo exige; mapear los nuevos resultados a 409/400 con mensaje claro.

### 4.2 Acciones de personal (aplicación)
- `SolicitudAccionPersonal` y `AccionAlta` ganan `PlazaIdDestino` (long?). Para `Traslado`/`Ascenso`/
  `Reasignacion` la plaza destino puede diferir de la de origen; para `CambioJornada`/`CambioCondicion`/
  `Prorroga` normalmente es la misma plaza (ruling: se exige plaza destino en todos salvo que una regla
  diga lo contrario; `ReglasMovimiento` valida coherencia). La plaza destino se exige igual que en el
  alta directa.
- `SolicitudAccionPersonalRepositorio.AplicarAsync`: al crear el nuevo `Nombramiento` (ya en la
  transacción abierta por `AprobarAsync`) setear `PlazaId = sol.PlazaIdDestino` y validar la plaza
  (activa + calce) antes de insertar; el cierre del vigente libera su plaza automáticamente. Nuevos
  valores de `ResultadoResolucionAccion`: `PlazaInvalidaAlAplicar`, `PlazaOcupadaAlAplicar`, mapeados en
  el endpoint `finalizar`.
- Frontend `proponer`: selector de plaza destino (plazas vacantes activas que calcen con la unidad/
  clase destino), que prellena y envía `PlazaIdDestino`.

### 4.3 Pruebas existentes
Las pruebas que hoy crean nombramientos/acciones sin plaza se actualizan para **provisionar una plaza
y enlazarla** (helper de fixtures). Es consecuencia directa del enlace obligatorio.

### 4.4 Migración de datos existente (operativo)
La columna nace nullable, así que los nombramientos históricos no se rompen. Para que el maestro
refleje la realidad se documenta un **backfill** (crear una plaza por cada nombramiento vigente sin
plaza y enlazarla); en Development lo hace el sembrador/el script de demo. No es parte del build de la
app; se anota en el runbook.

## 5. API nueva

### 5.1 Módulo RH — grupo `/plazas` (auth)
Lecturas gateadas con `plazas.ver`, escrituras con `plazas.gestionar` (dos grupos sobre el mismo
prefijo, como permite `RequierePermiso`):

- `GET /plazas?numero=&clase=&unidadId=&estado=&ocupacion=&pagina=&tamano=` → página de plazas con su
  ocupación derivada (ocupante vigente al corte, o vacante).
- `GET /plazas/{id}` → detalle: datos actuales + ocupante vigente (persona) + **historial de
  movimientos**.
- `GET /plazas/dotacion` → agregado institucional: por unidad y por clase → `{ plazas, ocupadas,
  vacantes, congeladas }` + presupuesto `{ montoAutorizado, montoOcupado }`.
- `GET /plazas/dotacion.csv` → export CSV (reusa `CsvEscribir` de Inc 7, con neutralización de
  fórmulas).
- `POST /plazas` → crear plaza (movimiento `Creacion`).
- `POST /plazas/{id}/trasladar` → `Traslado` (nueva `UnidadId` + justificación).
- `POST /plazas/{id}/reclasificar` → `Reclasificacion` (nueva Clase/Jornada + justificación).
- `POST /plazas/{id}/presupuesto` → `CambioPresupuesto` (categoría/monto/partida + justificación).
- `POST /plazas/{id}/congelar` · `POST /plazas/{id}/reactivar` · `POST /plazas/{id}/eliminar` (cada uno
  con justificación).

Cada escritura: valida la regla (estados/ocupación), actualiza `plaza`, inserta `MovimientoPlaza` +
bitácora, en una transacción. 409 si la regla no se cumple (ocupada, eliminada, etc.).

### 5.2 Jefatura read-only — `GET /equipo/plazas` (en el grupo `/equipo`, `personas.ver`)
- `IEquipoConsulta` gana `PlazasAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, ct)`
  → dotación de plazas acotada a la población del actor (mismo `ResolverAsync` de Inc 10; `Vacío`→403).
- Devuelve el agregado (plazas/ocupadas/vacantes por unidad) + lista de plazas de su población, **solo
  lectura** (sin botones de movimiento).

## 6. Permisos (nuevos, sembrados por migración)
- `plazas.ver` — ver plazas, detalle, historial y dotación (módulo RH).
- `plazas.gestionar` — crear plazas y registrar movimientos.
Semilla `INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`; `Down` borra `rol_permiso` + `permiso`.
La jefatura usa su `personas.ver` existente para la vista read-only en Mi equipo (no necesita permiso
nuevo).

## 7. Base de datos (migración)
Una migración nueva (startup project = Infraestructura, por el `IDesignTimeDbContextFactory`):
1. Tabla `plaza` (RLS + AK compuesta + FK compuesta a unidad + índice único `(institucion_id, numero)`
   + `estado`/`condicion` como `varchar(20)`).
2. Tabla `movimiento_plaza` (RLS + AK compuesta + FK compuesta a plaza; sin UPDATE/DELETE para el rol
   de app → append-only).
3. `ALTER TABLE nombramiento ADD COLUMN plaza_id bigint NULL` + FK compuesta a plaza + el EXCLUDE
   `ex_nombramiento_plaza_ocupacion` (btree_gist ya habilitado).
4. Semilla de `plazas.ver` y `plazas.gestionar`.
`Down` revierte en orden inverso (drop EXCLUDE/FK/columna, drop tablas, borrar permisos).
Registro en `Gente360DbContext` con un método `ConfigurarPlazas` nuevo (enum→string, AK, FKs, índice).

## 8. Frontend (Angular 22)
- `core/api/plazas.api.ts`: `lista(filtro)`, `detalle(id)`, `dotacion()`, `descargarDotacion()`,
  `crear(dto)`, `trasladar/reclasificar/presupuesto/congelar/reactivar/eliminar(id, dto)`. DTOs como
  interfaces. Para "Mi equipo", `EquipoApi` gana `plazas()`.
- `features/plazas/` (componentes standalone sueltos, OnPush, signals, `@if`/`@for`, `FormsModule` con
  `[ngModel]`+`(ngModelChange)`, nunca `[(ngModel)]`):
  - `plazas-tablero` — KPIs de dotación (plazas, ocupadas, vacantes, congeladas, monto autorizado/
    ocupado) + tablas por unidad y por clase + botón "Descargar CSV"; clases globales `.kpi/.kv/.kl`,
    `.card`, `.tbl`, `.ph`.
  - `plazas-lista` — lista filtrable con badges de estado/ocupación; enlace al detalle; ocupante
    enlazado a `/personas/:id` (RouterLink).
  - `plaza-detalle` — datos + ocupante + **historial de movimientos** (tabla) + acciones
    (trasladar/reclasificar/presupuesto/congelar/reactivar/eliminar) visibles solo con
    `plazas.gestionar` (`Autorizacion.tienePermiso`); formularios de movimiento inline; reusa
    `MotivoFormComponent` (`@features/atestados/motivo-form`) donde basta justificación.
  - `plaza-form` — alta de plaza.
  - Manejo de errores con `mensajeAccion` (403/409).
- **Integración en flujos existentes**: `features/expediente/nombramiento-form` gana un **selector de
  plaza** (vacantes activas de la unidad) que prellena Clase/Jornada/Unidad y envía `PlazaId`;
  `features/acciones-personal/proponer` gana selector de **plaza destino** que envía `PlazaIdDestino`.
- **Mi equipo** (`features/equipo/mi-equipo`): sección/tarjeta read-only "Plazas de mi equipo"
  (dotación por unidad), alimentada por `GET /equipo/plazas`; sin acciones.
- Rutas (`app.routes.ts`, eager, hijas del shell): `plazas` (tablero+lista, `permisoGuard('plazas.ver')`),
  `plazas/:id` (detalle, `permisoGuard('plazas.ver')`).
- Shell (`shared/layout/shell.ts`): ítem `{ t: 'Plazas', i: 'rep', ruta: '/plazas', permiso: 'plazas.ver' }`
  en el grupo "Gestión Humana".

## 9. No-objetivos (explícitos)
- **Sin planillas ni cálculo salarial.** La plaza lleva categoría/monto como dato estructural; el
  cálculo de planilla es un incremento posterior.
- **Sin catálogo rígido de clases.** `Clase`/`Jornada` siguen siendo strings (en paridad con
  nombramiento); el catálogo `ClasePuesto` existente puede alimentar un `datalist` en el front, pero no
  se vuelve FK dura en v1.
- **Sin reasignación retroactiva** del ocupante al mover la plaza (los nombramientos son inmutables;
  por eso los movimientos estructurales exigen vacante).
- **Sin flujo de aprobación** para movimientos de plaza (los hace RH con su permiso; la aprobación de
  creación/supresión de plazas por presupuesto es un posible follow-up).
- **No se toca `IReportesConsulta`** (Inc 7) ni `CesarAsync`.

## 10. Rulings a confirmar con IFAM
1. Calce = Unidad+Clase+Jornada; la Condición del ocupante es independiente de la de la plaza (interino
   en plaza en propiedad). 
2. Movimientos estructurales (traslado/reclasificación) y eliminación solo con plaza vacante.
3. Dos permisos nuevos: `plazas.ver` (incluye dotación) y `plazas.gestionar` (movimientos).
4. `PlazaId` obligatorio en toda alta nueva de nombramiento y en la plaza destino de las acciones de
   personal; columna nullable solo para datos históricos; backfill operativo documentado.
5. Monto/categoría/partida viven en la plaza; el nombramiento solo referencia la plaza.

## 11. Despliegue
- **Con migración** (3 objetos + 2 permisos): aplicar a Development y, en operación, a QA/prod; otorgar
  `plazas.ver`/`plazas.gestionar` al rol de RH. Backfill de plazas para nombramientos vigentes
  (script). Runbook `docs/despliegue-inc11.md`.
