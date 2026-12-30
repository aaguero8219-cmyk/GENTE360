# Motor de cálculo de planilla (Inc 35) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Precálculo de planilla por persona y periodo: bruto, rebajas de ley, otras rebajas (pensión, embargos, voluntarias) con doble control y carga por archivo, y neto, explicado línea por línea, sin pagar.

**Architecture:** Un motor puro en `Gente360.Dominio/Planillas/Motor` (sin BD, sin reloj) recibe `InsumosPersona` + `ParametrosPeriodo` + `PeriodoPago` y devuelve `ResultadoCalculo`. En `Infraestructura` un armador lee todo lo necesario (Inc 32/33/34, carrera, asistencia) y un worker procesa la corrida persona por persona. Las rebajas de la persona son un insumo propuesto más del Inc 33 (`RebajoPersona`), ligado a un concepto de naturaleza `Rebajo` con su `ClaseRebajo`.

**Tech Stack:** .NET 10 Minimal API, EF Core + Npgsql (PostgreSQL con RLS), xUnit + Testcontainers, Angular 22 (standalone, signals, Vitest).

**Spec:** `docs/superpowers/specs/2026-12-30-motor-planilla-inc35-design.md` (manda sobre este plan). Base técnica: `docs/superpowers/specs/2026-12-25-planillas-entrega1-design.md` §«Motor de cálculo» y §«Casos de referencia». Por encima de ambos: `docs/superpowers/specs/2026-12-28-unificacion-nomina-planillas-design.md`.

## Global Constraints

- **Precondición de ejecución:** el Inc 34 (`origin/feat/estructura-salarial-inc34`) debe estar en `origin/main`. Antes de la Tarea 1: `git fetch && git merge origin/main` en la rama `feat/motor-planilla-inc35`; si el Inc 34 aún no está en `main`, no se empieza.
- Todo `dotnet ef` lleva `--context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`; compilar antes (con `--no-build` sale el binario viejo).
- Tablas de `planilla`: `institucion_id`, política `aislamiento_institucion`, `HasAlternateKey(Id, InstitucionId)`, hijos por FK compuesta `(x_id, institucion_id)`, `UseIdentityAlwaysColumn()`, snake_case, enums `HasConversion<string>().HasMaxLength(n)`; RLS/CHECK/triggers/GRANT por `migrationBuilder.Sql(...)`. `GRANT SELECT, INSERT, UPDATE` a `gente360_app`, **nunca DELETE**. Toda tabla nueva en `NoFugaTests.TablasSinSembrar` (o sembrada).
- Montos `numeric(18,2)`, tasas `numeric(9,6)`. Redondeo: dos decimales, `MidpointRounding.AwayFromZero`, **en cada línea**; todo total = suma de líneas ya redondeadas. Cada tasa de carga es su propia línea.
- Mes comercial de 30 días (spec §7.2): el día 31 no cuenta; un tramo que llega al último día de febrero cuenta hasta el 30; un mes completo = 30.
- Permisos (recurso reservado `planilla`, sin permisos nuevos): lanzar/anular corrida, proponer rebajas, cargar lote = `calcular`; aprobar/rechazar rebajas y lotes = `revisar` y **otra persona**; ver todo = `ver`; concepto con clase = `configurar` (aprueba `revisar`).
- Bitácora: nunca montos. Mensajes de alerta y de error de lote: nunca montos.
- Strings de C# y templates `.ts` sin tildes ni ñ (escapes `\u00f3` o entidades HTML). Angular: `@if/@for`, signals, OnPush, nunca `[(ngModel)]`.
- Ninguna pantalla ofrece pagar.
- Tests backend: `dotnet test backend/tests/Gente360.Pruebas --filter "..." -- xUnit.MaxParallelThreads=2`.
- Commits: mensaje en español sin tildes, trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Persona con nombramientos que empiezan y terminan dentro del periodo** (dos tramos de nombramiento distintos, uno cesa el 10 y otro inicia el 20): días 10 + 11 = 21, una sola renta. → prueba en Tarea 1.
2. **Rebaja aprobada cuya vigencia termina a mitad del periodo**: se prorratea por días como cualquier tramo, no se cobra completa. → prueba en Tarea 3.
3. **Lote con la misma persona y concepto repetidos en dos filas**: ambas filas válidas generan dos rebajas (puede haber dos créditos), pero una fila idéntica en todo se marca como error `fila_duplicada`. → prueba en Tarea 5.
4. **Corrida lanzada mientras alguien aprueba una rebaja**: la corrida usa la foto de insumos que leyó (huella guardada); recalcular crea otra corrida y la anterior queda `Sustituida`. → prueba en Tarea 7.
5. **Persona sin cuenta y con neto cero por rebajas**: alerta `cuenta_ausente`, neto 0,00, sin error. → prueba en Tarea 3.

---

