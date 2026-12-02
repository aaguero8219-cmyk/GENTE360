# Gente 360 — Incremento 11: Gestión de plazas presupuestadas — plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un maestro de plazas presupuestadas por institución (estructura + presupuesto + historial de
movimientos tipados), con el nombramiento ocupando obligatoriamente una plaza vacante, control de
dotación para RH y vista read-only de plazas para la jefatura.

**Architecture:** Entidades nuevas `Plaza` (estado actual) y `MovimientoPlaza` (historial append-only),
más `Nombramiento.PlazaId` + una restricción de exclusión `btree_gist` que garantiza un solo ocupante
vigente por plaza (ocupación derivada; cerrar el nombramiento libera la plaza sin escritura extra).
Repositorios transaccionales (actualizar plaza + insertar movimiento + bitácora en una tx), endpoints
Minimal API con RLS y doble barrera por institución, y frontend Angular 22 standalone con signals.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL (RLS, rol `gente360_app`),
xUnit + Testcontainers; Angular 22 standalone + signals (zoneless, OnPush), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-02-gente360-inc11-plazas-presupuestadas-design.md`

## Global Constraints

- **Multiinstitución doble barrera:** toda consulta filtra `InstitucionId == inst` **además** de la
  RLS. Toda tabla nueva: RLS habilitada + policy `aislamiento_institucion` + `GRANT` a `gente360_app`;
  clave alterna compuesta `AK_<tabla>_id_institucion_id (id, institucion_id)`; FKs compuestas con
  `principalColumns: ["id","institucion_id"]`, `onDelete: Restrict` (FK a `institucion` = Cascade).
- **Append-only:** `movimiento_plaza` y `bitacora` no reciben `GRANT UPDATE/DELETE`. `Nombramiento`
  sigue append-only; **`CesarAsync` no se modifica**.
- **Enums como `varchar(20)`** vía `.HasConversion<string>().HasMaxLength(20)`.
- **Encoding:** en `.cs`/`.ts` NUNCA acentos/ñ literales — usar `\u00XX`; verificar sobre el blob
  commiteado con AMBOS greps (no-ASCII y `00(e1|e9|f3|f1|ed|fa|da)` sin `\` precedente). `.html`/`.md`/
  `.json`/SQL admiten acentos reales.
- **Angular:** standalone + signals + OnPush + `@if`/`@for`; **nunca `[(ngModel)]`** (usar
  `[ngModel]="x()" (ngModelChange)="x.set($event)"`); rutas eager hijas del shell con
  `permisoGuard('recurso.accion')`; CSS por componente ≤ 8 kB (error) — usar clases globales +
  `style="..."` inline. Token en `localStorage` clave `g360_token`.
- **Permisos exactos nuevos:** `plazas.ver`, `plazas.gestionar` (sembrados por migración con
  `ON CONFLICT (recurso, accion) DO NOTHING`; `Down` borra `rol_permiso` + `permiso`).
- **Build/test con la Api corriendo:** compilar/probar con `--artifacts-path <scratchpad>` o solo los
  proyectos tocados; `dotnet ef migrations add` con startup project = `Gente360.Infraestructura`
  (tiene `Gente360DbContextFactory`). **No matar** el proceso de la Api.
- **Reloj:** fechas de corte/efectivas con `IReloj.HoyCR()`, nunca `DateTime.Now`.

## Review Focus

- **Plaza ocupada por dos personas a la vez:** dos altas concurrentes sobre la misma plaza vacante — el
  EXCLUDE `ex_nombramiento_plaza_ocupacion` debe rechazar la segunda con `PlazaOcupada` (no excepción
  sin mapear). Cubierto en Tarea 4 (prueba de doble ocupación) y Tarea 2 (el constraint existe).
- **Calce que incluye Condición por error:** un interino ocupando una plaza en propiedad debe
  permitirse; el calce valida Unidad+Clase+Jornada y NO Condición. Cubierto en Tarea 4.
- **Fuga entre instituciones:** `GET /plazas`, `/plazas/dotacion` y `/equipo/plazas` nunca devuelven
  plazas de otra institución ni ocupantes de otra. Cubierto en Tareas 6 y 7.
- **Movimiento estructural sobre plaza ocupada:** trasladar/reclasificar/eliminar una plaza con
  ocupante vigente debe dar 409, no corromper el calce. Cubierto en Tarea 3.
- **Liberación al cesar:** cerrar el nombramiento (fijar `VigenciaHasta`) deja la plaza vacante y
  reutilizable sin escritura extra. Cubierto en Tarea 4 (ocupar→cesar→reocupar).

---

### Task 1: Dominio de Plaza, MovimientoPlaza, enums, reglas puras e interfaces

**Files:**
- Create: `backend/src/Gente360.Dominio/Plazas/Plaza.cs`
- Create: `backend/src/Gente360.Dominio/Plazas/MovimientoPlaza.cs`
- Create: `backend/src/Gente360.Dominio/Plazas/Enums.cs` (`EstadoPlaza`, `TipoMovimientoPlaza`)
- Create: `backend/src/Gente360.Dominio/Plazas/ReglasPlaza.cs` (validador puro)
- Create: `backend/src/Gente360.Dominio/Plazas/IPlazaRepositorio.cs` (interface + records de entrada/salida + enum de resultado)
- Test: `backend/tests/Gente360.Pruebas/Unidad/ReglasPlazaTests.cs`

**Interfaces:**
- Produces (lo que consumen tareas posteriores):
  ```csharp
  public enum EstadoPlaza { Activa, Congelada, Eliminada }
  public enum TipoMovimientoPlaza { Creacion, Traslado, Reclasificacion, CambioPresupuesto, Congelamiento, Reactivacion, Eliminacion }

  public class Plaza {
      public long Id; public long InstitucionId;
      public string Numero = ""; public string Clase = ""; public string Jornada = "";
      public long? UnidadId; public Condicion Condicion;           // Condicion: enum existente en Dominio/Expediente
      public string? CategoriaSalarial; public decimal? MontoBase; public string? Partida;
      public EstadoPlaza Estado; public DateTimeOffset FechaCreacion;
  }
  public class MovimientoPlaza {
      public long Id; public long InstitucionId; public long PlazaId;
      public TipoMovimientoPlaza Tipo; public DateOnly Fecha; public string Justificacion = "";
      public long? UnidadId; public string Clase = ""; public string Jornada = ""; public Condicion Condicion;
      public string? CategoriaSalarial; public decimal? MontoBase; public string? Partida; public EstadoPlaza Estado;
      public long? RegistradoPor; public DateTimeOffset FechaCreacion;
  }

  // Validador puro: decide si un movimiento es admisible dado el estado actual y si la plaza esta ocupada.
  public static class ReglasPlaza {
      public static ResultadoReglaPlaza PuedeMover(TipoMovimientoPlaza tipo, EstadoPlaza estadoActual, bool ocupadaVigente);
  }
  public enum ResultadoReglaPlaza { Ok, PlazaEliminada, RequiereVacante, YaCongelada, NoCongelada }

  public enum ResultadoPlaza { Ok, NoEncontrada, NumeroDuplicado, ReglaInvalida, PlazaEliminada, RequiereVacante }
  public sealed record PlazaAltaDatos(string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion, string? CategoriaSalarial, decimal? MontoBase, string? Partida, string Justificacion, DateOnly Fecha);
  public sealed record PlazaDotacionUnidad(long? UnidadId, string Unidad, int Plazas, int Ocupadas, int Vacantes, int Congeladas, decimal MontoAutorizado, decimal MontoOcupado);
  public sealed record PlazaOcupante(long PersonaId, string PersonaNombre, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);
  public interface IPlazaRepositorio { /* firmas completas se fijan en Tarea 3 */ }
  ```

- [ ] **Step 1: Write the failing tests** — `ReglasPlazaTests` con casos (xUnit `[Theory]`):
  - `Traslado`/`Reclasificacion` sobre plaza `Activa` **ocupada** → `RequiereVacante`; **vacante** → `Ok`.
  - `Eliminacion` ocupada → `RequiereVacante`; vacante → `Ok`.
  - `CambioPresupuesto`/`Congelamiento` sobre `Activa` ocupada → `Ok`.
  - Cualquier movimiento sobre `Eliminada` → `PlazaEliminada`.
  - `Congelamiento` sobre `Congelada` → `YaCongelada`; `Reactivacion` sobre `Activa` → `NoCongelada`;
    `Reactivacion` sobre `Congelada` → `Ok`.
- [ ] **Step 2: Run the tests, verify they fail** (tipo/método inexistente).
- [ ] **Step 3: Implement** los enums, entidades, records e interface vacía de repositorio, y
  `ReglasPlaza.PuedeMover` con la tabla de decisión anterior. `Condicion` se importa de
  `Gente360.Dominio.Expediente`.
- [ ] **Step 4: Run the tests, verify they pass.**
- [ ] **Step 5: Commit** (`feat(plazas): dominio, enums y reglas puras`).

---

### Task 2: Migración, DbContext y columna/exclude en nombramiento

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_Plazas.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets `Plazas`,
  `MovimientosPlaza`; método `ConfigurarPlazas`; `PlazaId` en la config de `Nombramiento`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/PlazaEsquemaTests.cs`

