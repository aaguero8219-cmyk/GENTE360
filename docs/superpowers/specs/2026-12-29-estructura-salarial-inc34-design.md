# Estructura Salarial Legal (Inc 34, nómina #3) — Diseño

Estado: borrador para aprobación del usuario (29 de diciembre de 2026).
Historia: RQ 08 v7, 08-06 «Estructura Salarial – Pestaña de Manual de Puestos».
Manda sobre este documento: `2026-12-28-unificacion-nomina-planillas-design.md`.
Programa: `2026-12-27-nomina-salarial-programa-design.md` (§8.2 anota la deuda del PUT de estructura).

## 1. Intención y el porqué

El Manual de Puestos ya dice qué pluses legales admite cada puesto (Inc 30), pero no dice **cuánto vale** cada uno.
Sin ese valor, el reconocimiento de un plus a una persona (`componente_persona`, Inc 33.2) solo puede pagarse si
alguien digita el monto a mano, y el motor de cálculo (Inc 35) no tiene de dónde derivarlo. Este incremento llena
ese hueco: el valor de cada plus se define **en cada puesto**, y la pestaña «Estructura salarial legal» del manual
muestra, por puesto, el salario base y sus pluses con montos.

Decisiones del usuario (29-dic-2026):

- El valor del plus se define **en cada puesto**, no una sola vez en el catálogo.
- Por ahora **cualquier combinación** de `Tipo` de plus y `TipoDato` de columna es válida (sin regla de homologación
  restrictiva). Debe quedar fácil de endurecer después.
- La regla de cálculo, la visibilidad de montos y «sin flujo de aprobación» de §5 fueron presentadas y aceptadas.

## 2. Objetivos

1. Activar la pestaña «Estructura salarial legal» del manual (hoy declarada y apagada en
   `manual-puestos-contenedor.component.ts`).
2. Guardar, por plus asignado a un puesto, el valor de cada columna de la estructura del plus, con vigencia por fecha
   e historial.
3. Calcular el monto de cada plus del puesto con una regla única, reutilizable por el motor (Inc 35).
4. Pagar la deuda §8.2: el `PUT /planillas/pluses/{id}/estructura` pasa a diff por `id` de columna.

## 3. No-objetivos

- Editar el salario base: se **lee** de la escala (`IEscalaSalarial`). La escala es el Inc 32.
- Pagar, precalcular o mostrar la estructura salarial de una persona en su expediente (Inc 35 y 37).
- Flujo de aprobación de los valores, ni meterlos al versionado/aprobación del manual (Inc 26).
- Regla de homologación `Tipo`↔`TipoDato`.
- Valor del punto de carrera profesional: es de Carrera.
- Heredar pluses al sustituto (decisión del motor).

## 4. Anti-objetivos

- Que un valor del puesto pueda cambiar un pago sin pasar por un permiso reservado de planillas.
- Que un monto aparezca en respuestas, bitácora o registros para quien no tiene `planilla.ver`.
- Un segundo lugar donde vivan el salario base o el esquema global/compuesto.
- Que guardar la estructura de un plus deje huérfanos los valores ya capturados.

## 5. Reglas de negocio

### 5.1. Salario base del puesto

- Categoría del puesto: `plaza.categoria_salarial_id`; si es nula, la de su `clase_puesto`. Si ninguna existe, el
  estado de la base es `SinCategoria`.
- Monto: `IEscalaSalarial.MontoAprobadoAsync(inst, categoriaId, hoyCR)`. Si devuelve null, estado `SinEscala` (es el
  caso de todo el sistema mientras no entre el Inc 32). Nunca se usa `categoria_salarial.salario_base` ni
  `plaza.monto_base` como sustituto.
- Esquema: lo da `MontoEscala.Tipo` (`BaseMasPluses` → compuesto, `Global` → global). Sin escala, se muestra el `Tipo`
  de la categoría solo como etiqueta, sin monto.

### 5.2. Valor de un plus en un puesto

Un valor es una fila por (plus asignado al puesto, columna vigente de la estructura del plus, vigencia). Según el
`TipoDato` de la columna:

| TipoDato | Qué se captura | Aporta al monto |
| --- | --- | --- |
| `Monetario` | monto (> 0, 2 decimales) | monto fijo |
| `MontoOPorcentaje` | modo `Monto` o `Porcentaje` + número | el monto, o `base × porcentaje / 100` |
| `CantidadDeMontoOPorcentaje` | modo `Monto` o `Porcentaje` + número | valor unitario × cantidad de la persona |
| `Numerico` | número | nada (informativo) |
| `Texto` | texto (máx. 200) | nada (informativo) |

