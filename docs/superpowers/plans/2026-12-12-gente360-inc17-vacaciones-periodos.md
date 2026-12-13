# Incremento 17: Vacaciones por periodos acumulados — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Convertir el saldo de vacaciones en un libro mayor por periodos acumulados (año cumplido, sin caducidad), con boletas de varios tramos y medios días, reintegro por boleta hija y procesos colectivos de la UTH.

**Architecture:** Se materializan los periodos cerrados y se computa el periodo en curso proporcional; un libro de `movimiento_vacaciones` (Consumo/Reintegro, con bandera `Anulado`) deriva el saldo de cada periodo. La boleta pasa a cabecera (`solicitud_vacaciones`) + detalle (`dia_vacaciones`, una o varias filas por día, marcadas con el periodo del que salieron por FIFO). Lógica pura (materialización y FIFO) en el dominio; persistencia transaccional en repos; orquestación en endpoints. Reusa el motor de devengo, feriados y aprobación jerárquica del Inc 4.

**Tech Stack:** .NET 10 Minimal API, EF Core (migraciones) + PostgreSQL con RLS, Angular 22 (standalone, signals, zoneless, OnPush). Pruebas: xUnit (`Gente360.Pruebas`, carpetas `Unidad/` e `Integracion/` con `PostgresFixture`).

**Spec:** `docs/superpowers/specs/2026-12-12-gente360-inc17-vacaciones-periodos-design.md` (extiende `2026-11-30-gente360-inc4-vacaciones-design.md`).

## Global Constraints

- **Migraciones EF Core**, no EnsureCreated. Cada cambio de esquema = una migración; el RLS/GRANT/seed se agregan a mano en el `Up` con `migrationBuilder.Sql(...)`, igual que `20261130045010_Vacaciones.cs`.
- **RLS por institución en toda tabla nueva:** `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`, `GRANT SELECT, INSERT, UPDATE, DELETE ON <t> TO gente360_app`.
- **Claves:** PK `id` identity-always; **AK compuesta `(id, institucion_id)`** en toda tabla a la que otra de dominio apunte; FKs compuestas `(…, institucion_id)` con `HasPrincipalKey(x => new { x.Id, x.InstitucionId })`. Columnas snake_case. Enums `HasConversion<int>()`. Decimales con `HasPrecision`.
- **Encoding:** en strings de C# y en templates (backticks) de Angular, entidades Unicode (`ó`, `ñ`), no tildes directas. En HTML dentro de strings se permiten entidades HTML. Los `.md` llevan tildes reales.
- **Angular 22:** nada de `[(ngModel)]`; usar `[ngModel]="x()" (ngModelChange)="x.set($event)"`. `@if`/`@for`. Alias `@env`, `@core`, `@shared`, `@features`.
- **Antes de recompilar el backend, detener el proceso que corre en :5000** (tarea de fondo del demo), o el build falla por el `.exe` bloqueado.
- **Negativo solo en colectivas.** La boleta individual nunca deja un periodo negativo; su validación es contra el **saldo proyectado a la fecha de inicio** de la boleta.
- **Fracción por fila de `dia_vacaciones`:** cualquier monto positivo (para vaciar saldos fraccionarios de un periodo); la **suma por `(SolicitudId, Fecha)`** es la fracción del día (0.5 o 1.0).
- **Aislamiento + población:** todo acotado por población e institución, reusando `IAlcancePoblacion`, `IServicioAprobacionJerarquica`, `ActorHelper`, `ContextoInstitucionPeticion` como el Inc 4.

## Review Focus

- **Saldo fraccionario no múltiplo de 0.5** (p.ej. 32.33 devengado): el FIFO debe poder vaciarlo a 0 exacto sin dejar residuo ni volverse negativo en el individual → test en Tarea 3 (`AsignadorFifo`).
- **Boleta que cruza el aniversario** (periodo en curso proyectado a la fecha de inicio): la validación proyectada cuenta devengo que a hoy aún no existe → test en Tarea 6.
- **Reintegro parcial repetido** del mismo día (0.5 ahora + 0.5 después) y tope por día (no devolver más de lo consumido) → test en Tarea 7.
- **Colectiva:** funcionario sin saldo → negativo contra el periodo en curso; funcionario sin programa / inactivo / con solape / 0 días hábiles → excluido y reportado; SoD impide incluir/auto-aprobar al generador y a la jefa UTH → tests en Tarea 8.
- **Backfill** de boletas existentes que dejarían negativo a alguien o cuyo `dias_habiles` cambió: tolera y reporta, no aborta, preserva el histórico → test en Tarea 9.

---