**Interfaces:**
- Consumes: entidades/enums de Tarea 1.
- Produces: tablas `plaza`, `movimiento_plaza`; columna `nombramiento.plaza_id` + FK compuesta +
  EXCLUDE `ex_nombramiento_plaza_ocupacion`; permisos `plazas.ver`, `plazas.gestionar`.

- [ ] **Step 1: Write the failing integration test** `PlazaEsquemaTests` (Testcontainers, aplica
  migraciones): (a) insertar dos `plaza` con el mismo `(institucion_id, numero)` viola el índice único;
  (b) dos `nombramiento` con el mismo `plaza_id` y rangos solapados viola `ex_nombramiento_plaza_ocupacion`;
  (c) existen filas `permiso` para `('plazas','ver')` y `('plazas','gestionar')`.
- [ ] **Step 2: Run, verify it fails** (tablas/columna inexistentes).
- [ ] **Step 3: Generar la migración** (`dotnet ef migrations add Plazas` con startup project
  `Gente360.Infraestructura`), y completar el `Up` siguiendo `20261201223206_AccionesPersonal.cs`:
  - Tabla `plaza` (id IdentityAlways, institucion_id, numero, clase, jornada, unidad_id, condicion
    varchar(20), categoria_salarial, monto_base numeric, partida, estado varchar(20), fecha_creacion),
    AK compuesta, FK compuesta a `unidad`, índice único `ux_plaza_institucion_numero (institucion_id, numero)`.
  - Tabla `movimiento_plaza` (campos del snapshot), AK compuesta, FK compuesta a `plaza`.
  - RLS + policy `aislamiento_institucion` + `GRANT SELECT,INSERT,UPDATE,DELETE` a `gente360_app` para
    `plaza`; para `movimiento_plaza` **solo** `GRANT SELECT, INSERT` (append-only).
  - `ALTER TABLE nombramiento ADD COLUMN plaza_id bigint NULL` + FK compuesta a `plaza` +
    `EXCLUDE USING gist (institucion_id WITH =, plaza_id WITH =, daterange(vigencia_desde, vigencia_hasta,'[)') WITH &&) WHERE (plaza_id IS NOT NULL)`.
  - Semilla de permisos `('plazas','ver')` y `('plazas','gestionar')` con `ON CONFLICT DO NOTHING`.
  - `Down`: drop EXCLUDE, FK y columna de `nombramiento`; drop `movimiento_plaza`, `plaza`; borrar
    `rol_permiso`+`permiso` de ambos permisos.
  - `Gente360DbContext`: `ConfigurarPlazas` (enum→string varchar(20), AK, FKs compuestas, índice único,
    `MontoBase` como `numeric(14,2)`), DbSets, y añadir `.Property(n => n.PlazaId)` + relación en la
    config existente de `Nombramiento`.
