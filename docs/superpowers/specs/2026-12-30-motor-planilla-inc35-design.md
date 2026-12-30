# Motor de cálculo de planilla (Inc 35, nómina #5) — Diseño

Estado: borrador para aprobación del usuario (30 de diciembre de 2026).
Manda sobre este documento: `2026-12-28-unificacion-nomina-planillas-design.md`.
Base técnica del motor: `2026-12-25-planillas-entrega1-design.md`, sección «Motor de cálculo» (allí se llamaba «Inc 30»).
Depende de: Inc 32 (escala, en `main`), Inc 33 (insumos, en `main`) e **Inc 34 (estructura salarial, rama
`feat/estructura-salarial-inc34`, aún sin mergear)**. La construcción no empieza hasta que el Inc 34 esté en `main`.

## 1. Intención y el porqué

El perfil financiero del IFAM calcula hoy la planilla fuera de Gente 360. Los datos que necesita ya están en el
sistema: nombramientos, escala aprobada, estructura salarial por puesto, pluses reconocidos, anualidades, puntos de
carrera, cuentas, créditos fiscales y parámetros legales. Falta el motor que, persona por persona y por periodo,
calcule el **bruto**, aplique **todas las rebajas** y entregue el **neto**, explicado línea por línea y repetible.

Este incremento deja el **precálculo**: un resultado revisable y comparable entre corridas. No paga.

Decisiones del usuario (30-dic-2026):

- El motor incluye **todas las rebajas**: las de ley (cargas de la persona y renta) y las demás (asociación
  solidarista, créditos, pensión alimentaria, embargos y similares).
- Las rebajas, el cálculo y los números de la planilla los maneja el **perfil financiero**, no Recursos Humanos.
- Las rebajas llegan **a mano o por archivo**; se soportan las dos vías.
- **Una sola entrega** (un PR), no dos.
- Camino A: cada rebaja de una persona es un insumo propuesto ligado a un concepto de planilla de naturaleza
  «Rebajo». *(Planteado como recomendado; el usuario respondió sobre el tamaño de la entrega sin objetarlo.)*

## 2. Objetivos

1. **Corrida de precálculo** por institución y periodo de pago, en segundo plano, persona por persona; un error en una
   persona no detiene a las demás.
2. **Bruto**: base de la escala, componentes de la persona (anualidades, pluses reconocidos), puntos de carrera;
   prorrateo por días y jornada; salario global vs. compuesto.
3. **Rebajas de ley**: cargas de la persona (SEM, IVM, Banco Popular) y renta con sus créditos fiscales; además las
   **cargas patronales**, que no rebajan pero se informan.
4. **Otras rebajas**: registro por persona (a mano y por archivo), con doble control, aplicadas en orden de prioridad y
   con los límites legales (mínimo inembargable, tope de embargo, tope de pensión).
5. **Neto y alertas**: neto final, rebajas aplicadas en parte, cuenta ausente, parámetros sin validar, pluses sin
   concepto aprobado.
6. **Pantallas** para el perfil financiero: lanzar la corrida, ver resultados, el detalle por persona con su
   explicación y la diferencia con la corrida anterior; registrar, cargar y aprobar rebajas.

## 3. No-objetivos

- **Pagar**, archivo bancario, SICERE, comprobante a la persona, cierre del periodo, consumo real del saldo de un
  crédito (todo eso es Inc 37). Ninguna pantalla ofrece pagar.
- Novedades de tiempo: incapacidades, permisos, ausencias, horas extra (Inc 36). El motor deja el punto de extensión
  (tramos por ausencia) pero no lee esas novedades.
- Retroactivos (Inc 37).
- Cálculo del aguinaldo y del salario escolar: el motor **acumula sus bases** por línea, no los paga.
- Fórmulas del lenguaje cerrado (`TipoCalculo.Formula`): siguen rechazadas. *(Mi decisión: el motor no las necesita
  para los casos de referencia y añaden un intérprete completo; quedan para cuando un concepto real las pida.)*
- Pago a los beneficiarios de las rebajas (asociación, juzgado, acreedor): se registra a quién va, se paga en el
  Inc 37.

## 4. Anti-objetivos