### Task 1: Esquema, entidades y migración

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/TipoBoleta.cs`, `TipoMovimiento.cs`, `EstadoProcesoColectivo.cs`, `PeriodoVacaciones.cs`, `DiaVacaciones.cs`, `MovimientoVacaciones.cs`, `ProcesoColectivoVacaciones.cs`, `TramoProcesoColectivo.cs`
- Modify: `backend/src/Gente360.Dominio/Vacaciones/SolicitudVacaciones.cs` (añadir `Tipo`, `BoletaMadreId`, `ProcesoColectivoId`; `DiasHabiles` `int`→`decimal`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets nuevos + `ConfigurarVacaciones`)
- Modify: `backend/src/Gente360.Infraestructura/Vacaciones/SolicitudVacacionesRepositorio.cs` (`ReservadoAsync` → `decimal`), `backend/src/Gente360.Dominio/Vacaciones/ISolicitudVacacionesRepositorio.cs` (firma), `SaldoVacaciones.cs` (`Reservado` `int`→`decimal`), `VacacionesEndpoints.cs` + `vacaciones.api.ts` (`diasHabiles`/`reservado` a `decimal`/`number`) — solo lo mínimo para compilar
- Create: migración `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_VacacionesPeriodos.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesPeriodosEsquemaTests.cs`

**Interfaces:**
- Produces (entidades, para todas las tareas siguientes):
  - `enum TipoBoleta { Madre = 0, Hija = 1 }`
  - `enum TipoMovimiento { Consumo = 0, Reintegro = 1 }`
  - `enum EstadoProcesoColectivo { Borrador = 0, Solicitado = 1, Aprobado = 2, Rechazado = 3, Cancelado = 4 }`
  - `class PeriodoVacaciones { long Id; long InstitucionId; long PersonaId; int AnioOrdinal; DateOnly FechaInicio; DateOnly? FechaFin; decimal Devengado; bool Cerrado; }`
  - `class DiaVacaciones { long Id; long InstitucionId; long SolicitudId; DateOnly Fecha; decimal Fraccion; long PeriodoId; }`
  - `class MovimientoVacaciones { long Id; long InstitucionId; long PeriodoId; long SolicitudId; TipoMovimiento Tipo; decimal Dias; bool Anulado; DateTimeOffset Fecha; long CreadoPor; }`
  - `class ProcesoColectivoVacaciones { long Id; long InstitucionId; string Nombre; EstadoProcesoColectivo Estado; long GeneradoPor; DateTimeOffset FechaCreacion; long? AprobadoPor; DateTimeOffset? FechaResolucion; string? Observacion; List<TramoProcesoColectivo> Tramos = []; }`
  - `class TramoProcesoColectivo { long Id; long InstitucionId; long ProcesoId; DateOnly FechaDesde; DateOnly FechaHasta; }`
  - `SolicitudVacaciones` ahora con `TipoBoleta Tipo = TipoBoleta.Madre; long? BoletaMadreId; long? ProcesoColectivoId; decimal DiasHabiles;`

- [ ] **Step 1: Crear entidades y enums** en `Gente360.Dominio/Vacaciones/` con las firmas de arriba. Modificar `SolicitudVacaciones` (3 campos nuevos + `DiasHabiles` a `decimal`).

- [ ] **Step 2: EF config** en `ConfigurarVacaciones` (Gente360DbContext): añadir DbSets (`PeriodosVacaciones`, `DiasVacaciones`, `MovimientosVacaciones`, `ProcesosColectivosVacaciones`, `TramosProcesoColectivo`) y los `mb.Entity<...>` siguiendo el patrón existente:
  - `periodo_vacaciones`: AK `(Id, InstitucionId)`; FK a `institucion`; FK compuesta a `persona`; `Devengado` `HasPrecision(6,2)`; `Estado`/enums no aplica; índice único `(PersonaId, AnioOrdinal)`.
  - `dia_vacaciones`: FK compuesta a `institucion`; FK compuesta a `periodo_vacaciones` (`HasPrincipalKey(p => new { p.Id, p.InstitucionId })`, `Restrict`); FK a `solicitud_vacaciones` por `(SolicitudId, InstitucionId)`; `Fraccion` `HasPrecision(4,2)`; índice único `(SolicitudId, Fecha, PeriodoId)`.
  - `movimiento_vacaciones`: FK compuestas a `institucion`, `periodo_vacaciones`, `solicitud_vacaciones`; `Tipo` `HasConversion<int>()`; `Dias` `HasPrecision(6,2)`; `Anulado` bool; índice `(InstitucionId, PeriodoId)`.
  - `proceso_colectivo_vacaciones`: AK `(Id, InstitucionId)`; `Estado` `HasConversion<int>()`; FK a `institucion`.
  - `tramo_proceso_colectivo`: FK compuesta a `proceso_colectivo_vacaciones` (Cascade).
  - `solicitud_vacaciones`: añadir `Tipo` `HasConversion<int>()`, `BoletaMadreId`, `ProcesoColectivoId`; `DiasHabiles` `HasPrecision(5,1)`; **AK `(Id, InstitucionId)`** (nueva, para que `dia_vacaciones`/`movimiento_vacaciones` apunten); FK auto-referente `BoletaMadreId`→`solicitud_vacaciones(Id, InstitucionId)` `Restrict`; FK `ProcesoColectivoId`→`proceso_colectivo_vacaciones(Id, InstitucionId)` `Restrict`.

- [ ] **Step 3: Ajustes de compilación mínimos.** `ReservadoAsync` (interfaz + repo) devuelve `decimal` (`SumAsync(x => (decimal?)x.DiasHabiles)`); `SaldoVacaciones.Reservado` pasa a `decimal`; `SaldoDto.Reservado`/`SolicitudDto.DiasHabiles` a `decimal`; en `vacaciones.api.ts` los campos ya son `number` (sin cambio). NO tocar la forma del saldo todavía (eso es Tarea 5).

- [ ] **Step 4: Generar la migración.** Detener el backend en :5000. `dotnet ef migrations add VacacionesPeriodos -p backend/src/Gente360.Infraestructura -s backend/src/Gente360.Api`. Verificar el `Up` generado.

- [ ] **Step 5: Completar la migración a mano** (mismo estilo que `20261130045010_Vacaciones.cs`): el `AlterColumn` de `dias_habiles` a `numeric(5,1)`; los 3 `AddColumn` en `solicitud_vacaciones`; la AK de `solicitud_vacaciones`; y al final del `Up`, el bloque RLS/GRANT para las 5 tablas nuevas y el seed de permisos:
```csharp
foreach (var tabla in new[] { "periodo_vacaciones", "dia_vacaciones", "movimiento_vacaciones", "proceso_colectivo_vacaciones", "tramo_proceso_colectivo" })
{
    migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
    migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
    migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
}
migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('vacaciones','colectiva.generar'),('vacaciones','colectiva.aprobar') ON CONFLICT (recurso, accion) DO NOTHING;");
```
  En el `Down`, revertir el seed y las tablas.

- [ ] **Step 6: Test de esquema** `VacacionesPeriodosEsquemaTests` (patrón `IClassFixture<PostgresFixture>` + `DatosTenant`):
  - `Persiste_dia_con_fraccion_media`: crear institución, persona, programa, periodo, solicitud; insertar un `DiaVacaciones { Fraccion = 0.5m }` y una `SolicitudVacaciones { DiasHabiles = 1.5m }`; releer y `Assert.Equal(0.5m, …)` y `Assert.Equal(1.5m, …)`.
  - `Permisos_colectiva_sembrados`: `Assert.True` de que existen `('vacaciones','colectiva.generar')` y `('vacaciones','colectiva.aprobar')` en `permiso`.

- [ ] **Step 7: Correr** `dotnet build` y los tests nuevos; arreglar hasta verde. Commit: `feat(vacaciones): esquema de periodos, dias, movimientos y proceso colectivo`.

---

### Task 2: `MaterializadorPeriodos` (dominio puro)

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/MaterializadorPeriodos.cs`, `PeriodoCalculado.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/MaterializadorPeriodosTests.cs`