- [ ] **Step 4: Run the integration test, verify it passes.**
- [ ] **Step 5: Commit** (`feat(plazas): migracion, RLS y ocupacion exclusiva en nombramiento`).

---

### Task 3: PlazaRepositorio — alta, movimientos tipados, listado, detalle y dotación

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Plazas/PlazaRepositorio.cs`
- Modify: `backend/src/Gente360.Dominio/Plazas/IPlazaRepositorio.cs` (fijar firmas)
- Modify: `backend/src/Gente360.Api/Program.cs` (`AddScoped<IPlazaRepositorio, PlazaRepositorio>()`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/PlazaRepositorioTests.cs`

**Interfaces:**
- Consumes: Tarea 1 (entidades), Tarea 2 (esquema), `IReloj`, `IContextoUsuario`/bitácora in-situ.
- Produces (firmas de `IPlazaRepositorio` — las consumen Tareas 6 y 7):
  ```csharp
  Task<(ResultadoPlaza, Plaza?)> CrearAsync(long inst, long? usuarioId, PlazaAltaDatos datos, CancellationToken ct = default);
  Task<ResultadoPlaza> TrasladarAsync(long inst, long? usuarioId, long plazaId, long? unidadId, string justificacion, DateOnly fecha, CancellationToken ct = default);
  Task<ResultadoPlaza> ReclasificarAsync(long inst, long? usuarioId, long plazaId, string clase, string jornada, Condicion condicion, string justificacion, DateOnly fecha, CancellationToken ct = default);
  Task<ResultadoPlaza> CambiarPresupuestoAsync(long inst, long? usuarioId, long plazaId, string? categoria, decimal? monto, string? partida, string justificacion, DateOnly fecha, CancellationToken ct = default);
  Task<ResultadoPlaza> CongelarAsync(...); Task<ResultadoPlaza> ReactivarAsync(...); Task<ResultadoPlaza> EliminarAsync(...);   // (inst, usuarioId, plazaId, justificacion, fecha, ct)
  Task<PlazaPagina> ListarAsync(long inst, FiltroPlazas filtro, DateOnly corte, CancellationToken ct = default);
  Task<PlazaDetalle?> DetalleAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default);
  Task<IReadOnlyList<PlazaDotacionUnidad>> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
  ```
  Records de apoyo: `FiltroPlazas(string? Numero, string? Clase, long? UnidadId, EstadoPlaza? Estado, string? Ocupacion, int Pagina, int Tamano)`, `PlazaFila(... + PlazaOcupante? Ocupante)`, `PlazaPagina(IReadOnlyList<PlazaFila> Items, int Total)`, `PlazaDetalle(Plaza Plaza, PlazaOcupante? Ocupante, IReadOnlyList<MovimientoPlaza> Movimientos)`. `DotacionAsync` acepta `unidades` (null=total) para reuso por Mi equipo.