### Task 1: Motor — tipos, días, tramos y bruto

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Motor/InsumosPersona.cs`, `ParametrosPeriodo.cs`, `ResultadoCalculo.cs`, `DiasComerciales.cs`, `MotorPlanilla.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/Planillas/MotorBrutoTests.cs`, `DiasComercialesTests.cs`

**Interfaces:**
- Consumes: `EsquemaSalarial` (Inc 33), `TipoCategoriaSalarial`, `ResultadoPlusPuesto`/`EstadoPlusPuesto` (Inc 34), `NaturalezaConcepto`.
- Produces (todos `sealed record` en `Gente360.Dominio.Planillas.Motor`):
  - `TramoNombramiento(long NombramientoId, DateOnly Desde, DateOnly Hasta, decimal? ProporcionJornada, decimal? BaseMensual, EsquemaSalarial? EsquemaEscala)` — `BaseMensual` null = sin escala.
  - `ConceptoPago(long ConceptoId, string Codigo, string Nombre, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar, bool PermiteSalarioGlobal, int Orden)`.
  - `ComponenteTramo(long ComponenteId, DateOnly Desde, DateOnly Hasta, decimal? MontoMensual, EstadoPlusPuesto? EstadoInc34, ConceptoPago? Concepto)` — `MontoMensual` ya resuelto por el armador (propio o regla Inc 34 a la fecha del tramo; null si no hay valor).
  - `CarreraTramo(DateOnly Desde, DateOnly Hasta, decimal Puntos, decimal ValorPunto, ConceptoPago Concepto)`.
  - `PagoManual(long NovedadId, DateOnly FechaRige, decimal Monto, ConceptoPago Concepto)`.
  - `InsumosPersona(long PersonaId, IReadOnlyList<TramoNombramiento> Nombramientos, EsquemaSalarial? EsquemaPerfil, ConceptoPago ConceptoBase, IReadOnlyList<ComponenteTramo> Componentes, IReadOnlyList<CarreraTramo> Carrera, IReadOnlyList<PagoManual> PagosManuales, int CreditosHijo, int CreditosConyuge, bool TieneCuenta, IReadOnlyList<RebajoInsumo> Rebajos, decimal BaseRentaQuincenaAnterior = 0, decimal RentaRetenidaMes = 0)` (`RebajoInsumo` lo define la Tarea 3; en esta tarea la lista va vacía; los dos últimos los usa la Tarea 2 en la segunda quincena).
  - `ParametrosPeriodo(IReadOnlyDictionary<string, decimal> Tasas, IReadOnlyList<TramoRenta>? Renta, decimal? CreditoHijo, decimal? CreditoConyuge, decimal? MinimoInembargable, IReadOnlyDictionary<string, decimal>? LimitesRebajo, IReadOnlySet<string> SinValidar)` con `TramoRenta(decimal Desde, decimal? Hasta, decimal Tasa)`.
  - `PeriodoCalculo(DateOnly Desde, DateOnly Hasta, FrecuenciaPago Frecuencia, int NumeroEnMes)` — `NumeroEnMes` 1 o 2 en quincenal.
  - `ClaseLinea { Pago, CargaPersona, Renta, Rebajo, CargaPatronal }`; `LineaResultado(ClaseLinea Clase, string Origen, string Descripcion, decimal? Base, decimal? Cantidad, decimal? Tasa, decimal Monto, decimal? MontoSolicitado, string Explicacion, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar)`.
  - `ResultadoCalculo(bool ConError, string? CodigoError, IReadOnlyList<LineaResultado> Lineas, IReadOnlyList<string> Alertas, decimal Bruto, decimal CargasPersona, decimal Renta, decimal OtrasRebajas, decimal Neto, decimal CargasPatronales, bool RequiereRevision)`.
  - `static int DiasComerciales.Contar(DateOnly desde, DateOnly hasta)`.
  - `static ResultadoCalculo MotorPlanilla.Calcular(InsumosPersona i, ParametrosPeriodo p, PeriodoCalculo periodo)`.

- [ ] **Step 1: Write failing tests for `DiasComerciales.Contar`**

```csharp
[Theory]
[InlineData("2027-01-01", "2027-01-31", 30)] [InlineData("2027-02-01", "2027-02-28", 30)]
[InlineData("2028-02-01", "2028-02-29", 30)] [InlineData("2027-01-16", "2027-01-31", 15)]
[InlineData("2027-03-01", "2027-03-15", 15)] [InlineData("2027-01-01", "2027-01-10", 10)]
[InlineData("2027-01-20", "2027-01-31", 11)] [InlineData("2027-02-16", "2027-02-28", 15)]
public void Cuenta_en_mes_comercial(string d, string h, int dias) => Assert.Equal(dias, DiasComerciales.Contar(DateOnly.Parse(d), DateOnly.Parse(h)));
```

- [ ] **Step 2: Write failing bruto tests in `MotorBrutoTests`** (parámetros de tasas vacíos; solo líneas `Pago` y el total `Bruto`):
  - `Mes_completo_paga_base`: base 1.500.000, jornada 1 → `Bruto == 1500000.00`.
  - `Ingreso_dia_16`: nombramiento desde 2027-01-16, base 1.200.000 → `600000.00`.
  - `Compuesto_con_carrera`: base 800.000, componente anualidades 120.000 (concepto propio), carrera 17 puntos × 2.273 → bruto `958641.00`, exactamente **una** línea cuyo concepto es el de carrera, monto `38641.00`.
  - `Plus_puntos_del_puesto_no_duplica_carrera`: igual al anterior más un componente con `EstadoInc34 = SegunCarrera` → misma cantidad de líneas y bruto `958641.00`.
  - `Punto_que_vence_el_15`: carrera 10 puntos × 2.273 del 2027-01-01 al 2027-01-15 → línea `11365.00`.
  - `Dos_nombramientos_en_el_periodo` (Review Focus 1): uno 01–10 y otro 20–31 con base 900.000 → bruto `630000.00` (21 días), un solo resultado.
  - Errores (`ConError == true`, sin líneas de rebajas): `BaseMensual == null` → `sin_escala`; `ProporcionJornada == null` → `jornada_sin_proporcion`; componente `Concepto == null` → `plus_sin_concepto`; componente `MontoMensual == null` con estado `SinValores`/`SinEscala` → `plus_sin_valor`; `EsquemaEscala == Global` con componente cuyo concepto tiene `PermiteSalarioGlobal = false` o estado `NoAplicaSalarioGlobal` → `componente_no_permitido_en_global`; `EsquemaPerfil` distinto de `EsquemaEscala` → `esquema_inconsistente`.
  - Componente con estado `SoloInformativo` → sin línea, sin error.
  - Pago manual 75.000 con fecha de rige dentro del periodo → línea `Pago` por su concepto con sus efectos.

- [ ] **Step 3: Run and verify they fail**
Run: `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~DiasComercialesTests|FullyQualifiedName~MotorBrutoTests"` — Expected: no compila / FAIL.