- Que una sola persona pueda crear o cambiar una rebaja que desvía dinero del salario de alguien.
- Que un plus se pague sin concepto aprobado o sin reconocimiento a la persona (prueba de doble pago, §9).
- Un neto inventado: si algo falta, la persona queda **con error o con alerta**, nunca con un número supuesto.
- Que un monto aparezca para quien no tiene `planilla.ver`, en la bitácora o en los registros del servidor.
- Que recalcular sume sobre una corrida anterior.
- Que el motor consulte la base de datos mientras calcula (debe poder probarse con casos fijos en milisegundos).

## 5. Permisos

Sin permisos nuevos. Todos son del recurso reservado `planilla` (con custodia, sin excepción de administración).

| Acción | Permiso |
| --- | --- |
| Lanzar o anular una corrida; proponer rebajas a mano; cargar un archivo de rebajas | `planilla.calcular` |
| Aprobar o rechazar rebajas (una por una o el lote de un archivo) | `planilla.revisar`, **otra persona** distinta de quien propuso o cargó |
| Ver corridas, resultados, detalle por persona y rebajas | `planilla.ver` |
| Proponer el concepto de una rebaja (con su clase) | `planilla.configurar`; lo aprueba otra persona con `planilla.revisar` (Inc 28) |

El perfil financiero recibe `planilla.calcular` + `planilla.ver`; una segunda persona de finanzas, `planilla.revisar`.
La asignación real de roles en producción la hace el personal autorizado (no se siembra).

## 6. Modelo de datos (esquema `planilla`, convención Inc 28)

Todas las tablas: `institucion_id`, política `aislamiento_institucion`, llaves compuestas hacia el padre, `GRANT
SELECT, INSERT, UPDATE` a `gente360_app`, **nunca DELETE** (lo reemplazado queda retirado o sustituido con fecha), y se
declaran en `NoFugaTests`. Montos `numeric(18,2)`, tasas `numeric(9,6)`.

### 6.1. Cambio en `concepto`

- Columna nueva `clase_rebajo` (texto, nula): `PensionAlimentaria`, `Embargo`, `Voluntario`. Obligatoria si la
  naturaleza es `Rebajo`, nula en otro caso (CHECK). Como el origen, **no cambia después del alta**.
- Las rebajas de ley (cargas y renta) **no** son conceptos de la institución: salen de los parámetros nacionales.

### 6.2. `rebajo_persona` (insumo propuesto, mismo ciclo que `componente_persona` del Inc 33)

| Columna | Regla |
| --- | --- |
| `persona_id`, `concepto_id` | El concepto debe ser de naturaleza `Rebajo`, de la misma institución, con versión aprobada vigente |
| `forma` | `MontoFijo` (monto **mensual**), `Porcentaje` (tasa sobre el **neto legal**, salario líquido) o `ParteEmbargable` (solo clase `Embargo`: toda la parte embargable que le toque, hasta el saldo) |
| `monto` / `tasa` | Uno de los dos según `forma` (ninguno con `ParteEmbargable`); > 0 |
| `saldo_inicial` | Total a rebajar. Opcional en general; **obligatorio** con `ParteEmbargable`. El motor nunca rebaja más que este saldo |
| `beneficiario_nombre`, `beneficiario_identificacion` | A quién se le paga; obligatorio |
| `referencia` | Número de expediente judicial, de operación o de afiliación; obligatorio para `PensionAlimentaria` y `Embargo` |
| `recibido_en` | Fecha en que la orden llegó a la institución; ordena los embargos entre sí |
| `respaldo`, `vigente_desde`, `vigente_hasta`, estado y quién propone/resuelve | Heredados de `InsumoPropuesto` |
| `lote_id` | Nulo si se registró a mano; el lote de carga si vino de un archivo |

Ciclo: `Propuesto → Aprobado | Rechazado`; quien resuelve ≠ quien propone (CHECK + API). Una rebaja aprobada no se
edita: se cierra su vigencia (`vigente_hasta`) y se propone otra. El saldo pendiente se lleva en Inc 37, cuando se paga;
en este incremento el «saldo pendiente» es el `saldo_inicial` (el precálculo no consume saldo).

### 6.3. `lote_rebajos` (carga por archivo)