- [ ] **Step 1: Write failing integration tests** `PlazaRepositorioTests`:
  - `CrearAsync` inserta plaza `Activa` + movimiento `Creacion` + bitácora; número duplicado →
    `NumeroDuplicado`.
  - `TrasladarAsync`/`ReclasificarAsync` sobre vacante → `Ok`, actualiza plaza e inserta movimiento con
    snapshot nuevo; sobre **ocupada** (hay nombramiento vigente con ese `plaza_id`) → `RequiereVacante`,
    sin cambios.
  - `CongelarAsync` ocupada → `Ok` y `Estado=Congelada`; `ReactivarAsync` → `Activa`.
  - `EliminarAsync` vacante → `Eliminada`; sobre `Eliminada` cualquier movimiento → `PlazaEliminada`.
  - `DotacionAsync`: con 2 plazas (1 ocupada, 1 vacante) + 1 congelada → conteos correctos y
    `MontoAutorizado`/`MontoOcupado` correctos; con `unidades` acotado filtra por unidad.
  - **Aislamiento:** `ListarAsync`/`DotacionAsync` de la institución A no ven plazas de B.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `PlazaRepositorio`. Cada escritura: cargar plaza (misma institución) →
  `ReglasPlaza.PuedeMover(tipo, estado, ocupadaVigente)` (ocupación = `VigenteEnAsync`-equivalente sobre
  nombramientos con ese `plaza_id` al corte) → si Ok, mutar la fila `plaza`, insertar `MovimientoPlaza`
  (snapshot) y `Bitacora` (`plaza_<tipo>`), commit en una transacción. `ListarAsync` arma la ocupación
  con un join a nombramientos vigentes; `DotacionAsync` agrupa por unidad. Registrar en `Program.cs`.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(plazas): repositorio transaccional, movimientos y dotacion`).

---

### Task 4: El alta de nombramiento ocupa una plaza vacante

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/Nombramiento.cs` (+ `long? PlazaId`)
- Modify: `backend/src/Gente360.Dominio/Expediente/INombramientoRepositorio.cs` (`ResultadoNombramiento`
  += `PlazaInvalida`, `PlazaOcupada`)