**Interfaces:**
- Produces: `record PeriodoCalculado(int AnioOrdinal, DateOnly FechaInicio, DateOnly? FechaFin, bool Cerrado, decimal Devengado);`
  `static IReadOnlyList<PeriodoCalculado> MaterializadorPeriodos.Materializar(DateOnly fechaBase, IReadOnlyList<TramoVacaciones> tramos, Antiguedad antiguedad)`
- Consumes: `CalculadoraDevengo.DiasPorAnioEn` (Tarea nada; ya existe), `Antiguedad` (`Anios`, `Meses`).

**Reglas:** un `PeriodoCalculado` cerrado por cada año completo `i` en `1..antiguedad.Anios` con `FechaInicio = fechaBase.AddYears(i-1)`, `FechaFin = fechaBase.AddYears(i).AddDays(-1)`, `Cerrado = true`, `Devengado = CalculadoraDevengo.DiasPorAnioEn(tramos, 12*(i-1))`; más **un** periodo en curso `AnioOrdinal = antiguedad.Anios + 1`, `FechaInicio = fechaBase.AddYears(antiguedad.Anios)`, `FechaFin = null`, `Cerrado = false`, `Devengado = Math.Round(DiasPorAnioEn(tramos, 12*antiguedad.Anios) * antiguedad.Meses / 12m, 2, MidpointRounding.AwayFromZero)`. Las fechas son nominales (por `fechaBase + ordinal`); el devengo es la autoridad (vía `antiguedad`, que ya descuenta periodos no computables). `tramos` vacío ⇒ lista solo con el periodo en curso y `Devengado = 0`.

- [ ] **Step 1: Test que falla** `MaterializadorPeriodosTests` (reusar los tramos del `CalculadoraDevengoTests`: 0→10, 60→12, 120→15; `fechaBase = 2020-01-01`):
```csharp
private static readonly List<TramoVacaciones> Tramos =
[ new() { DesdeMeses = 0, DiasHabilesPorAnio = 10 }, new() { DesdeMeses = 60, DiasHabilesPorAnio = 12 }, new() { DesdeMeses = 120, DiasHabilesPorAnio = 15 } ];
private static readonly DateOnly Base = new(2020, 1, 1);

[Fact] public void Tres_anios_tres_meses_da_tres_cerrados_y_uno_en_curso() {
    var ps = MaterializadorPeriodos.Materializar(Base, Tramos, new(3, 3, 0, 0, 0, 0));
    Assert.Equal(4, ps.Count);
    Assert.All(ps.Take(3), p => Assert.True(p.Cerrado));
    Assert.Equal(10m, ps[0].Devengado); Assert.Equal(10m, ps[1].Devengado); Assert.Equal(10m, ps[2].Devengado);
    Assert.False(ps[3].Cerrado); Assert.Null(ps[3].FechaFin);
    Assert.Equal(2.5m, ps[3].Devengado);                 // 10 * 3/12
    Assert.Equal(new DateOnly(2020,1,1), ps[0].FechaInicio);
    Assert.Equal(new DateOnly(2023,1,1), ps[3].FechaInicio);
}
[Fact] public void Suma_de_periodos_igual_a_CalculadoraDevengo() {
    var ant = new Antiguedad(6, 0, 0, 0, 0, 0);
    var ps = MaterializadorPeriodos.Materializar(Base, Tramos, ant);
    Assert.Equal(CalculadoraDevengo.Devengado(Tramos, ant), ps.Sum(p => p.Devengado));  // 62
}
[Fact] public void Sin_tramos_solo_periodo_en_curso_en_cero() {
    var ps = MaterializadorPeriodos.Materializar(Base, [], new(2, 5, 0, 0, 0, 0));
    Assert.Equal(0m, ps.Sum(p => p.Devengado));
}
```
- [ ] **Step 2:** correr, verificar que falla (no existe el tipo).
- [ ] **Step 3:** implementar `MaterializadorPeriodos.Materializar` + `PeriodoCalculado`.
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): materializador de periodos (devengo por periodo)`.

---

### Task 3: `AsignadorFifo` (dominio puro)

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/AsignadorFifo.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/AsignadorFifoTests.cs`

**Interfaces:**
- Produces:
  - `record SaldoPeriodoFifo(long PeriodoId, decimal Disponible, bool EsEnCurso);`
  - `record AsignacionDia(DateOnly Fecha, long PeriodoId, decimal Fraccion);`
  - `record ResultadoFifo(IReadOnlyList<AsignacionDia> Asignaciones, decimal Faltante);`  // Faltante > 0 solo si no se permitió negativo y no alcanzó
  - `static ResultadoFifo AsignadorFifo.Asignar(IReadOnlyList<SaldoPeriodoFifo> periodos, IReadOnlyList<(DateOnly Fecha, decimal Fraccion)> dias, bool permitirNegativo)`