Nombre del archivo, huella SHA-256 del contenido, filas leídas, filas válidas, filas con error, quién cargó, cuándo,
estado `Cargado → Aprobado | Rechazado`. La misma huella no se carga dos veces en la institución (índice único) mientras
el lote anterior no esté rechazado. Las filas con error se guardan en `lote_rebajos_error` (fila, columna, mensaje,
**sin montos**) y no crean rebajas.

### 6.4. Corrida y resultados

| Tabla | Contenido |
| --- | --- |
| `corrida` | Periodo, estado (`Pendiente → EnProceso → Terminada \| Anulada`; `Sustituida` cuando otra del mismo periodo termina), avance (personas listas / total), versión del motor, quién la pidió, cuándo, quién anuló |
| `resultado_persona` | Corrida, persona, nombramientos que la componen, copia JSON de los insumos leídos y su huella, totales (bruto, rebajas de ley, otras rebajas, neto, cargas patronales), estado (`Calculado \| ConError`), mensaje de error |
| `resultado_linea` | Resultado, concepto o parámetro de origen, clase (`Pago`, `CargaPersona`, `Renta`, `Rebajo`, `CargaPatronal`), base, cantidad, tasa, monto, monto solicitado (rebajas), explicación (texto), y los cuatro efectos (cotiza, renta, aguinaldo, salario escolar) |
| `resultado_alerta` | Resultado, código, mensaje (sin montos) |

Una sola corrida no anulada y no sustituida por periodo (índice único parcial). Lanzar otra sobre un periodo que ya
tiene una terminada la deja `Sustituida` cuando la nueva termina; **nunca** se suma sobre ella.

## 7. Motor (Dominio, sin base de datos)

`MotorPlanilla.Calcular(InsumosPersona insumos, ParametrosPeriodo parametros, PeriodoPago periodo) → ResultadoCalculo`.
Mismas entradas → mismo resultado (sin reloj, sin azar). Cada paso deja líneas con su explicación.

0. **Unidad de cálculo: la persona.** Un resultado por persona y periodo. Si la persona tiene varios nombramientos
   vigentes a la vez en la institución, sus pagos se suman en el mismo resultado (una sola aplicación de cargas, renta,
   créditos, mínimo inembargable y rebajas). Titular ausente y sustituto son personas distintas: dos resultados.
1. **Tramos.** El periodo se parte cada vez que cambia el nombramiento, la categoría o su monto en la escala, la
   jornada, un componente, un punto de carrera o una rebaja.
2. **Pagos por tramo.** `monto mensual × proporción de jornada × días del tramo ÷ 30`.
   - **Días (mes comercial de 30):** cada día del calendario cuenta como un día, salvo que el día 31 no cuenta y que un
     tramo que llega al último día de febrero cuenta hasta el 30. Un mes completo siempre suma 30. Ejemplos: ingreso el
     16 de un mes de 31 → 15 días; cese el 15 → 15 días; mes de febrero completo → 30.
   - **Jornada:** `Jornada.Proporcion`. Si la jornada del nombramiento no tiene proporción confirmada → error
     `jornada_sin_proporcion` (no se asume 1).
   - **Base:** `IEscalaSalarial.MontoAprobadoAsync` a la fecha de inicio del tramo (leída al armar los insumos). Sin
     escala → la persona queda **con error** `sin_escala`; no se usa el monto de la plaza.
   - **Esquema global o compuesto:** lo da la escala (`MontoEscala.Tipo`), como en el Inc 34. Si el `PerfilPago`
     aprobado de la persona dice otra cosa → error `esquema_inconsistente`.
   - **Componentes** (`componente_persona` aprobados): el `Monto` propio, si lo tiene, es el **total mensual** del
     componente (no se multiplica por `Cantidad`). Si no lo tiene, se usa la regla única del Inc 34 **evaluada a la fecha
     del tramo** (no a hoy). Un plus porcentual va sobre la base mensual completa del puesto; jornada y días se aplican
     después, a la línea resultante. Estados del Inc 34: `SinValores` o `SinEscala` → error `plus_sin_valor`;
     `SoloInformativo` → no genera línea; `NoAplicaSalarioGlobal` → error `componente_no_permitido_en_global`. Cada uno
     se paga por el concepto del plus (`plus_salarial.concepto_id`, Inc 31); sin concepto aprobado vigente → error
     `plus_sin_concepto`.
   - **Puntos de carrera:** puntos del reconocimiento vigente (`ReconocimientoCarrera.Puntos`, desde `Rige` hasta
     `UltimoDiaPago`) × valor del punto **vigente en el tramo** (`ValorPuntoCarrera`), por el único concepto de origen
     `CarreraProfesional`. La proporción de jornada la aplica el motor una sola vez, como a todo pago. Un plus de tipo
     Puntos asignado al puesto **no** genera otra línea (§9).
   - **Pagos manuales:** las novedades `PagoManual` aprobadas cuya fecha de rige cae en el periodo se pagan por su
     concepto, con los efectos de la versión vigente de ese concepto. Las demás novedades de tiempo siguen fuera (Inc 36).
   - **Salario global:** con esquema `Global`, se rechaza todo componente cuyo concepto no permita salario global
     (`PermiteSalarioGlobal = false`): error `componente_no_permitido_en_global`.