- [ ] **Step 4: Implement** the records, `DiasComerciales.Contar` and the bruto part of `MotorPlanilla.Calcular` (tramos → pagos `mensual × jornada × días ÷ 30` redondeado por línea → bases por efecto). Each line's `Explicacion` names its source and rule (e.g. `"Escala: 1500000.00 x jornada 1 x 30/30"`) — texto sin tildes.

- [ ] **Step 5: Run tests → PASS. Commit** `feat(planillas): motor de calculo, dias comerciales y bruto`.

---

### Task 2: Motor — cargas, renta y neto legal (casos de referencia)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Planillas/Motor/MotorPlanilla.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/Planillas/MotorCasosReferenciaTests.cs`

**Interfaces:**
- Consumes: Task 1 types. Tasas por código: `SEM_OBRERO` 0.0550, `IVM_OBRERO` 0.0433, `BP_OBRERO` 0.0100 (persona); `SEM_PATRONO` 0.0925, `IVM_PATRONO` 0.0558, `BP_PATRONO` 0.0025, `ASIGNACIONES_FAMILIARES` 0.0500, `IMAS` 0.0050, `INA` 0.0150, `BP_PATRONO_LPT` 0.0025, `FCL` 0.0150, `OPC` 0.0200, `INS_LPT` 0.0100 (patrono). Renta 2027: 0–923.000 0 %, 923.000–1.354.000 10 %, 1.354.000–2.377.000 15 %, 2.377.000–4.753.000 20 %, >4.753.000 25 %; crédito hijo 1.720, cónyuge 2.600. Un fixture `ParametrosReferencia.Crear()` en el proyecto de pruebas los arma (copiados de `docs/planillas/planillas-parametros-nacionales-2027.json`).
- Produces: `ResultadoCalculo` con `CargasPersona`, `Renta`, `CargasPatronales`, `Neto` (= bruto − cargas − renta mientras no hay rebajas).

- [ ] **Step 1: Write the failing reference tests** (mensual, enero 2027), asserting `Bruto`, `CargasPersona`, `Renta`, `Neto`, `CargasPatronales` exactly:

| Test | Insumos | Bruto | Cargas persona | Renta | Neto | Patronales |
| --- | --- | --- | --- | --- | --- | --- |
| `Limite_exento` | base 923.000 | 923000.00 | 99960.90 | 0.00 | 823039.10 | 247640.90 |
| `Salario_medio` | base 1.500.000 | 1500000.00 | 162450.00 | 65000.00 | 1272550.00 | 402450.00 |
| `Medio_dos_hijos_y_conyuge` | + 2 hijos, 1 cónyuge | 1500000.00 | 162450.00 | 58960.00 | 1278590.00 | 402450.00 |
| `Tramo_superior` | base 5.000.000 | 5000000.00 | 541500.00 | 733500.00 | 3725000.00 | 1341500.00 |
| `Ingreso_dia_16` | base 1.200.000 desde el 16 | 600000.00 | 64980.00 | 0.00 | 535020.00 | 160980.00 |
| `Compuesto` | 800.000 + 120.000 + 17 × 2.273 | 958641.00 | 103820.83 | 3564.10 | 851256.07 | 257203.39 |
| `Redondeo` | base 987.654,33 | 987654.33 | 106962.96 | 6465.43 | 874225.94 | 264987.66 |

  Also: 3 lines `CargaPersona` and 10 lines `CargaPatronal` per case; renta never < 0 (credits greater than tax → 0.00).

- [ ] **Step 2: Write the failing quincenal test** `Quincenas_renta_proyectada`: base 1.500.000, quincena 1 (01–15, `NumeroEnMes = 1`) → `Renta == 32500.00`; quincena 2 (16–31, `NumeroEnMes = 2`) with a pago manual of 75.000, `BaseRentaQuincenaAnterior = 750000` and `RentaRetenidaMes = 32500` → `Renta == 43750.00`. Total 76.250.