**Reglas:** `periodos` ordenados viejo→nuevo, el en-curso al final (`EsEnCurso = true`). Recorrer `dias` en orden de fecha; por cada día tomar su `Fraccion` de los periodos de adelante hacia atrás **saltando los de `Disponible <= 0`**, restando de cada uno hasta `min(restante, disponible)` (puede ser 0.33) y emitiendo una `AsignacionDia` por trozo. Si se agota el saldo positivo: con `permitirNegativo = true`, el remanente va al **periodo en curso** (el de `EsEnCurso`, aunque quede negativo) en una sola `AsignacionDia`; con `permitirNegativo = false`, no se emite más y se acumula en `Faltante`. Nunca deja negativo un periodo que no sea el en-curso.

- [ ] **Step 1: Test que falla** `AsignadorFifoTests`:
```csharp
private static readonly DateOnly D1 = new(2026,5,10), D2 = new(2026,5,11);

[Fact] public void Un_dia_entero_cabe_en_el_primer_periodo() {
    var r = AsignadorFifo.Asignar([new(1, 3m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
    Assert.Equal(0m, r.Faltante);
    Assert.Equal([new AsignacionDia(D1, 1, 1.0m)], r.Asignaciones);
}
[Fact] public void Dia_se_parte_cuando_el_periodo_no_alcanza() {
    var r = AsignadorFifo.Asignar([new(1, 0.5m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
    Assert.Equal([new AsignacionDia(D1, 1, 0.5m), new AsignacionDia(D1, 2, 0.5m)], r.Asignaciones);
}
[Fact] public void Vacia_saldo_fraccionario_no_multiplo_de_medio() {
    // periodo con 0.33; un dia 1.0 toma 0.33 del primero y 0.67 del siguiente
    var r = AsignadorFifo.Asignar([new(1, 0.33m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
    Assert.Equal([new AsignacionDia(D1, 1, 0.33m), new AsignacionDia(D1, 2, 0.67m)], r.Asignaciones);
}
[Fact] public void Salta_periodo_en_negativo() {
    var r = AsignadorFifo.Asignar([new(1, -2m, false), new(2, 3m, true)], [(D1, 1.0m)], false);
    Assert.Equal([new AsignacionDia(D1, 2, 1.0m)], r.Asignaciones);
}
[Fact] public void Sin_saldo_y_sin_negativo_reporta_faltante() {
    var r = AsignadorFifo.Asignar([new(1, 1m, true)], [(D1, 1.0m), (D2, 1.0m)], false);
    Assert.Equal(1.0m, r.Faltante);
    Assert.Equal([new AsignacionDia(D1, 1, 1.0m)], r.Asignaciones);
}
[Fact] public void Con_negativo_el_faltante_cae_en_el_periodo_en_curso() {
    var r = AsignadorFifo.Asignar([new(1, 1m, false), new(2, 0m, true)], [(D1, 1.0m), (D2, 1.0m)], true);
    Assert.Equal(0m, r.Faltante);
    Assert.Contains(new AsignacionDia(D2, 2, 1.0m), r.Asignaciones);   // el segundo dia entero contra el en-curso (queda -1)
}
```
- [ ] **Step 2:** correr, verificar que falla.
- [ ] **Step 3:** implementar `AsignadorFifo.Asignar` (comparaciones con tolerancia no hacen falta: todo es `decimal`).
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): asignador FIFO de dias a periodos`.

---

### Task 4: Repos de periodos y libro mayor

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/IPeriodoVacacionesRepositorio.cs`, `backend/src/Gente360.Infraestructura/Vacaciones/PeriodoVacacionesRepositorio.cs`
- Modify: `ISolicitudVacacionesRepositorio.cs` + `SolicitudVacacionesRepositorio.cs` (persistir días + movimientos; anular)
- Modify: `backend/src/Gente360.Api/Program.cs` (registrar `IPeriodoVacacionesRepositorio`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/PeriodoVacacionesRepoTests.cs`

**Interfaces:**
- Produces:
  - `IPeriodoVacacionesRepositorio`:
    - `Task<IReadOnlyList<PeriodoVacaciones>> AsegurarAsync(long inst, long personaId, IReadOnlyList<PeriodoCalculado> calculados, CancellationToken ct = default)` — idempotente por `(personaId, AnioOrdinal)`: inserta los cerrados que falten; al periodo que ya existía y ahora está cerrado le fija `FechaFin`/`Devengado`/`Cerrado=true`; asegura la fila del periodo en curso (si no existe, la crea con `Cerrado=false`). Devuelve todas las filas persistidas de la persona, ordenadas por `AnioOrdinal`.
    - `Task<IReadOnlyDictionary<long, (decimal Consumido, decimal Reintegrado)>> MovimientosPorPeriodoAsync(long inst, long personaId, CancellationToken ct = default)` — suma `Dias` de `movimiento_vacaciones` NO anulados, agrupado por `PeriodoId` y `Tipo`.
  - `ISolicitudVacacionesRepositorio` (añadir):
    - `Task<long> CrearConDiasAsync(SolicitudVacaciones s, IReadOnlyList<DiaVacaciones> dias, IReadOnlyList<MovimientoVacaciones> movimientos, long usuarioId, CancellationToken ct = default)` — en una transacción: inserta la solicitud, luego sus días (con `SolicitudId`) y los movimientos (con `SolicitudId`), más bitácora.
    - `Task<IReadOnlyList<DiaVacaciones>> DiasDeAsync(long inst, long solicitudId, CancellationToken ct = default)`
    - `Task AnularMovimientosAsync(long inst, long solicitudId, string accion, long usuarioId, CancellationToken ct = default)` — marca `Anulado=true` los movimientos de esa solicitud y persiste el estado (ya mutado por el endpoint) + bitácora.

- [ ] **Step 1: Tests que fallan** `PeriodoVacacionesRepoTests` (patrón `PostgresFixture`/`DatosTenant`/`CrearContextoApp`):
  - `Asegurar_inserta_cerrados_y_en_curso_idempotente`: llamar `AsegurarAsync` dos veces con los mismos `PeriodoCalculado` (3 cerrados + 1 en curso) y `Assert.Equal(4, …)` filas, sin duplicar; el en curso con `Cerrado=false`.
  - `Asegurar_cierra_el_periodo_que_paso_a_cerrado`: primera llamada con el año N en curso; segunda con el año N ya cerrado ⇒ la fila se actualiza a `Cerrado=true` con su `Devengado`.
  - `MovimientosPorPeriodo_suma_no_anulados`: sembrar movimientos Consumo/Reintegro y uno `Anulado=true`; verificar las sumas por periodo excluyen el anulado.
  - `CrearConDias_persiste_todo_en_transaccion`: `CrearConDiasAsync` con 2 días y 2 movimientos ⇒ `DiasDeAsync` devuelve 2; movimientos presentes.
  - `AnularMovimientos_marca_anulado`: tras `AnularMovimientosAsync`, `MovimientosPorPeriodoAsync` ya no los cuenta.
- [ ] **Step 2:** correr, verificar fallo.
- [ ] **Step 3:** implementar repos; registrar en `Program.cs`.
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): repos de periodos y libro de movimientos`.

---

### Task 5: `SaldoVacacionesServicio` por periodos

**Files:**
- Modify: `backend/src/Gente360.Dominio/Vacaciones/SaldoVacaciones.cs` (nueva forma), `ISaldoVacacionesServicio.cs`, `backend/src/Gente360.Infraestructura/Vacaciones/SaldoVacacionesServicio.cs`
- Modify (consumidores): `VacacionesEndpoints.cs` + `MisVacacionesEndpoints.cs` (`SaldoDto`), `ReportesEndpoints.cs` (si usa `SaldoVacaciones`), `vacaciones.api.ts` + componentes/espec que lean `devengado/reservado/disponible`
- Modify tests existentes: `SaldoVacacionesServicioTests.cs`, `ReportesVacacionesTests.cs`, cualquier otro que arme `new SaldoVacaciones(...)`
- Test: ampliar `SaldoVacacionesServicioTests.cs`

**Interfaces:**
- Produces:
  - `record SaldoPeriodo(int AnioOrdinal, DateOnly FechaInicio, DateOnly? FechaFin, bool Cerrado, decimal Devengado, decimal Consumido, decimal Reintegrado, decimal Disponible);`  // Disponible = Devengado - Consumido + Reintegrado
  - `record SaldoVacaciones(IReadOnlyList<SaldoPeriodo> Periodos, decimal TotalDisponible, bool TienePrograma);`
  - `ISaldoVacacionesServicio.CalcularAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)` (misma firma, nuevo tipo de retorno)
- Consumes: `MaterializadorPeriodos` (T2), `IPeriodoVacacionesRepositorio` (T4), `CalculadoraAntiguedad`, `IPersonaRepositorio`, `IProgramaVacacionesRepositorio`, `IPeriodoNoComputableRepositorio`.

**Lógica:** cargar persona+programa; sin programa ⇒ `new SaldoVacaciones([], 0m, false)`. Con programa: `antiguedad = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, periodosNoComputables)`; `calculados = MaterializadorPeriodos.Materializar(persona.FechaBaseAntiguedad, programa.Tramos, antiguedad)`; `filas = await periodos.AsegurarAsync(...)`; `movs = await periodos.MovimientosPorPeriodoAsync(...)`. Para cada periodo persistido construir `SaldoPeriodo` usando como `Devengado` el **del cálculo** (el en curso es proporcional al `corte`; los cerrados, el congelado de la fila), `Consumido`/`Reintegrado` de `movs`, `Disponible = Devengado - Consumido + Reintegrado`. `TotalDisponible = suma de Disponible`.

- [ ] **Step 1: Reescribir el test existente** `Devengado_al_corte_menos_reservado` a la nueva forma y añadir:
  - `Saldo_por_periodos_tras_consumo`: persona con `FechaBaseAntiguedad = 2020-01-01`, corte `2023-04-01` (3 años, 3 meses, tramos 0→10): esperar 4 periodos, `TotalDisponible = 32.5m`; tras un consumo de 5 (movimiento contra el periodo 1) `TotalDisponible = 27.5m` y `Periodos[0].Consumido = 5m`.
  - `Sin_programa_lista_vacia`: `Periodos` vacío, `TotalDisponible = 0`, `TienePrograma = false`.
- [ ] **Step 2:** correr, verificar fallo (tipo cambió).
- [ ] **Step 3:** implementar la nueva forma; arreglar TODOS los consumidores (endpoints `SaldoDto` ahora expone `IReadOnlyList<SaldoPeriodo> Periodos` + `TotalDisponible`; `vacaciones.api.ts` `SaldoVacaciones` con `periodos[]` + `totalDisponible`). Mantener la lista de solicitudes en el DTO como está.
- [ ] **Step 4:** correr backend + `npm test` del front afectado, verde.
- [ ] **Step 5:** commit `feat(vacaciones): saldo desglosado por periodos acumulados`.

---

### Task 6: Boleta de varios tramos y medios días (creación + reversa)

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs` (DTO `SolicitudAlta`, `CrearSolicitudAsync`, `Resolver`/`cancelar`), `MisVacacionesEndpoints.cs`
- Modify: `vacaciones.api.ts` (`AltaSolicitud`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesSolicitudTests.cs` (ampliar) + casos nuevos

**Interfaces:**
- Produces (DTO de alta nuevo, consumido por front T10):
  - `record DiaAlta(DateOnly Fecha, decimal Fraccion);`  // Fraccion 0.5 o 1.0
  - `record SolicitudAlta(IReadOnlyList<DiaAlta> Dias);`  // reemplaza FechaDesde/FechaHasta
  - `SolicitudDto` añade `IReadOnlyList<DiaAlta> Dias` (los días de la boleta).
- Consumes: `MaterializadorPeriodos`, `AsignadorFifo`, `SaldoVacacionesServicio`, `IPeriodoVacacionesRepositorio`, `CalendarioHabil`, repos de T4.

**Reglas de creación (reemplazan las de rango único del Inc 4):**
- `Dias` no vacío; cada `Fecha` única; cada `Fraccion ∈ {0.5, 1.0}`; cada `Fecha` es día hábil (no fin de semana, no feriado) ⇒ si no, 400.
- `FechaDesde`/`FechaHasta` de la cabecera = min/max de `Dias` (envoltorio para listados).
- No solape: ninguna `Fecha` puede coincidir con un día de otra boleta vigente (Solicitada/Aprobada) de la persona ⇒ 409. (Sustituye `SolapaAsync` por chequeo a nivel de día; mantener método o añadir `SolapaDiasAsync`.)
- Validación de saldo **proyectada a la fecha de inicio** (`corte = min(Dias.Fecha)`): calcular saldo a ese corte; FIFO con `permitirNegativo = false`; si `Faltante > 0` ⇒ 409 "excede el saldo disponible". Sin programa ⇒ 409.
- Persistir con `CrearConDiasAsync`: la solicitud (`Tipo = Madre`), las `DiaVacaciones` (una por `AsignacionDia`), y un `MovimientoVacaciones` Consumo por `AsignacionDia` (agrupables por periodo). `DiasHabiles = suma de fracciones de los Dias`.
- **Reversa:** en `rechazar` y `cancelar`, tras mutar el estado, llamar `AnularMovimientosAsync` (los días quedan como histórico; los movimientos anulados dejan de contar). Mantiene el flujo jerárquico y la SoD del Inc 4.

- [ ] **Step 1: Tests que fallan** (`VacacionesSolicitudTests` ampliado):
  - `Boleta_de_dos_tramos_y_medio_dia_descuenta_fifo`: persona con saldo; crear boleta con días `[(2026-05-11,1.0),(2026-05-12,1.0),(2026-05-20,0.5)]` ⇒ 201, `DiasHabiles = 2.5m`, saldo baja 2.5, días marcados con periodo (via `DiasDeAsync`).
  - `Rechaza_fin_de_semana`: un día que cae sábado ⇒ 400.
  - `Excede_saldo_proyectado_409`: pedir más de lo proyectado a la fecha de inicio ⇒ 409.
  - `Cruza_aniversario_usa_saldo_proyectado`: fecha de inicio después del próximo aniversario ⇒ cuenta el devengo de ese periodo nuevo (caso que a hoy daría 409 pero proyectado pasa).
  - `Cancelar_revierte_movimientos`: crear, cancelar ⇒ saldo vuelve; movimientos anulados.
- [ ] **Step 2:** correr, verificar fallo.
- [ ] **Step 3:** implementar DTO + `CrearSolicitudAsync` nuevo + reversa en rechazar/cancelar; actualizar ambos endpoints y el `SolicitudDto`.
- [ ] **Step 4:** correr, verde (revisar que los tests del Inc 4 que usaban rango único quedaron migrados a `Dias`).
- [ ] **Step 5:** commit `feat(vacaciones): boletas de varios tramos y medios dias con consumo FIFO`.

---

### Task 7: Boleta hija de reintegro

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs` + `MisVacacionesEndpoints.cs` (endpoints de reintegro)
- Modify: `ISolicitudVacacionesRepositorio.cs` + repo (consultas de hijas / reintegros por día)
- Modify: `vacaciones.api.ts`
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesReintegroTests.cs` (nuevo)

**Interfaces:**
- Produces (endpoints):
  - `POST /personas/{id}/vacaciones/{madreId}/reintegro` y `POST /me/vacaciones/{madreId}/reintegro`, body `record ReintegroAlta(IReadOnlyList<DiaAlta> Dias)`. Crea una boleta `Tipo = Hija`, `BoletaMadreId = madreId`, `Estado = Solicitada`.
  - Repo: `Task<decimal> ReintegradoPorDiaAsync(long inst, long madreId, DateOnly fecha, CancellationToken ct)` (suma de fracciones ya reintegradas por hijas no rechazadas).

**Reglas:**
- La madre existe, es `Tipo = Madre` y está `Aprobada`; si no, 404/409.
- Cada `DiaAlta.Fecha` de la hija **existe en la madre** (está en sus `DiaVacaciones`); si no, 400.
- `Fraccion` solicitada por día + lo ya reintegrado de ese día ≤ la fracción que ese día **consumió** en la madre (suma de `DiaVacaciones.Fraccion` de la madre para esa fecha); si no, 409. (Permite 0.5 ahora y 0.5 después; nunca más del día.)
- Guardar la hija como `Solicitada` **sin** mover saldo todavía.
- **Aprobar la hija** (flujo jerárquico del Inc 4, misma `EsElegibleAsync`): por cada día, crear `MovimientoVacaciones` **Reintegro** contra **el/los `PeriodoId` del mismo día en la madre**, repartiendo la fracción reintegrada en proporción a cómo ese día se consumió entre periodos. Subir saldo.
- **Rechazar la hija:** no reintegra nada (no crea movimientos).

- [ ] **Step 1: Tests que fallan** `VacacionesReintegroTests`:
  - `Reintegro_devuelve_al_periodo_exacto`: madre aprobada que consumió un día del periodo 1; hija por ese día; aprobar ⇒ `Periodos[0].Reintegrado` sube y `TotalDisponible` vuelve.
  - `Medio_ahora_medio_despues`: madre con un día 1.0; hija A por 0.5 (aprobada), hija B por 0.5 (aprobada) ⇒ total reintegrado 1.0; una tercera hija por 0.5 ⇒ 409.
  - `No_se_puede_reintegrar_dia_fuera_de_la_madre`: 400.
  - `Rechazo_de_hija_no_reintegra`: aprobar nada; saldo sin cambio.
  - `Reintegro_reparte_proporcional_si_el_dia_estaba_partido`: madre con un día partido 0.5/0.5 entre periodo 1 y 2; reintegrar ese día ⇒ 0.5 a cada periodo.
- [ ] **Step 2:** correr, verificar fallo.
- [ ] **Step 3:** implementar endpoints + repo + lógica de reintegro.
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): boleta hija de reintegro de dias trabajados`.

---

### Task 8: Proceso colectivo de la UTH

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/IProcesoColectivoRepositorio.cs`, `backend/src/Gente360.Infraestructura/Vacaciones/ProcesoColectivoRepositorio.cs`
- Create: `backend/src/Gente360.Api/Endpoints/VacacionesColectivasEndpoints.cs`
- Modify: `Program.cs` (registrar repo + `MapVacacionesColectivas`)
- Create: `vacaciones-colectivas.api.ts` (o ampliar `vacaciones.api.ts`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesColectivasTests.cs` (nuevo)

**Interfaces:**
- Produces (endpoints, todos `RequireAuthorization`):
  - `POST /vacaciones/colectivas` (permiso `vacaciones.colectiva.generar`): body `record ColectivaAlta(string Nombre, IReadOnlyList<TramoAlta> Tramos, IReadOnlyList<long> PersonaIds)`, `record TramoAlta(DateOnly FechaDesde, DateOnly FechaHasta)`. Crea `Borrador`.
  - `POST /vacaciones/colectivas/{id}/solicitar` (mismo permiso, solo el generador): genera las boletas; devuelve `{ generadas: [...], excluidos: [{ personaId, motivo }] }`.
  - `GET /vacaciones/colectivas` y `GET /vacaciones/colectivas/{id}` (ver): listado/detalle con sus boletas y excluidos.
  - `POST /vacaciones/colectivas/{id}/aprobar` y `/rechazar` (permiso `vacaciones.colectiva.aprobar`).

**Reglas:**
- `generar`: valida permiso + población; `PersonaIds` dentro del alcance e institución; tramos válidos. La selección queda en el proceso (`Borrador`).
- `solicitar`: **re-valida** la selección. Para cada persona: días hábiles de los tramos (sin fines de semana/feriados); FIFO con `permitirNegativo = true`. **Excluir y reportar** (no abortar) a quien: no tiene programa, no está `Activo`, tiene boleta que solapa esas fechas, o 0 días hábiles. Por cada incluido, crear boleta `Madre` con `ProcesoColectivoId`, sus días (FIFO, el faltante al periodo en curso ⇒ negativo permitido) y movimientos Consumo. Proceso pasa a `Solicitado`.
- **SoD (decisión del usuario):** el generador no puede estar en `PersonaIds` del proceso que genera (409 al generar/solicitar si su `Usuario.PersonaId` está incluido); al **aprobar**, si la persona ligada del aprobador está entre las boletas del proceso ⇒ 409.
- `aprobar`: permiso `vacaciones.colectiva.aprobar`; el aprobador ≠ generador (409 si es el mismo usuario); todas las boletas del proceso pasan a `Aprobada`; proceso `Aprobado`.
- `rechazar`: boletas `Rechazada` + `AnularMovimientosAsync` de cada una; proceso `Rechazado`.

- [ ] **Step 1: Tests que fallan** `VacacionesColectivasTests`:
  - `Genera_una_boleta_por_funcionario_mismas_fechas`.
  - `Sin_saldo_queda_negativo_contra_periodo_en_curso`: funcionario sin saldo ⇒ su boleta se crea; `TotalDisponible` queda negativo; el periodo en curso negativo.
  - `Excluye_y_reporta_sin_programa_inactivo_solape_y_cero_habiles`: cada caso aparece en `excluidos` con su motivo y no genera boleta.
  - `Generador_no_puede_incluirse` (409) y `Jefa_no_aprueba_proceso_que_la_incluye` (409).
  - `Aprobar_en_bloque_firma_todas` y `Rechazar_revierte_todas`.
- [ ] **Step 2:** correr, verificar fallo.
- [ ] **Step 3:** implementar repo + endpoints + registro; reusar `IAlcancePoblacion`, `ActorHelper`, `IAutorizacion`.
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): procesos colectivos de la UTH con aprobacion en bloque`.

---

### Task 9: Backfill de datos existentes

**Files:**
- Create: migración de datos `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_VacacionesPeriodosBackfill.cs` **o** un servicio idempotente invocado al arranque — elegir según el patrón del proyecto (ver otras migraciones de datos del repo; si no hay, migración con `migrationBuilder.Sql` llamando a un procedimiento no es viable con lógica C#, así que usar un **servicio idempotente** `BackfillVacacionesPeriodos` ejecutado una vez, con dry-run)
- Create: `backend/src/Gente360.Infraestructura/Vacaciones/BackfillVacacionesPeriodos.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/BackfillVacacionesPeriodosTests.cs`

**Interfaces:**
- Produces: `class BackfillVacacionesPeriodos { Task<ReporteBackfill> EjecutarAsync(long inst, bool dryRun, CancellationToken ct); }` con `record ReporteBackfill(int PersonasConPeriodos, int BoletasConvertidas, IReadOnlyList<(long PersonaId, decimal Negativo)> Negativos)`.

**Reglas:**
- Para cada persona con `ProgramaVacacionesId`: materializar y `AsegurarAsync` sus periodos (cerrados + en curso) al día de hoy.
- Convertir cada `solicitud_vacaciones` existente a `Tipo = Madre`; generar sus `DiaVacaciones` (un día hábil por fecha del rango `FechaDesde..FechaHasta`, `Fraccion = 1.0`). Solo `Solicitada`/`Aprobada` asignan FIFO (`permitirNegativo = true` para tolerar) y crean movimientos Consumo; `Rechazada`/`Cancelada` crean días **sin** movimientos.
- **Preservar** `DiasHabiles` histórico (no recalcular).
- **Tolerar y reportar** negativos en `Negativos`; nunca abortar. `dryRun = true` no escribe, solo arma el reporte. Idempotente (no reconvierte boletas que ya tienen días).

- [ ] **Step 1: Tests que fallan** `BackfillVacacionesPeriodosTests`:
  - `Materializa_periodos_y_convierte_boletas`.
  - `Dry_run_no_escribe`.
  - `Idempotente_no_duplica` (correr dos veces).
  - `Reporta_negativos_sin_abortar`.
  - `Rechazadas_sin_movimientos`.
- [ ] **Step 2:** correr, verificar fallo.
- [ ] **Step 3:** implementar; decidir el disparador (servicio invocable; documentar cómo correrlo en QA/prod).
- [ ] **Step 4:** correr, verde.
- [ ] **Step 5:** commit `feat(vacaciones): backfill de periodos y boletas existentes`.

---

### Task 10: Frontend — Mis vacaciones (saldo por periodos + calendario)

**Files:**
- Modify: `frontend/src/app/core/api/vacaciones.api.ts` (nuevos tipos `SaldoVacaciones`/`SaldoPeriodo`, `AltaSolicitud` con `dias[]`, reintegro)
- Modify: `frontend/src/app/features/vacaciones/mis-vacaciones.ts` + `.html` + `.spec.ts`
- Modify: `frontend/src/app/features/expediente/*vacaciones*` si muestra saldo
- Test: `mis-vacaciones.spec.ts`

**Interfaces:**
- Consumes: endpoints de T5 (`/me/vacaciones/saldo` con `periodos[]`+`totalDisponible`), T6 (`POST /me/vacaciones` con `{ dias: [{fecha, fraccion}] }`), T7 (reintegro).

- [ ] **Step 1:** actualizar `vacaciones.api.ts`: `SaldoPeriodo { anioOrdinal; fechaInicio; fechaFin?; cerrado; devengado; consumido; reintegrado; disponible }`, `SaldoVacaciones { periodos: SaldoPeriodo[]; totalDisponible; tienePrograma; solicitudes }`, `AltaSolicitud { dias: { fecha: string; fraccion: number }[] }`, `crearMia`/`crearSolicitudPersona` con el nuevo cuerpo, y `reintegrar(madreId, dias)`.
- [ ] **Step 2: spec que falla** (`mis-vacaciones.spec.ts`, patrón de specs existentes): renderiza la lista de periodos (viejo→nuevo) con el en curso marcado proporcional; arma una boleta con dos días sueltos y un medio día y llama al API con el cuerpo correcto.
- [ ] **Step 3:** implementar el componente: signals para el saldo por periodos y para los días seleccionados; un selector de calendario de **selección múltiple no contigua** con marca de medio día que bloquee fines de semana y feriados (componente propio o librería liviana; mínimo: una grilla mensual navegable). Desde una boleta madre aprobada, acción "Reintegrar días trabajados" que arma la hija marcando días de la madre (puede delegar el detalle a T11).
- [ ] **Step 4:** `npm test` del front afectado + `ng build`; verde.
- [ ] **Step 5:** commit `feat(vacaciones): UI de saldo por periodos y boleta de varios tramos`.

---

### Task 11: Frontend — Reintegro (hija) y bandeja

**Files:**
- Modify: `frontend/src/app/features/vacaciones/mis-vacaciones.*` (diálogo de reintegro) y/o nuevo componente `reintegro-vacaciones.*`
- Modify: `frontend/src/app/features/vacaciones/bandeja-vacaciones.*` (mostrar hijas: a qué madre pertenecen y cuántos días reintegran)
- Test: specs correspondientes

- [ ] **Step 1: spec que falla:** la bandeja distingue boletas madre e hijas; el diálogo de reintegro solo deja marcar días de la madre y respeta el tope por día.
- [ ] **Step 2:** implementar el diálogo de reintegro (lista de días de la madre con su fracción disponible para devolver) y los cambios de bandeja.
- [ ] **Step 3:** `npm test` + `ng build`, verde.
- [ ] **Step 4:** commit `feat(vacaciones): UI de reintegro y bandeja con boletas hijas`.

---

### Task 12: Frontend — Colectivas de la UTH

**Files:**
- Create: `frontend/src/app/features/vacaciones/colectivas-vacaciones.ts` + `.html` + `.spec.ts` (generar) y `aprobar-colectivas-vacaciones.*` (aprobar), o un componente con dos vistas por permiso
- Modify: `frontend/src/app/app.routes.ts` (rutas con `permisoGuard('vacaciones.colectiva.generar')` y `('vacaciones.colectiva.aprobar')`)
- Modify: `vacaciones.api.ts` (cliente de colectivas) + menú/navegación
- Test: specs

- [ ] **Step 1: spec que falla:** armar un proceso (nombre + tramos + selección de funcionarios activos filtrable) muestra el aviso de excluidos y de a quién le quedará negativo; la vista de aprobación lista las boletas y aprueba/rechaza en bloque.
- [ ] **Step 2:** implementar los componentes + cliente API + rutas con guard. Reusar el patrón de selección de personas de otros módulos (p.ej. acciones de personal / horas extra colectivas si existe).
- [ ] **Step 3:** `npm test` + `ng build`, verde.
- [ ] **Step 4:** commit `feat(vacaciones): UI de procesos colectivos de la UTH`.

---

## Notas de ejecución
- Orden recomendado: 1 → 9 backend en secuencia (cada una depende de las interfaces de la anterior), luego 10 → 12 frontend. Las tareas de frontend 10/11/12 son en buena parte independientes entre sí una vez que el backend está.
- Tras el backend, correr la **suite completa** (`dotnet test`) y arreglar los tests del Inc 4 que cambiaron de contrato (saldo y alta de solicitud). Antes de cada build, **detener el backend en :5000**.
- El backfill (Tarea 9) se corre una vez por institución en QA y prod; dejar documentado el disparador.