- Modify: `backend/src/Gente360.Infraestructura/Expediente/NombramientoRepositorio.cs` (`CrearAsync`)
- Modify: `backend/src/Gente360.Api/Endpoints/NombramientosEndpoints.cs` (`NombramientoAlta` += `long? PlazaId`; `Validar`; mapeo de resultados)
- Modify: el sembrador Development y los fixtures de prueba que crean nombramientos sin plaza
- Test: `backend/tests/Gente360.Pruebas/Integracion/NombramientoPlazaTests.cs`

**Interfaces:**
- Consumes: Tareas 1-3. Produces: `Nombramiento.PlazaId`; validación de calce/ocupación en el alta.

- [ ] **Step 1: Write failing integration tests** `NombramientoPlazaTests`:
  - Alta con plaza `Activa` que calza (misma Unidad/Clase/Jornada) → `Creado`, `PlazaId` seteado.
  - Alta **sin** `PlazaId` → el endpoint responde 400.
  - Plaza inexistente / `Congelada` / `Eliminada` / que no calza en Unidad/Clase/Jornada →
    `PlazaInvalida` (400).
  - Plaza ya ocupada (otro nombramiento vigente) → `PlazaOcupada` (409).
  - **Condición distinta permitida:** plaza `Condicion=Propiedad`, nombramiento `Condicion=Interino`
    con mismo Unidad/Clase/Jornada → `Creado` (el calce no mira condición).
  - **Liberación:** ocupar → cesar (fijar `VigenciaHasta`) → reocupar la misma plaza con otra persona →
    `Creado`.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `CrearAsync`: dentro de la transacción, si `datos.PlazaId` es null →
  (el endpoint ya lo exige, pero defender igual) `PlazaInvalida`; cargar plaza (misma institución) →
  validar `Estado==Activa` y calce Unidad/Clase/Jornada → `PlazaInvalida`; setear `PlazaId`. Afinar el
  `catch` de `ExclusionViolation` por `PostgresException.ConstraintName`:
  `ex_nombramiento_sin_solape`→`Solapado`, `ex_nombramiento_plaza_ocupacion`→`PlazaOcupada`. Endpoint:
  `NombramientoAlta.PlazaId` obligatorio en `Validar`; mapear `PlazaInvalida`→400, `PlazaOcupada`→409.
  Actualizar el sembrador y los fixtures para provisionar una plaza y pasar su id.
- [ ] **Step 4: Run, verify they pass** (y que la suite de nombramientos/expediente existente queda
  verde tras actualizar fixtures).
- [ ] **Step 5: Commit** (`feat(plazas): el nombramiento ocupa una plaza vacante`).

---

### Task 5: Las acciones de personal ocupan la plaza destino

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/SolicitudAccionPersonal.cs` (+ `long? PlazaIdDestino`)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ISolicitudAccionPersonalRepositorio.cs` (`ResultadoResolucionAccion` += `PlazaInvalidaAlAplicar`, `PlazaOcupadaAlAplicar`)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs` (`AplicarAsync`, `ProponerAsync`)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ReglasMovimiento.cs` (coherencia plaza destino)
- Modify: `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs` (`AccionAlta` += `long? PlazaIdDestino`; mapeo)
- Modify: fixtures de prueba de acciones de personal
- Test: `backend/tests/Gente360.Pruebas/Integracion/AccionPlazaTests.cs`

**Interfaces:**
- Consumes: Tareas 1-4 (mismo patrón de validación de plaza que `CrearAsync`).