- [ ] **Step 3: Run → FAIL. Step 4: Implement** cargas (base = suma de líneas que cotizan; una línea por tasa), renta (base mensual = suma de líneas que gravan; en Q1 de quincenal se proyecta al mes duplicando la base de la quincena y se retiene la mitad; en Q2 se calcula sobre la base real del mes = `BaseRentaQuincenaAnterior` + base Q2, menos `RentaRetenidaMes`), créditos restados del impuesto del mes, mínimo 0. Missing tasa or renta parameter → error `parametro_no_aprobado`.

- [ ] **Step 5: Run → PASS. Commit** `feat(planillas): cargas, renta y neto legal con los casos de referencia`.

---

### Task 3: Motor — otras rebajas

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Motor/RebajoInsumo.cs`, `AplicadorRebajos.cs`
- Modify: `MotorPlanilla.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/Planillas/MotorRebajosTests.cs`

**Interfaces:**
- Produces: `enum ClaseRebajo { PensionAlimentaria, Embargo, Voluntario }` (en `Gente360.Dominio.Planillas.Conceptos`, lo usa también la Tarea 4); `enum FormaRebajo { MontoFijo, Porcentaje, ParteEmbargable }`; `RebajoInsumo(long RebajoId, ConceptoPago Concepto, ClaseRebajo Clase, FormaRebajo Forma, decimal? MontoMensual, decimal? Tasa, decimal? SaldoInicial, DateOnly RecibidoEn, DateOnly Desde, DateOnly Hasta, decimal? MinimoInembargableAlRecibir)`.
- `LimitesRebajo` claves: `PENSION_TOPE`, `EMBARGO_FRACCION_1`, `EMBARGO_FRACCION_2`, `EMBARGO_MULTIPLO`.

- [ ] **Step 1: Write failing tests** (parámetros de referencia + `MINIMO_INEMBARGABLE` 284.730, `PENSION_TOPE` 0.50, fracciones 0.125 y 0.25, múltiplo 3), each asserting applied amount per line, `Neto` and alerts:
  - `Parte_embargable_salario_medio`: neto legal 1.272.550 → parte embargable `175772.50`.
  - `R1_pension_y_embargo_parcial`: pensión MontoFijo 600.000 → aplicada 600000.00; embargo MontoFijo 100.000 → aplicado `48477.50`, alerta `rebajo_parcial`; `Neto == 624072.50`.
  - `R2_dos_embargos_por_orden`: embargo A (recibido 2026-05-01) MontoFijo 150.000 → 150000.00; embargo B (2026-08-01) ParteEmbargable saldo 500.000 → `25772.50`, sin alerta; `Neto == 1096777.50`.
  - `R3_voluntaria_no_cabe`: caso límite exento (neto legal 823.039,10); pensión Porcentaje 0,50 → `411519.55`; asociación MontoFijo 150.000 → `126789.55` + `rebajo_parcial`; crédito MontoFijo 20.000 (Orden posterior) → `0.00` + `rebajo_no_aplicado`; `Neto == 284730.00`.
  - `R4_saldo_menor_que_cuota`: neto legal 1.272.550; crédito MontoFijo 50.000 saldo 30.000 → solicitado y aplicado `30000.00`, sin alerta; `Neto == 1242550.00`.
  - `R5_quincena_prorratea_minimo`: quincena 1 de base 1.500.000 (neto legal `636275.00`), voluntaria MontoFijo 1.000.000 mensual → solicitado `500000.00`, aplicado `493910.00`, alerta `rebajo_parcial`; `Neto == 142365.00`.
  - `Pension_que_no_cabe_requiere_revision`: pensión MontoFijo 900.000 sobre neto legal 1.272.550 → aplicada `636275.00`, alerta `pension_parcial`, `RequiereRevision == true`.
  - `Rebajo_que_termina_a_mitad_de_mes` (Review Focus 2): voluntaria MontoFijo 30.000 vigente hasta el 15 → solicitado `15000.00`.
  - `Sin_minimo_aprobado_con_embargo`: `MinimoInembargable == null` y un embargo → `ConError`, código `parametro_no_aprobado`; la misma persona sin rebajas → calcula normal.
  - `Sin_cuenta_y_neto_cero` (Review Focus 5): `TieneCuenta = false`, pensión que deja el neto en 0 → `Neto == 0.00`, alertas `cuenta_ausente`, sin error.
  - `Neto_bajo_minimo_por_ley`: neto legal menor que el mínimo → alerta `neto_bajo_minimo`.

- [ ] **Step 2: Run → FAIL. Step 3: Implement** `AplicadorRebajos` per spec §7.7: order pensión (by `RecibidoEn`) → embargos (by `RecibidoEn`, sharing the embargable part computed with each embargo's `MinimoInembargableAlRecibir ?? MinimoInembargable`, prorated by `fraccion = días del periodo ÷ 30`) → voluntarias (by `Concepto.Orden`, floor = mínimo prorated). `MontoFijo` prorated by days of the rebajo inside the period ÷ 30; `Porcentaje` over neto legal; `SaldoInicial` caps the solicited amount. Each rebajo = one `Rebajo` line with `MontoSolicitado` and `Monto`.

- [ ] **Step 4: Run → PASS (Tasks 1–3 suites). Commit** `feat(planillas): rebajas de pension, embargos y voluntarias con sus topes`.

---

### Task 4: Esquema — clase de rebajo, rebajas de la persona, lotes y corridas

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Rebajos/RebajoPersona.cs`, `LoteRebajos.cs`, `LoteRebajosError.cs`, `EstadoLote.cs`; `backend/src/Gente360.Dominio/Planillas/Corridas/Corrida.cs`, `EstadoCorrida.cs`, `ResultadoPersona.cs`, `ResultadoLinea.cs`, `ResultadoAlerta.cs`
- Modify: `backend/src/Gente360.Dominio/Planillas/Conceptos/Concepto.cs` (+ `ClaseRebajo? ClaseRebajo`), `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs`, `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`
- Create (generada): migración `Inc35Motor` en `Migraciones/Planillas`
- Test: `backend/tests/Gente360.Pruebas/Planillas/MotorEsquemaTests.cs`