- Porcentaje: mayor que 0 y hasta 100, con hasta 4 decimales. **Siempre sobre el salario base** (invariante del
  programa).
- Redondeo: cada aporte se redondea a 2 decimales, mitad hacia arriba (`MidpointRounding.AwayFromZero`), y luego se
  suman.
- Monto del plus en el puesto = suma de los aportes de sus columnas `Monetario` y `MontoOPorcentaje` («fijo») más,
  aparte, el valor unitario de sus columnas `CantidadDeMontoOPorcentaje` («por unidad»).
- Estados del cálculo de un plus: `Calculado`, `SinValores` (ninguna columna con valor vigente), `SinEscala` (hay un
  porcentaje y no hay base), `SegunPersona` (solo aporta por unidad), `SegunCarrera` (plus de tipo `Puntos`),
  `NoAplicaSalarioGlobal` (el esquema del puesto es global).
- Pluses de tipo `Puntos`: no admiten valores en el puesto (400 `plus_puntos_desde_carrera`).
- Puesto de salario global: se listan sus pluses, marcados `NoAplicaSalarioGlobal`; el total es el monto global.
- «Total fijo del puesto» = base + suma de los aportes fijos de los pluses en estado `Calculado`. Si la base no
  existe, no hay total.

### 5.3. Vigencia e historial

- Cada valor tiene `vigente_desde` (fecha, obligatoria) y `vigente_hasta` (fecha, nula = abierta). Dos valores de la
  misma (asignación, columna) no se traslapan.
- Registrar un valor nuevo cierra el vigente en `vigente_desde − 1`. `vigente_desde` del nuevo debe ser posterior al
  `vigente_desde` del que reemplaza.
- Nunca se sobrescribe ni se borra. Quitar un valor = cerrarlo con fecha.
- Retirar el plus del puesto (Inc 30) cierra sus valores abiertos a la fecha de hoy, en la misma operación.
- Sin flujo de aprobación.

### 5.4. Estructura del plus (deuda §8.2)

- `PUT /planillas/pluses/{id}/estructura` recibe columnas con `id` opcional: las que lo traen se actualizan (nombre y
  orden), las que no se crean, y las vigentes ausentes se retiran.
- Cambiar el `TipoDato` de una columna que conserva su `id` se rechaza (400 `tipo_dato_inmutable`): se retira y se
  crea otra.
- Retirar una columna no borra sus valores: quedan en el historial y dejan de contar (solo cuentan columnas vigentes).
- El índice único parcial por `orden` obliga a retirar/reordenar antes de insertar dentro de la misma transacción.

### 5.5. Permisos (corrige lo conversado)

- **Ver montos y valores:** `planilla.ver` con el módulo de planillas activo. Con solo `manual-puestos.ver` la pestaña
  muestra puestos y pluses (código y nombre), sin base, valores ni montos: esos campos viajan en null y la respuesta
  trae `veMontos: false` (mismo patrón de reserva que el motivo de ausencia del Inc 30).
- **Capturar o cerrar valores:** `planilla.configurar`, **no** `manual-puestos.gestionar`. Motivo: el doc de
  unificación apoya «asignar un plus al puesto nunca cambia un pago» en que `manual-puestos.gestionar` no es
  reservado. Estos valores sí alimentan el cálculo del pago cuando el reconocimiento a la persona no trae monto, así
  que deben quedar tras un permiso reservado. En la conversación se había dicho `manual-puestos.gestionar`; este
  documento lo cambia y se le señala al usuario al entregarlo.
- Sin permisos nuevos.

### 5.6. Precisiones (tras la revisión de constructor)

- **Permisos fuera de `/planillas`:** en los GET de `/manual-puestos` el permiso `planilla.ver` se evalúa a mano con el
  mismo mecanismo que reserva el motivo de ausencia del Inc 30, **sin bypass de administración** (patrón de planillas) y
  exigiendo el módulo activo. Con el módulo inactivo la pestaña sigue visible y `veMontos` es false.
- **Base faltante:** si alguna columna del plus necesita la base (modo `Porcentaje`) y no hay base, el plus entero queda
  `SinEscala` y no devuelve ningún monto parcial.
- **Plus mixto:** con aporte fijo y aporte por unidad, el estado es `Calculado` y vienen `MontoFijo` y `MontoPorUnidad`.
  `SegunPersona` es solo para el plus sin aporte fijo. El total fijo del puesto suma el `MontoFijo` de todo plus que lo
  tenga.