3. **Bases.** Se suman los pagos según sus efectos: cotiza, renta, aguinaldo, salario escolar.
4. **Cargas de la persona** (`SEM_OBRERO`, `IVM_OBRERO`, `BP_OBRERO`) sobre la base que cotiza, una línea por tasa,
   redondeada. **Cargas patronales** (`SEM_PATRONO`, `IVM_PATRONO`, `BP_PATRONO`, `ASIGNACIONES_FAMILIARES`, `IMAS`,
   `INA`, `BP_PATRONO_LPT`, `FCL`, `OPC`, `INS_LPT`) igual, informadas aparte.
5. **Renta.** `RENTA_TRAMOS` sobre la base de renta **mensual**; menos `RENTA_CREDITO_HIJO` y `RENTA_CREDITO_CONYUGE`
   por cada crédito fiscal aprobado vigente; nunca menor que cero. Pago quincenal: la primera quincena retiene la mitad
   de la renta proyectada del mes; la segunda ajusta al total real del mes.
6. **Neto legal** = bruto − cargas de la persona − renta.
7. **Otras rebajas**, en este orden y cada una limitada por lo que queda:
   1. **Pensión alimentaria** (por `recibido_en`, la más antigua primero). Tope: `PENSION_TOPE` × neto legal
      (parámetro nuevo, propuesto 0,50). No respeta el mínimo inembargable.
   2. **Embargos** (por `recibido_en`). Solo sobre la **parte embargable** del neto legal menos las pensiones: lo que
      excede el `MINIMO_INEMBARGABLE` **vigente a la fecha `recibido_en` del embargo**, hasta `EMBARGO_FRACCION_1`
      (propuesto 1/8) de lo que esté entre una y `EMBARGO_MULTIPLO` (propuesto 3) veces el mínimo, más
      `EMBARGO_FRACCION_2` (propuesto 1/4) del exceso. Todos los embargos juntos comparten esa parte, el más antiguo
      primero. `ParteEmbargable` toma todo lo que le toque hasta su saldo.
   3. **Voluntarias** (asociación, créditos y similares), por el `Orden` de la versión del concepto. Nunca dejan el
      neto por debajo de `MINIMO_INEMBARGABLE` vigente en el periodo.
   - Cada rebaja da una línea con **monto solicitado** y **monto aplicado**. Si se aplicó menos, alerta
     `rebajo_parcial` (o `rebajo_no_aplicado` si fue cero). Una **pensión** que no cabe completa da la alerta
     `pension_parcial`, que marca el resultado como **«requiere revisión»**: la lista de resultados lo destaca y no se
     puede dar por bueno sin mirarlo (Inc 37 lo exigirá antes de pagar).
   - Una rebaja `Porcentaje` se calcula sobre el **neto legal** (salario líquido). Con `saldo_inicial`, el monto
     solicitado nunca supera ese saldo.
   - **Periodos de menos de un mes** (quincenal, semanal…): los montos mensuales (rebajas `MontoFijo`, mínimo
     inembargable y límites de embargo) se prorratean por la fracción del mes que cubre el periodo (½ en quincenal). Los
     topes porcentuales se aplican sobre el neto legal **del periodo**.
   - **Parámetros sin aprobar:** si a una persona le hace falta un parámetro que no está aprobado (por ejemplo
     `MINIMO_INEMBARGABLE` o `EMBARGO_*`), la persona queda **con error** `parametro_no_aprobado` y sin neto. Nunca se
     omite la rebaja ni se lee una propuesta. Las personas sin rebajas que dependan de ese parámetro se calculan normal.