**Interfaces:**
- `RebajoPersona : InsumoPropuesto` con `ConceptoId`, `Forma`, `Monto?`, `Tasa?`, `SaldoInicial?`, `BeneficiarioNombre`, `BeneficiarioIdentificacion`, `Referencia?`, `RecibidoEn`, `LoteId?`. Tabla `rebajo_persona`.
- `LoteRebajos { Id, InstitucionId, NombreArchivo, Huella (char(64)), FilasLeidas, FilasValidas, FilasError, Estado (Cargado|Aprobado|Rechazado), CargadoPor, CargadoEn, ResueltoPor?, ResueltoEn?, MotivoRechazo? }`; `LoteRebajosError { Id, InstitucionId, LoteId, Fila, Columna, Mensaje }`.
- `Corrida { Id, InstitucionId, PeriodoId, Estado (Pendiente|EnProceso|Terminada|Anulada|Sustituida), Total, Listas, VersionMotor, SolicitadaPor, SolicitadaEn, IniciadaEn?, TerminadaEn?, AnuladaPor?, AnuladaEn? }`; `ResultadoPersona { Id, InstitucionId, CorridaId, PersonaId, NombramientoIds (text), InsumosJson (jsonb), Huella, Bruto, CargasPersona, Renta, OtrasRebajas, Neto, CargasPatronales, ConError, CodigoError?, RequiereRevision }` (único `(corrida_id, persona_id)`); `ResultadoLinea` (campos de `LineaResultado` + `ResultadoId`, `Orden`); `ResultadoAlerta { ResultadoId, Codigo, Mensaje }`.

- [ ] **Step 1: Write failing schema tests** `MotorEsquemaTests` (patrón `EscalaEsquemaTests`):
  - `Concepto_rebajo_exige_clase` (CHECK `ck_concepto_clase_rebajo`: naturaleza `Rebajo` ⇔ clase no nula) → 23514.
  - `Clase_no_cambia` (trigger `proteger_concepto_clase`): UPDATE de `clase_rebajo` → error.
  - `Rebajo_exige_forma_coherente` (CHECK: `MontoFijo` ⇒ monto>0 y tasa nula; `Porcentaje` ⇒ 0<tasa≤1 y monto nulo; `ParteEmbargable` ⇒ ambos nulos y saldo_inicial>0) → 23514.
  - `Rebajo_resuelto_por_otra_persona` (CHECK `resuelto_por <> propuesto_por`) → 23514.
  - `Rebajo_concepto_de_otra_institucion` (FK compuesta) → 23503.
  - `Un_solo_lote_por_huella` (índice único parcial `(institucion_id, huella) WHERE estado <> 'Rechazado'`) → 23505.
  - `Una_corrida_viva_por_periodo` (índice único parcial `(institucion_id, periodo_id) WHERE estado IN ('Pendiente','EnProceso','Terminada')`) → 23505.
  - `App_no_puede_borrar` en las 9 tablas nuevas → 42501.
- [ ] **Step 2: Run → FAIL. Step 3: Implement** entities, `PlanillasDbContext` configuration, then `dotnet build backend` and `dotnet ef migrations add Inc35Motor --context PlanillasDbContext ...`; add RLS/policy/GRANT/CHECK/trigger SQL in `Up` and their drops in `Down`. Add the 8 tables (+ none from public) to `NoFugaTests.TablasSinSembrar`.
- [ ] **Step 4: Run** `MotorEsquemaTests|NoFugaTests|EsquemaPlanillaTests|ConceptosTests` → PASS. **Commit** `feat(planillas): esquema de rebajas, lotes y corridas (Inc35Motor)`.

---