- [ ] **Step 1: Write failing integration tests** `AccionPlazaTests`:
  - Proponer+aprobar una acción con `PlazaIdDestino` válida y vacante → `Resuelta`; el nombramiento
    resultante tiene ese `PlazaId`; la plaza de origen (del vigente cerrado) queda vacante.
  - Plaza destino ocupada → `PlazaOcupadaAlAplicar` (409 en `finalizar`), y la transacción revierte
    (el vigente NO queda cerrado).
  - Plaza destino inexistente/inactiva/que no calza → `PlazaInvalidaAlAplicar`.
  - Proponer sin `PlazaIdDestino` cuando el tipo lo requiere → 400.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement.** `SolicitudAccionPersonal.PlazaIdDestino`; `ProponerAsync` lo guarda;
  `ReglasMovimiento` exige plaza destino (ruling §4.2 del diseño). `AplicarAsync`: al crear el nuevo
  `Nombramiento` setear `PlazaId = sol.PlazaIdDestino` y validar (activa + calce) antes de
  `SaveChangesAsync`; afinar el `catch ExclusionViolation` por `ConstraintName`
  (`ex_nombramiento_plaza_ocupacion`→`PlazaOcupadaAlAplicar`, resto→`TraslapeAlAplicar`). Mapear los
  nuevos resultados en `finalizar`. Actualizar fixtures.
- [ ] **Step 4: Run, verify they pass** (suite de acciones de personal existente verde).
- [ ] **Step 5: Commit** (`feat(plazas): las acciones de personal ocupan la plaza destino`).

---

### Task 6: Endpoints RH `/plazas` (lectura + gestión + CSV)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlazasEndpoints.cs` (`MapPlazas`)
- Modify: `backend/src/Gente360.Api/Program.cs` (`app.MapPlazas();`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/PlazasEndpointsTests.cs`

**Interfaces:**
- Consumes: Tarea 3 (`IPlazaRepositorio`), `CsvEscribir` (Inc 7), `RequierePermiso`, `IReloj`.

- [ ] **Step 1: Write failing integration tests** `PlazasEndpointsTests`:
  - `GET /plazas` sin `plazas.ver` → 403; con permiso → 200 y paginado.
  - `POST /plazas` sin `plazas.gestionar` → 403; con permiso → 201/200 y aparece en la lista.
  - Cada `POST /plazas/{id}/{trasladar|reclasificar|presupuesto|congelar|reactivar|eliminar}` con
    `plazas.gestionar` aplica el movimiento (y 409 cuando la regla no se cumple: p. ej. eliminar
    ocupada).
  - `GET /plazas/{id}` devuelve datos + ocupante + historial; `GET /plazas/dotacion` devuelve el
    agregado; `GET /plazas/dotacion.csv` devuelve `text/csv` con cabecera y neutralización de fórmulas.
  - Aislamiento: no se ve ni se modifica una plaza de otra institución (404 en detalle/movimiento).
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `MapPlazas`: un grupo de lectura `.RequierePermiso("plazas","ver")`
  (GET lista/detalle/dotacion/csv) y uno de escritura `.RequierePermiso("plazas","gestionar")` (POST
  crear + movimientos) sobre el mismo prefijo `/plazas`. DTOs de request por movimiento; mapear
  `ResultadoPlaza` a 200/400/404/409. CSV con `CsvEscribir`. Registrar en `Program.cs`.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(plazas): endpoints de RH, dotacion y CSV`).

---