- **Captura parcial:** las columnas omitidas en `valores` conservan su valor. Un valor idéntico al vigente no crea fila.
  Un `vigenteDesde` igual o anterior al del valor que reemplaza se rechaza (`fecha_invalida`).
- **Fechas:** `vigenteDesde` no puede ser anterior a la fecha de asignación del plus al puesto; puede ser pasada o
  futura. Como nada paga antes del Inc 37, el efecto retroactivo sobre pagos se trata allí.
- **Cerrar:** `vigenteHasta` mayor o igual a `vigente_desde`; puede ser futura.
- **Columna retirada:** al guardar la estructura, los valores abiertos de las columnas retiradas se cierran con la fecha
  de hoy y `cerrado_por` = quien guardó la estructura.
- **Reasignación:** si un plus se retira del puesto y luego se vuelve a asignar, es otra fila de `plus_puesto`; los
  valores no se heredan y se capturan de nuevo.
- **Diff de estructura:** el orden es la posición en el arreglo. Un `id` que no es del plus o que ya está retirado da
  400 (`columna_no_vigente`).
- **Bloqueos:** la captura de valores toma primero la fila del plus (`FOR SHARE`) y luego la de la plaza; el guardado de
  estructura toma solo la del plus (`FOR UPDATE`). Así se serializan sin interbloqueo.
- **Sustitución:** los valores son del puesto (`plazaId`). Qué nombramiento los recibe lo resuelve el motor (Inc 35).

## 6. Enfoques considerados

1. **Tabla de valores por (asignación, columna)** — elegida. Respeta la estructura de columnas del #1, se valida por
   tipo y se consulta por fecha.
2. Bloque JSON dentro de `plus_puesto`: sin validación en BD, sin vigencia por columna, difícil de consultar para el
   motor.
3. Campos fijos de monto/porcentaje en `plus_puesto`: ignora la estructura de columnas y no cubre pluses con más de
   un componente.

## 7. Diseño

### 7.1. Datos (esquema `planilla`, `PlanillasDbContext`)

Tabla `planilla.valor_plus_puesto`:

| Columna | Tipo | Nota |
| --- | --- | --- |
| `id` | bigint identity always | |
| `institucion_id` | bigint | RLS |
| `plus_puesto_id` | bigint | FK compuesta `(plus_puesto_id, institucion_id)` → `plus_puesto` |
| `columna_id` | bigint | FK compuesta `(columna_id, institucion_id)` → `columna_estructura_plus` |
| `modo` | varchar(12) null | `Monto` \| `Porcentaje`; obligatorio en los dos tipos «…OPorcentaje», nulo en el resto |
| `valor_numero` | numeric(18,4) null | |
| `valor_texto` | varchar(200) null | |
| `vigente_desde` | date | |
| `vigente_hasta` | date null | `>= vigente_desde` |
| `registrado_por`, `registrado_en` | bigint, timestamptz | |
| `cerrado_por`, `cerrado_en` | bigint null, timestamptz null | |

- `EXCLUDE` sin traslape por `(institucion_id, plus_puesto_id, columna_id)` sobre el rango de fechas.
- CHECK: exactamente uno de `valor_numero` / `valor_texto`; `modo` coherente; porcentaje en `(0, 100]`.
- La coherencia valor↔`TipoDato` de la columna y «la columna pertenece al plus de la asignación» se validan en el
  servicio dentro de la transacción (con la fila de la plaza bloqueada, como en el Inc 30).
- RLS `ENABLE` + política `aislamiento_institucion` + GRANT `SELECT, INSERT, UPDATE` a `gente360_app` (sin DELETE).
- Trigger: una fila solo admite pasar `vigente_hasta`, `cerrado_por` y `cerrado_en` de nulo a valor.
- `plus_puesto` y `columna_estructura_plus` necesitan clave alterna `(id, institucion_id)` si aún no la tienen.
- Declarar la tabla en `NoFugaTests.TablasSinSembrar`.
- Migración: `Inc34ValorPlusPuesto` en `Migraciones/Planillas/`.

### 7.2. Dominio

- `ValorPlusPuesto` (entidad) y `ModoValor` (enum) en `Gente360.Dominio/Planillas/Pluses/`.
- `CalculadorPlusPuesto` (puro, sin BD): recibe `TipoPlus`, columnas vigentes con su valor, base (`decimal?`),
  esquema y devuelve `ResultadoPlusPuesto(Estado, MontoFijo?, MontoPorUnidad?)`. Sobrecarga con `cantidad` que
  devuelve el monto para una persona: `MontoFijo + MontoPorUnidad × cantidad`.