8. **Neto final y alertas.** Alertas: `cuenta_ausente`, `parametro_sin_validar` (configuración institucional con
   validación pendiente), `rebajo_parcial`, `rebajo_no_aplicado`, `pension_parcial`, `neto_bajo_minimo` (si las rebajas
   de ley ya lo dejan bajo el mínimo inembargable). Un neto negativo es imposible por construcción; si ocurriera, error
   `neto_negativo`.
9. **Adelanto de mitad de mes** (`PeriodoPago.FechaAdelanto`): el motor lo ignora en este incremento (Inc 37).

**Redondeo:** dos decimales, mitad hacia arriba, en cada línea; todo total es la suma de líneas ya redondeadas.

**Parámetros nuevos** (nacionales, con el ciclo de aprobación del Inc 28): `PENSION_TOPE` (tasa), `EMBARGO_FRACCION_1`
(tasa), `EMBARGO_FRACCION_2` (tasa), `EMBARGO_MULTIPLO` (monto usado como número). Los valores propuestos se basan en el
Código de Trabajo (art. 172) y la Ley de Pensiones Alimentarias; **deben confirmarse con asesoría legal antes de
producción** y quedan como propuestos hasta entonces. Mientras tanto, las personas con pensiones, embargos o rebajas
voluntarias quedan con error `parametro_no_aprobado` (§7.7). `MINIMO_INEMBARGABLE` está en el mismo caso (su valor se
confirma con el MTSS).

**Puntos a confirmar con asesoría legal** (no bloquean construir; cambian valores o el orden, no la estructura):
1. Los topes y fracciones propuestos (50 % pensión; 1/8 y 1/4 con multiplicador 3 en embargos).
2. Si la parte embargable se calcula sobre el líquido **después** de pensiones (como aquí) o sobre el líquido completo.
3. Si el piso del mínimo inembargable aplica también al aporte de la asociación solidarista.

## 8. Ejecución, API y pantallas

### 8.1. Ejecución

- `POST /planillas/corridas {periodoId}` crea la corrida `Pendiente` (un periodo abierto; 409 si ya hay una pendiente
  o en proceso).
- `PlanillasWorker` toma corridas con `FOR UPDATE SKIP LOCKED`, fija la institución antes de abrir la conexión, arma
  los insumos de cada persona (lectura), llama al motor (puro) y **confirma persona por persona**. Si se interrumpe,
  continúa con las que faltan. Meta: 1.000 personas en menos de cinco minutos.
- Personas: las de algún nombramiento vigente en el periodo (`IFuenteInsumos`, Inc 33), agrupadas por persona (§7.0);
  titular ausente y sustituto son dos resultados; el sustituto no hereda pluses (decisión del Inc 33).
- Cargas: cada tasa es su propia línea, redondeada por separado (no se redondea la tasa agregada; el caso «compuesto»
  da 103.820,83 solo así).

### 8.2. API

| Ruta | Permiso |
| --- | --- |
| `GET/POST /planillas/corridas`, `POST /planillas/corridas/{id}/anular` | `ver` / `calcular` |
| `GET /planillas/corridas/{id}/resultados` (lista con totales y alertas) | `ver` |
| `GET /planillas/resultados/{id}` (líneas, explicación, diferencia con la corrida anterior del periodo) | `ver`, con registro en bitácora (sin montos) |
| `GET/POST /planillas/personas/{id}/rebajos`, `POST /planillas/rebajos/{id}/cerrar` | `ver` / `calcular` |
| `POST /planillas/rebajos/lotes` (archivo), `GET /planillas/rebajos/lotes/{id}` | `calcular` / `ver` |
| `POST /planillas/revision/rebajos/{id}/{aprobar\|rechazar}`, `POST /planillas/revision/rebajos/lotes/{id}/{aprobar\|rechazar}` | `revisar`, otra persona |

### 8.3. Archivo de rebajas