### Task 7: Plazas en "Mi equipo" (jefatura, read-only)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Equipo/IEquipoConsulta.cs` (+ `PlazasAsync`)
- Modify: `backend/src/Gente360.Infraestructura/Equipo/EquipoConsulta.cs` (delegar a `IPlazaRepositorio.DotacionAsync` acotado)
- Modify: `backend/src/Gente360.Api/Endpoints/EquipoEndpoints.cs` (`GET /equipo/plazas`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/EquipoPlazasTests.cs`

**Interfaces:**
- Consumes: Tarea 3 (`DotacionAsync(inst, unidades, corte)`), el `ResolverAsync` de `EquipoEndpoints`
  (Inc 10). Produces: `IEquipoConsulta.PlazasAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default)`.

- [ ] **Step 1: Write failing integration tests** `EquipoPlazasTests`:
  - Jefatura ve solo la dotación de plazas de su población (unidad + descendientes), no de otras
    unidades.
  - Actor sin población (sin nombramiento vigente, no admin) → 403.
  - Admin de institución → ve toda la institución.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `PlazasAsync` (delega a `IPlazaRepositorio.DotacionAsync` con `unidades`);
  `GET /equipo/plazas` reusa el `ResolverAsync` de Inc 10 (`Vacío`→403, total si admin) y pasa
  `IReadOnlySet<long>?` tal cual.
- [ ] **Step 4: Run, verify they pass.**
- [ ] **Step 5: Commit** (`feat(plazas): dotacion de plazas en Mi equipo`).

---

### Task 8: Frontend — módulo RH de plazas

**Files:**
- Create: `frontend/src/app/core/api/plazas.api.ts`
- Create: `frontend/src/app/features/plazas/plazas-tablero.{ts,html,spec.ts}`
- Create: `frontend/src/app/features/plazas/plazas-lista.{ts,html,spec.ts}`
- Create: `frontend/src/app/features/plazas/plaza-detalle.{ts,html,spec.ts}`
- Create: `frontend/src/app/features/plazas/plaza-form.{ts,html,spec.ts}`
- Modify: `frontend/src/app/app.routes.ts` (rutas `plazas`, `plazas/:id`), `frontend/src/app/shared/layout/shell.ts` (ítem "Plazas")

**Interfaces:**
- Consumes: Tarea 6 (endpoints). Patrón: `ApiService` (`get/post/put/descargar`), signals, OnPush,
  `@if`/`@for`, `FormsModule` con `[ngModel]`+`(ngModelChange)`, `mensajeAccion`, `Autorizacion.tienePermiso`,
  clases globales `.kpi/.kv/.kl`, `.card`, `.tbl`, `.ph`, badges `.b-ok/.b-av`, `MotivoFormComponent`.

- [ ] **Step 1: Write failing Vitest specs** (uno por componente): el tablero pinta los KPIs de
  dotación a partir de un `PlazasApi` simulado; la lista pinta filas con badge de estado/ocupación y
  enlace al detalle; el detalle muestra ocupante + historial y **oculta** los botones de movimiento si
  `tienePermiso('plazas.gestionar')` es false; el form valida campos obligatorios antes de `crear`.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** `plazas.api.ts` (métodos de §8 del diseño) y los componentes; rutas eager
  hijas del shell con `permisoGuard('plazas.ver')`; ítem de menú en el grupo "Gestión Humana".
- [ ] **Step 4: Run los specs (verde) y `ng build` de producción** (sin errores de presupuesto CSS).
- [ ] **Step 5: Commit** (`feat(plazas): modulo de RH en el frontend`).

---

### Task 9: Frontend — integración en nombramiento, acción y Mi equipo

**Files:**
- Modify: `frontend/src/app/features/expediente/nombramiento-form.{ts,html,spec.ts}` (selector de plaza)
- Modify: `frontend/src/app/features/acciones-personal/proponer.{ts,html,spec.ts}` (selector de plaza destino)
- Modify: `frontend/src/app/features/equipo/mi-equipo.{ts,html,spec.ts}` (sección read-only de plazas)
- Modify: `frontend/src/app/core/api/plazas.api.ts` (método `vacantes(unidadId?, clase?)`), `frontend/src/app/core/api/equipo.api.ts` (método `plazas()`)

**Interfaces:**
- Consumes: Tareas 4, 5, 7, 8.

- [ ] **Step 1: Write failing Vitest specs:** `nombramiento-form` incluye `PlazaId` en el DTO y al
  elegir una plaza prellena Clase/Jornada/Unidad; `proponer` incluye `PlazaIdDestino`; `mi-equipo`
  pinta la tarjeta/sección "Plazas de mi equipo" a partir de `EquipoApi.plazas()` y maneja 403 con el
  patrón existente (`sinEquipo`).
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** los selectores de plaza (lista de vacantes activas que calzan) y la sección
  read-only de plazas en Mi equipo; `plazas.api.ts` gana `vacantes(...)`, `equipo.api.ts` gana `plazas()`.
- [ ] **Step 4: Run los specs (verde) y `ng build` de producción.**
- [ ] **Step 5: Commit** (`feat(plazas): seleccion de plaza en nombramiento/accion y vista en Mi equipo`).

---

## Despliegue
`docs/despliegue-inc11.md`: aplicar la migración (2 tablas + columna/exclude en nombramiento + 2
permisos) a Development; en operación a QA/prod; otorgar `plazas.ver`/`plazas.gestionar` al rol de RH;
backfill de plazas para los nombramientos vigentes sin plaza (script). Rollback: `Down` de la migración
+ retirar rutas/menú.