- `IEstructuraSalarial` (costura para el Inc 35):
  `Task<ResultadoPlusPuesto?> PlusDelPuestoAsync(long inst, long plazaId, long plusId, DateOnly fecha, CancellationToken ct)`
  y `Task<EstructuraPuesto> PuestoAsync(long inst, long plazaId, DateOnly fecha, CancellationToken ct)`.

### 7.3. API

Bajo `/manual-puestos` (autenticado, `manual-puestos.ver`):

- `GET /manual-puestos/clases/{claseId}/estructura-salarial` → puestos de la clase (plazas no eliminadas, mismas
  reglas de visibilidad que la estructura organizacional del Inc 30), cada uno con base, esquema, pluses, estado y
  montos, y `veMontos`.
- `GET /manual-puestos/puestos/{plazaId}/estructura-salarial` → detalle: por plus, columnas vigentes con su valor
  vigente y el historial de valores. 404 si la plaza no existe o está eliminada.

Bajo `/planillas` (módulo activo + `planilla.configurar`):

- `PUT /planillas/puestos/{plazaId}/pluses/{plusId}/valores` → cuerpo
  `{ vigenteDesde, valores: [{ columnaId, modo?, numero?, texto? }] }`. Registra los valores enviados (cerrando los
  que reemplaza) en una transacción. Todos los errores de validación juntos en un 400.
- `POST /planillas/puestos/{plazaId}/pluses/{plusId}/valores/{valorId}/cerrar` → cuerpo `{ vigenteHasta }`.

Errores: `plus_no_asignado` (409), `plus_puntos_desde_carrera` (400), `columna_no_vigente` (400),
`valor_invalido` (400), `fecha_invalida` (400).

Bitácora, después del commit, solo ids y códigos, nunca valores ni montos: `puesto_plus_valor_registrado`,
`puesto_plus_valor_cerrado` (entidad `plaza`), como literales completos (`GeneradorVocabularioTests`).

### 7.4. Frontend (Angular 22, standalone + signals)

- `features/manual-puestos/estructura-salarial-legal.ts|html`: lista de puestos de la clase; cada puesto se expande y
  muestra base, esquema, tabla de pluses (valor en el puesto, monto, estado) y total fijo. Activa la pestaña
  `salarial` del contenedor.
- `valores-plus-modal.ts`: captura por columna según `TipoDato`, fecha «Rige desde», e historial. Visible solo con
  `planilla.configurar`.
- Sin `planilla.ver`: la tabla muestra código y nombre del plus y el aviso «Los montos requieren acceso a planillas».
- `features/planillas/pluses.ts` y `core/api/planillas.api.ts`: las columnas viajan con `id`.
- Textos: sin tildes literales en `.ts` (`\uXXXX`); entidades HTML en `.html`.

## 8. Decisiones mías (revisables)

- Capturar valores exige `planilla.configurar` (§5.5), en lugar de `manual-puestos.gestionar`.
- Vigencia por fecha en lugar de solo marca de tiempo, para que el motor calcule igual hoy y en un retroactivo.
- Porcentaje acotado a `(0, 100]`.
- Categoría del puesto: la de la plaza y, si falta, la de la clase.
- Se construye antes del Inc 32 contra `IEscalaSalarial`; hasta entonces toda base sale `SinEscala`.
- `Numerico` y `Texto` no aportan al monto.

## 9. Qué queda al criterio del constructor

- Nombres internos de DTO, forma exacta del historial y de los mensajes de validación.
- Si la clave alterna `(id, institucion_id)` requiere su propia migración previa.
- Diseño visual fino de la pestaña (seguir el de «Estructura organizacional» del Inc 30).

## 10. Casos que las pruebas deben fijar

1. Base 1.250.000 y columna `MontoOPorcentaje` en 65 % → 812.500; con escala nula → `SinEscala`, sin monto.
2. Plus con columna `CantidadDeMontoOPorcentaje` de 18.000 → `SegunPersona`; con cantidad 7 → 126.000.
3. Reemplazar un valor cierra el anterior el día previo; dos valores traslapados los rechaza la BD.
4. Guardar la estructura del plus renombrando una columna conserva su `id` y sus valores; retirarla deja de contarla.
5. Con solo `manual-puestos.ver`: `veMontos = false` y ningún número en la respuesta.
6. `manual-puestos.gestionar` sin `planilla.configurar` recibe 403 al capturar.
7. Retirar el plus del puesto cierra sus valores abiertos.
8. Plus de tipo `Puntos`: 400 al capturar; estado `SegunCarrera` al leer.
9. Otra institución no ve ni cambia valores (RLS).