### Task 5: Rebajas — API manual, lotes por archivo, revisión y parámetros nuevos

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasRebajosEndpoints.cs`, `backend/src/Gente360.Infraestructura/Planillas/Rebajos/LectorLoteRebajos.cs`
- Modify: `PlanillasEndpoints.cs` (registrar), `PlanillasPersonasEndpoints.cs` (`Resolucion<RebajoPersona>(revisar, "rebajo", "rebajo_persona")`), `PlanillasConceptosEndpoints.cs` (alta acepta `claseRebajo`, obligatoria si naturaleza `Rebajo`, 400 `clase_rebajo_requerida`), `docs/planillas/planillas-parametros-nacionales-2027.json` (+4 parámetros), `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/RebajosApiTests.cs`, `LoteRebajosTests.cs`

**Interfaces:**
- Rutas (spec §8.2): `GET /planillas/personas/{id}/rebajos` (ver), `POST /planillas/personas/{id}/rebajos` (calcular), `POST /planillas/rebajos/{id}/cerrar {hasta}` (calcular), `POST /planillas/rebajos/lotes` multipart `archivo` (calcular), `GET /planillas/rebajos/lotes/{id}` (ver, devuelve filas con error), `GET /planillas/rebajos/plantilla` (ver, CSV vacío), `POST /planillas/revision/rebajos/lotes/{id}/aprobar|rechazar` (revisar, otra persona → 403 `misma_persona`).
- Plantilla CSV (UTF-8, `;`), encabezados exactos: `identificacion;concepto;forma;monto;tasa;saldo_inicial;beneficiario_nombre;beneficiario_identificacion;referencia;recibido_en;vigente_desde;vigente_hasta`. Decimales con punto. Fechas `yyyy-MM-dd`. XLSX: misma primera hoja y encabezados (usar la librería de Excel ya referenciada en la solución si existe — `grep -r "ClosedXML\|EPPlus\|ExcelDataReader" backend/src/*/*.csproj`; si no hay, aceptar solo CSV y responder 415 `formato_no_soportado` a XLSX, y anotarlo en el reporte).
- Límites: 5.000 filas o 5 MB → 413 `archivo_muy_grande`. Huella repetida (lote no rechazado) → 409 `lote_repetido`.
- Errores de fila (códigos en `Mensaje`, sin montos): `persona_no_encontrada`, `concepto_no_rebajo`, `forma_invalida`, `monto_invalido`, `fecha_invalida`, `referencia_requerida`, `fila_duplicada`.
- Parámetros nuevos en el JSON (tipo, valor, vigencia 2027-01-01 a 2028-01-01, norma): `PENSION_TOPE` Tasa 0.50, `EMBARGO_FRACCION_1` Tasa 0.125, `EMBARGO_FRACCION_2` Tasa 0.25, `EMBARGO_MULTIPLO` Monto 3.00; nota en la norma: "Confirmar con asesoria legal antes de aprobar".
- Bitácora (después del commit, sin montos): `rebajo_propuesto`, `rebajo_cerrado`, `lote_rebajos_cargado`, `lote_rebajos_aprobado`, `lote_rebajos_rechazado` (JSON `{personaId, conceptoId, loteId}` según corresponda).

- [ ] **Step 1: Write failing tests:**
  - `Proponer_rebajo_y_aprobar_otra_persona` → aprobado; quien propuso intenta aprobar → 403.
  - `Pension_sin_referencia` → 400 `referencia_requerida`; concepto de naturaleza `Pago` → 400 `concepto_no_rebajo`.
  - `Cerrar_vigencia` de una aprobada → `vigente_hasta` fijado, la rebaja no se edita de otra forma (PUT inexistente → 405/404).
  - `Lote_csv_valida_filas`: 4 filas (2 válidas, 1 `persona_no_encontrada`, 1 `forma_invalida`) → lote `Cargado`, `FilasValidas == 2`, `FilasError == 2`, 2 rebajas `Propuesto` con `LoteId`, errores sin montos.
  - `Fila_identica_es_duplicada` (Review Focus 3): dos filas idénticas → la segunda `fila_duplicada`; dos filas misma persona+concepto con montos distintos → ambas válidas.
  - `Aprobar_lote_aprueba_sus_rebajas` (otra persona) → todas `Aprobado`; quien cargó → 403.
  - `Mismo_archivo_dos_veces` → 409 `lote_repetido`; tras rechazar el primero → se acepta.
  - `Sin_calcular_no_propone` → 403; `Sin_ver_no_lista` → 403; otra institución → 404.
  - Concepto: alta de concepto `Rebajo` sin clase → 400 `clase_rebajo_requerida`.
  - `ParametroNacionalTests` existente sigue verde con el JSON ampliado (importa 21 parámetros).
- [ ] **Step 2: Run → FAIL. Step 3: Implement.** **Step 4: Run** the new classes + `ParametroNacionalTests|ConceptosTests|InsumosTests|GeneradorVocabularioTests` → PASS. **Commit** `feat(planillas): rebajas de la persona a mano y por archivo con doble control`.

---

### Task 6: Armador de insumos (lectura) y parámetros del periodo

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Planillas/Motor/ArmadorInsumosPersona.cs`, `LectorParametrosPeriodo.cs`
- Modify: `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/ArmadorInsumosTests.cs`

**Interfaces:**
- Consumes: `IFuenteInsumos.NombramientosVigentesAsync`, `IEscalaSalarial.MontoAprobadoAsync`, `IEstructuraSalarial.PuestosAsync` + `CalculadorPlusPuesto.Calcular(..., cantidad)` (Inc 34), `ReconocimientoCarrera` (`Puntos`, `Rige`, `UltimoDiaPago`, estado vigente) + `ValorPuntoCarrera` vigente en cada tramo, `Jornada.Proporcion`, `PerfilPago`, `ComponentePersona`, `CreditoFiscal`, `CuentaPago`, `RebajoPersona` (todos `Aprobado` y vigentes en el periodo), `NovedadPlanilla` `PagoManual` aprobadas en el periodo, `IParametrosLegales.VigenteParaAsync`, concepto de carrera (origen `CarreraProfesional`), concepto base (el de la categoría; si no existe uno, el armador deja `ConceptoBase` del concepto de código configurado en `ConfiguracionPlanilla` — **decisión:** se usa el concepto de naturaleza `Pago` con código `SALARIO_BASE`; sin él, error `sin_concepto_base`).
- Produces:
  - `Task<IReadOnlyList<(long PersonaId, InsumosPersona Insumos)>> ArmadorInsumosPersona.ArmarAsync(long inst, PeriodoPago periodo, CancellationToken ct)` — agrupa por persona, tramos partidos donde cambie cualquier dato, sin N+1 (cargas en bloque por institución y periodo).
  - `Task<ParametrosPeriodo> LectorParametrosPeriodo.LeerAsync(long inst, PeriodoPago periodo, CancellationToken ct)` — sólo aprobados; `SinValidar` = códigos con `RequiereRevision`.
  - `RebajoInsumo.MinimoInembargableAlRecibir` = `MINIMO_INEMBARGABLE` vigente en `RecibidoEn` (null si no hay aprobado).
  - En la segunda quincena, `BaseRentaQuincenaAnterior` y `RentaRetenidaMes` salen del `ResultadoPersona` de la corrida `Terminada` de la primera quincena del mismo mes (suma de líneas que gravan renta y línea `Renta`); sin esa corrida, alerta `quincena_anterior_sin_calcular` y la segunda quincena se calcula como si la primera hubiera sido igual a ella.
  - Test adicional: `Segunda_quincena_lee_la_primera`.
- [ ] **Step 1: Write failing tests** (semilla con `SemillaInsumos` + escala aprobada sembrada como en `EscalaVigenteTests`):
  - `Arma_doble_pago_de_referencia`: persona con base 800.000 por escala, anualidades 120.000, reconocimiento de 17 puntos con valor 2.273, plus Puntos asignado al puesto → al pasar los insumos a `MotorPlanilla.Calcular` con `ParametrosReferencia`: bruto `958641.00`, una sola línea de carrera `38641.00`.
  - `Plus_sin_concepto_no_paga`: componente cuyo plus no tiene `concepto_id` → resultado con error `plus_sin_concepto`.
  - `Componente_no_reconocido_no_paga`: plus asignado al puesto sin `componente_persona` → no hay línea de ese plus.
  - `Sustituto_y_titular_son_dos_personas`; `Dos_nombramientos_misma_persona_un_insumo`.
  - `Solo_lo_aprobado`: rebajo, componente y crédito `Propuesto` no aparecen.
  - `Parametros_solo_aprobados`: `MINIMO_INEMBARGABLE` propuesto → `MinimoInembargable == null`.
  - Aislamiento: datos de otra institución nunca entran.
- [ ] **Step 2: Run → FAIL. Step 3: Implement. Step 4: Run → PASS. Commit** `feat(planillas): armado de insumos por persona para el motor`.

---

### Task 7: Corridas — API, worker, resultados y bitácora

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasCorridasEndpoints.cs`, `backend/src/Gente360.Api/Planillas/CorridasWorker.cs`, `backend/src/Gente360.Infraestructura/Planillas/Motor/ProcesadorCorrida.cs`
- Modify: `PlanillasEndpoints.cs`, `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/CorridasTests.cs`

**Interfaces:**
- `Task<bool> ProcesadorCorrida.ProcesarSiguienteAsync(CancellationToken ct)`: toma una corrida `Pendiente`/`EnProceso` con `FOR UPDATE SKIP LOCKED`, fija el tenant (patrón `NotificacionesWorker`), arma insumos, calcula y guarda **un `ResultadoPersona` por transacción** (con `InsumosJson` + `Huella` SHA-256 del JSON), salta personas ya guardadas en esa corrida (reanudación), actualiza `Listas`; al terminar marca `Terminada` y la `Terminada` anterior del mismo periodo pasa a `Sustituida` en la misma transacción. Una excepción en una persona guarda `ConError` con código `error_interno` (sin detalle al usuario; log con la excepción) y sigue.
- `CorridasWorker : BackgroundService` llama al procesador cada 10 s mientras devuelva true; constante `VersionMotor = "35.1"`.
- Rutas: `POST /planillas/corridas {periodoId}` (calcular; 409 `corrida_en_curso` si hay Pendiente/EnProceso; 409 `periodo_cerrado`), `GET /planillas/corridas?periodoId=` (ver), `POST /planillas/corridas/{id}/anular` (calcular; solo Pendiente/Terminada), `GET /planillas/corridas/{id}/resultados?alerta=&pagina=` (ver; totales por persona, alertas, `requiereRevision`, totales del periodo), `GET /planillas/resultados/{id}` (ver; líneas agrupadas por clase, alertas, y por línea `diferencia` contra la corrida `Sustituida` más reciente del periodo, emparejando por `(clase, origen)`; bitácora `resultado_planilla_consultado` `{resultadoId, personaId}`).
- [ ] **Step 1: Write failing tests:**
  - `Lanzar_y_procesar`: 3 personas sembradas → tras `ProcesarSiguienteAsync` la corrida queda `Terminada`, `Listas == 3`, totales coinciden con el motor.
  - `Persona_con_error_no_detiene`: una persona sin escala → `ConError`, `sin_escala`; las otras calculadas.
  - `Recalcular_sustituye` (Review Focus 4): segunda corrida del mismo periodo tras aprobar una rebaja nueva → la primera `Sustituida`, la segunda refleja la rebaja; el detalle muestra la `diferencia`; la primera conserva su huella e insumos sin cambio.
  - `Reanuda`: corrida `EnProceso` con 1 de 3 personas ya guardada → procesa solo 2.
  - `Corrida_en_curso` → 409; sin `calcular` → 403; otra institución → 404; rol administrador sin permiso reservado → 403 y sin montos.
  - `Detalle_registra_bitacora_sin_montos`.
  - `Rendimiento` (`[Trait("Categoria","Rendimiento")]`): 1.000 personas sembradas → corrida terminada en < 300 s.
- [ ] **Step 2: Run → FAIL. Step 3: Implement. Step 4: Run** (sin el trait de rendimiento) → PASS. **Commit** `feat(planillas): corridas de precalculo en segundo plano con resultados explicados`.

---

### Task 8: Pantallas

**Files:**
- Modify: `frontend/src/app/core/api/planillas.api.ts`, `frontend/src/app/app.routes.ts`, `frontend/src/app/shared/layout/shell.ts` (+ `shell.spec.ts`)
- Create: `frontend/src/app/features/planillas/precalculo.ts/.html/.spec.ts`, `resultado-persona.ts/.html/.spec.ts`, `rebajos-persona.ts/.html/.spec.ts`, `lotes-rebajos.ts/.html/.spec.ts`
- Modify: la bandeja de revisión de insumos existente para incluir rebajas y lotes; el formulario de conceptos para pedir «Clase de rebajo» cuando la naturaleza es Rebajo.

**Interfaces:** contratos de las Tareas 5 y 7 (leer los DTO reales de los endpoints). Rutas: `/planillas/precalculo` (ver), `/planillas/precalculo/resultados/:id` (ver), `/planillas/personas/:id/rebajos` (ver), `/planillas/rebajos/lotes` (ver; acciones con calcular/revisar). Menú «Precálculo» y «Rebajas» bajo Planilla con `planilla.ver`.

- [ ] **Step 1: Write failing component tests:**
  - Precálculo: lanzar (con `calcular`) muestra avance; tabla con bruto, rebajas de ley, otras rebajas, neto, alertas; filtro por alerta; filas `requiereRevision` destacadas; **no existe ningún botón cuyo texto contenga "Pagar"**.
  - Detalle: líneas agrupadas en Pagos, Cargas de la persona, Renta, Rebajas (solicitado y aplicado), Cargas patronales; explicación por línea; columna de diferencia cuando hay corrida anterior.
  - Rebajas de la persona: alta valida forma (MontoFijo/Porcentaje/ParteEmbargable) y exige referencia para pensión/embargo; cerrar vigencia.
  - Lotes: subir archivo, ver errores por fila, descargar plantilla; aprobar/rechazar oculto para quien cargó.
  - Conceptos: naturaleza Rebajo exige clase.
- [ ] **Step 2: Run** `cd frontend && npx ng test --watch=false` → FAIL. **Step 3: Implement. Step 4: Run** full front suite + `npx ng build` (sin errores ni presupuestos excedidos) → PASS. **Commit** `feat(planillas): pantallas de precalculo, detalle y rebajas`.

---

### Task 9: Despliegue y verificación final

**Files:**
- Create: `docs/despliegue-inc35.md`

- [ ] **Step 1: Write** `docs/despliegue-inc35.md` (modelo `docs/despliegue-inc33-2.md`): migración `Inc35Motor` (planillas; respaldo previo; script idempotente por `docker exec -i gente360-pg-{qa,prod} psql ... -v ON_ERROR_STOP=1`); comprobaciones (RLS, política, GRANT sin DELETE en las 8 tablas, CHECK y triggers); importar los 4 parámetros nuevos con `POST /plataforma/planillas/parametros/importar` y **no aprobarlos sin confirmación de asesoría legal** (lo mismo que `MINIMO_INEMBARGABLE` con el MTSS); puesta en marcha por institución: concepto `SALARIO_BASE` (Pago), conceptos de rebajo con su clase, roles del perfil financiero (`calcular`+`ver`) y de quien revisa (`revisar`) asignados por el personal autorizado; en producción no se siembra nada.
- [ ] **Step 2: Run** focused backend: `--filter "FullyQualifiedName~Motor|FullyQualifiedName~Rebajos|FullyQualifiedName~LoteRebajos|FullyQualifiedName~ArmadorInsumos|FullyQualifiedName~Corridas|FullyQualifiedName~NoFuga|FullyQualifiedName~ConceptosTests|FullyQualifiedName~ParametroNacional|FullyQualifiedName~InsumosTests|FullyQualifiedName~GeneradorVocabulario" --blame-hang-timeout 10m`, then the performance trait alone; front `ng test` + `ng build`; `dotnet build backend` 0 errors. Expected: all PASS, rendimiento < 300 s.
- [ ] **Step 3: Commit** `docs(planillas): despliegue del Inc 35`.