Plantilla fija de Gente 360, CSV (UTF-8, separador `;`) o XLSX, una fila por rebaja: identificación de la persona,
código del concepto, forma, monto o tasa, saldo inicial, beneficiario (nombre e identificación), referencia, recibido
en, vigente desde, vigente hasta. La pantalla ofrece descargar la plantilla vacía. Cada fila se valida (persona con
nombramiento en la institución, concepto de naturaleza Rebajo aprobado, forma y montos coherentes, fechas); las válidas
quedan como rebajas propuestas del lote y las demás en la lista de errores. Aprobar el lote aprueba todas sus rebajas
propuestas de una vez (otra persona). Tamaño máximo: 5.000 filas o 5 MB.

### 8.4. Pantallas (Angular, `features/planillas`)

- **Precálculo:** elegir periodo, lanzar, ver avance; tabla de personas con bruto, rebajas de ley, otras rebajas, neto
  y alertas; filtro por alerta; totales del periodo. Sin botón de pago.
- **Detalle por persona:** líneas agrupadas (pagos, cargas, renta, rebajas, cargas patronales), cada una con «de dónde
  salió el dato», «qué regla se aplicó» y «qué cambió respecto de la corrida anterior».
- **Rebajas de la persona:** lista, alta a mano, cerrar vigencia.
- **Carga de rebajas:** subir archivo, ver filas válidas y errores; bandeja de revisión para aprobar o rechazar lotes y
  rebajas sueltas (oculta los botones a quien propuso).

## 9. Casos que deben pasar (pruebas automáticas del motor)

Los siete casos de referencia de `2026-12-25-planillas-entrega1-design.md` (límite exento, salario medio, igual con
dos hijos y cónyuge, tramo superior, ingreso el día 16, compuesto 800.000 + 120.000 + 17 puntos, prueba de redondeo),
con sus montos exactos de bruto, cargas de la persona, renta, neto y cargas patronales. Además:

- **Doble pago:** base 800.000, anualidades 120.000 y 17 puntos a 2.273, más un plus de tipo Puntos asignado al puesto
  → una sola línea de carrera por 38.641 y bruto 958.641. Un plus sin concepto aprobado o sin reconocimiento a la
  persona no se paga.
- **Quincenas:** salario de 1.500.000 y 75.000 de extras en la segunda quincena (vía pago manual): renta 32.500 y
  luego 43.750, total 76.250.
- **Punto que vence el día 15:** 10 puntos pagan 11.365, la mitad del mes.
- **Rebajas:** una pensión que se come casi todo el embargable y un embargo que queda parcial; una cuota voluntaria que
  no cabe sobre el mínimo inembargable (alerta `rebajo_no_aplicado`); dos embargos compartiendo la parte embargable por
  orden de recepción; un crédito cuyo saldo es menor que la cuota. Montos exactos a fijar en el plan con un cálculo
  independiente.
- **Salario global** con anualidades → error, no neto.
- **Aislamiento:** una persona de otra institución y un rol administrador sin permiso reservado no obtienen ningún
  monto.
- **Doble control:** quien propone una rebaja o carga un lote no puede aprobarlo.

## 10. Enfoques considerados

- **A. Rebaja de la persona como insumo propuesto ligado a un concepto «Rebajo»** (elegido). Reusa el doble control y
  la bandeja de insumos del Inc 33, y el concepto (con su clase) fija el orden y aparece con su nombre en el detalle.
  Costo: crear los conceptos de rebaja antes de registrar rebajas.
- **B. Módulo de rebajas con su propio catálogo de tipos.** Descartado: duplica conceptos y su aprobación, y el motor
  tendría dos fuentes.
- **C. Solo archivos que reemplazan la lista cada mes.** Descartado: no sirve para embargos y pensiones de larga
  duración con referencia judicial y saldo.
- **Dos entregas (35.1 motor + rebajas de ley; 35.2 otras rebajas).** Descartado por el usuario: una sola entrega.

## 11. Lo que queda al constructor

- La forma exacta de `InsumosPersona` y de la copia JSON del resultado (debe bastar para recalcular sin la base).
- Cómo se calcula «qué cambió respecto de la corrida anterior» (por concepto y clase).
- Índices y consultas para la meta de rendimiento.
- La librería para leer XLSX (preferir una que ya esté en la solución; si no hay, CSV primero y XLSX con una librería
  pequeña, sin macros).
