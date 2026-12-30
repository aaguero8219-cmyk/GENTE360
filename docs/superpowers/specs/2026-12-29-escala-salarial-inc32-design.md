# Inc 32 — Escala salarial (nómina #4) — Diseño

Estado: borrador para aprobación del usuario (29 de diciembre de 2026).
Manda sobre este documento: `2026-12-28-unificacion-nomina-planillas-design.md`.
Fuente funcional: RQ 08 v7, historia «RQ 08 02 – Modificación al módulo de Escala».

## 1. Intención y el porqué

Gente 360 necesita **la escala salarial oficial de la institución**: para cada categoría salarial, el monto
base aprobado que rige desde una fecha. Es el dueño del «monto del salario base» (unificación §2). Hoy:

- `CategoriaSalarial` guarda `SalarioBase` y `MontoGlobal`, pero sin versión ni aprobación.
- Por eso el Inc 33.2 dejó la costura `IEscalaSalarial` con `EscalaSalarialSinAprobar` (siempre `null`), y el
  reporte de datos faltantes informa `escala_sin_aprobar` a todos.

El Inc 32 llena esa costura: una escala se arma, se notifica, la aprueba otra persona y desde su fecha de
aplicación es la fuente del salario base. El motor (Inc 35) y el reporte de datos faltantes la leen por
`IEscalaSalarial.MontoAprobadoAsync`.

## 2. Objetivos, no-objetivos y anti-objetivos

**Objetivos**

1. Escalas numeradas y versionadas por institución, con historial completo.
2. Armar una escala nueva a partir de la última aprobada aplicando un aumento (monto o porcentaje), distinto
   para categorías profesionales y no profesionales, con corrección manual por línea.
3. Notificar «Escala lista para aprobación» al enviarla a aprobar.
4. Aprobación por otra persona, con fecha de aplicación obligatoria.
5. A una fecha, cada categoría devuelve **un solo** monto aprobado.
6. Reemplazar `EscalaSalarialSinAprobar` por la implementación real.

**No-objetivos (quedan para otros incrementos)**

- Generar acciones de personal al aprobar (aumento / «actualización de información»), tope de salario global,
  quitar pluses al alcanzar el global: **Inc 35** (decisión del usuario, opción 1).
- Retroactivos: **Inc 37**.
- Estructura salarial por persona: **Inc 34**.

**Anti-objetivos (sería un fracaso aunque funcione)**

- Que una escala sin aprobar, o una persona sola, cambie un monto que se paga.
- Que dos escalas aprobadas den dos montos distintos para la misma categoría y fecha.
- Que se pueda editar o borrar una escala aprobada (la historia es la prueba de qué rigió).
- Que se creen identificadores nuevos de categoría por cada escala (las plazas, el Manual y carrera apuntan a
  `categoria_salarial.id`).

## 3. Restricciones

- Reglas de la unificación §4: ampliar `CategoriaSalarial`, no crear otro catálogo de montos; nunca DELETE a
  `gente360_app` en tablas de `planilla`; lo reemplazado queda retirado con fecha; toda tabla nueva se declara en
  `NoFugaTests`; ninguna pantalla ofrece pagar.
- RLS con la política `aislamiento_institucion` y GRANT sin DELETE en toda tabla nueva.
- Patrón de doble control ya usado en planillas (`ParametroInstitucion`, `ConceptoVersion`): propone quien tiene
  `planilla.configurar`, resuelve **otra** persona con `planilla.revisar` (acceso reservado con custodia).
- Convenciones del repo: strings C# sin tildes directas (escapes `\u00f3`), Angular con signals y `@if`/`@for`.

## 4. Enfoques considerados

| Enfoque | Qué es | Veredicto |
| --- | --- | --- |
| **A. Escala con detalle** | Encabezado `escala_salarial` + una línea por categoría | **Elegido por el usuario.** Calza con «escala número N», conserva historial y los datos del aumento que usará el Inc 35. |
| B. Versionar la categoría | Filas nuevas de `categoria_salarial` por vigencia | Descartado: cambia identificadores que plazas, Manual y carrera ya usan. |
| C. Historial de montos suelto | Montos por categoría sin encabezado | Descartado: no hay escala que notificar ni aprobar de una vez. |

## 5. Diseño

### 5.1 Datos (esquema `planilla`, `PlanillasDbContext`)

**`planilla.escala_salarial`** (encabezado)

| Campo | Notas |
| --- | --- |
| `id`, `institucion_id` | RLS |
| `numero` | entero, consecutivo por institución, único (`institucion_id`, `numero`) |
| `estado` | `Borrador` → `PorAprobar` → `Aprobada` / `Rechazada`; `Borrador` o `PorAprobar` → `Anulada` |
| `fecha_aplicacion` | obligatoria para enviar a aprobar |
| `aplica_salario_global` | bool, el check del RQ; aquí solo se guarda, lo usa el Inc 35 |
| `tipo_aumento_profesional`, `valor_aumento_profesional` | `Monto` o `Porcentaje` + valor (nullable en la escala inicial) |
| `tipo_aumento_no_profesional`, `valor_aumento_no_profesional` | igual |
| `escala_base_id` | FK a la escala aprobada de la que se partió (null en la inicial) |
| `resolucion`, `observacion` | texto |
| `creada_por/en`, `enviada_por/en`, `resuelta_por/en`, `motivo_rechazo`, `anulada_por/en` | trazabilidad |

Validación del RQ: si `aplica_salario_global` está marcado, los valores de aumento no pueden ser cero.

**`planilla.escala_salarial_linea`** (una por categoría activa al armar)

| Campo | Notas |
| --- | --- |
| `id`, `institucion_id`, `escala_id`, `categoria_salarial_id` | único (`escala_id`, `categoria_salarial_id`); FK a `public.categoria_salarial` |
| `profesional` | copia del dato de la categoría al armar (lo que se aplicó) |
| `monto_base_anterior`, `monto_global_anterior` | de la escala base (o del catálogo en la inicial) |
| `monto_base`, `monto_global` | resultado; `monto_global` solo para categorías de tipo `Global` |
| `ajustada_a_mano` | bool, la línea se corrigió después de aplicar el aumento |

Mientras la escala está en `Borrador`, las líneas se pueden corregir. Desde `PorAprobar` el encabezado y sus
líneas son inmutables (trigger en BD, como en conceptos); para cambiar algo se rechaza o se anula y se arma otra.

**Ampliación de `public.categoria_salarial`**: nueva columna `profesional` (bool, default `false`), editable en el
catálogo con `catalogos.editar`. Hoy no hay un dato directo que diga si una categoría es profesional
(`TipoCategoriaGrado` vive en el grado académico del Manual, no en la categoría). *Decisión mía; ver §7.*

### 5.2 Reglas

1. **Monto vigente:** para (`categoria`, `fecha`) se toma la línea de la escala `Aprobada` con mayor
   `fecha_aplicacion <= fecha`. Unicidad: índice único parcial (`institucion_id`, `fecha_aplicacion`) donde
   `estado = 'Aprobada'`; así nunca hay dos montos para la misma fecha.
2. **Aplicación del aumento:** `Porcentaje` → `monto_anterior * (1 + valor/100)`; `Monto` → `monto_anterior + valor`,
   por línea según `profesional`. Redondeo a 2 decimales, `MidpointRounding.AwayFromZero`. Se aplica a `monto_base`
   y, en categorías `Global`, también a `monto_global`. Todas las categorías activas entran a la escala, apliquen o
   no aumento (RQ punto 3); discriminar a quién se le da es del Inc 35.
3. **Escala inicial:** si la institución no tiene ninguna escala aprobada, «Armar escala» crea la escala 1 copiando
   `SalarioBase`/`MontoGlobal` actuales de cada categoría, sin aumento. Pasa por la misma aprobación.
4. **Una sola escala abierta** (`Borrador` o `PorAprobar`) por institución a la vez.
5. **Fecha de aplicación** posterior a la de la última escala aprobada. Puede ser pasada respecto de hoy (el
   retroactivo que eso implique lo resuelve el Inc 37; aquí solo se registra).
6. **Aprobar/rechazar:** requiere `planilla.revisar`, confirmación de identidad (step-up, como en acciones de
   personal) y que quien resuelve no sea quien armó ni quien envió la escala.
7. **Catálogo:** `SalarioBase` y `MontoGlobal` de `CategoriaSalarial` dejan de editarse a mano (regla 15 los mantiene); el catálogo muestra el
   monto vigente hoy según la escala (o el valor histórico, marcado «sin escala aprobada», si aún no hay ninguna).
   Una categoría nueva entra a la siguiente escala que se arme; hasta entonces `IEscalaSalarial` devuelve `null`
   para ella.
8. **Categorías que entran al armar:** `Activo` y (`VigenteHasta` nula o `>= fecha_aplicacion`). Si se cambia la
   fecha de aplicación en borrador, se recalcula qué categorías entran.
9. **La línea congela el tipo:** cada línea copia el `Tipo` de la categoría (`BaseMasPluses` o `Global`) además de
   `profesional`; `IEscalaSalarial` usa el tipo de la línea, no el del catálogo vivo. Desactivar o cambiar una
   categoría con la escala abierta no altera las líneas.
10. **Montos obligatorios para enviar:** toda línea necesita `monto_base > 0`, y las de tipo `Global` además
    `monto_global > 0`. Si alguna falta (por ejemplo, una categoría sin `SalarioBase` en la escala inicial), enviar
    responde `linea_sin_monto` con las categorías afectadas. `MontoAprobadoAsync` nunca encuentra líneas sin monto.
11. **Aumentos:** valor `>= 0` (cero = sin aumento para ese grupo); no se aceptan negativos.
12. **Fecha estrictamente posterior** a la mayor `fecha_aplicacion` entre las escalas `Aprobada`; se valida al
    enviar y otra vez al aprobar. Las anuladas y rechazadas no cuentan. El índice único parcial queda como
    segunda barrera.
13. **Separación de funciones:** quien aprueba o rechaza no puede ser quien armó ni quien envió (`misma_persona`).
    Anular lo puede hacer cualquiera con `planilla.configurar`, incluido quien armó.
14. **Aviso de profesionales:** si los aumentos profesional y no profesional son distintos y ninguna categoría
    activa está marcada como profesional, la pantalla avisa antes de enviar (no bloquea).

15. **Copia automática al catálogo (decisión del usuario).** Cuando una escala `Aprobada` alcanza su
    `fecha_aplicacion` (fecha de Costa Rica), sus montos se copian a `categoria_salarial.salario_base` y
    `monto_global` de cada categoría con línea en esa escala, y `resolucion_escala` toma «Escala N». Se hace al
    aprobar si la fecha ya llegó, y si no, en un paso diario del worker de planillas; la operación es idempotente
    (copia la escala vigente hoy por regla 1, no "la última aprobada"). Cada categoría cambiada deja bitácora
    `categoria_salarial_monto_por_escala` con monto anterior y nuevo. Así horas extra (snapshot del salario base),
    constancias y demás lectores actuales del catálogo siguen los montos aprobados **sin cambiar su código**.
    Mientras la institución no tenga ninguna escala aprobada, el catálogo queda como está hoy.
16. **Nadie más escribe montos en el catálogo:** `ClasificacionEndpoints` deja de aceptar cambios a
    `salarioBase`/`montoGlobal` (responde `monto_por_escala` si vienen distintos del actual; al dar de alta una
    categoría sí se aceptan, como valor de partida para la siguiente escala) y `ImportadorRelacionPuestos` deja de
    escribirlos (sigue leyéndolos).

### 5.3 Notificación

Al pasar a `PorAprobar` se emite el evento `escala_salarial_por_aprobar` por el sistema de notificaciones del
Inc 12, a quienes tienen `planilla.revisar` en la institución. Asunto «Escala lista para aprobación»; cuerpo «La
escala número [N] está lista para aprobar.» Sin montos. El RQ habla de un «Grupo de notificación»: en Gente 360
ese grupo son los titulares de `planilla.revisar`, **sin incluir a quien envió**. Canales: los que el Inc 12 ya
usa para eventos de aprobación. *Decisión mía.*

### 5.4 Bitácora

Acciones literales: `categoria_salarial_monto_por_escala`, `escala_salarial_creada`, `escala_salarial_linea_ajustada`, `escala_salarial_enviada`,
`escala_salarial_aprobada`, `escala_salarial_rechazada`, `escala_salarial_anulada`. Se agregan al mapa de
`GeneradorEventos` (la prueba `GeneradorVocabularioTests` exige literales completos).

### 5.5 API

Bajo `/planillas/escalas`:

- `GET /` lista (número, estado, fecha de aplicación, totales); `GET /{id}` encabezado + líneas;
  `GET /vigente?fecha=` monto por categoría a una fecha. Ver: `planilla.configurar` o `planilla.revisar`.
- `POST /` arma (inicial o a partir de la última aprobada, con los aumentos); `PUT /{id}/lineas/{lineaId}`
  corrige una línea; `PUT /{id}` cambia encabezado; `POST /{id}/enviar`; `POST /{id}/anular`: `planilla.configurar`.
- `POST /{id}/aprobar`, `POST /{id}/rechazar`: `planilla.revisar` + step-up.

Errores con el formato ya usado en planillas (`{codigo, mensaje}`): `escala_abierta`, `fecha_no_posterior`,
`aumento_cero_con_global`, `misma_persona`, `escala_inmutable`.

### 5.6 Integración

- `EscalaSalarialAprobada : IEscalaSalarial` reemplaza a `EscalaSalarialSinAprobar` en `Program.cs`; devuelve
  `MontoEscala(monto_base o monto_global según el tipo de la categoría, tipo, fecha_aplicacion)`.
- `ReporteDatosFaltantes` no cambia: al haber escala aprobada deja de informar `escala_sin_aprobar` y empieza a
  comparar con la plaza (`diferencia_plaza_escala`, Alerta, nunca bloquea — decisión D1 del Inc 33).

### 5.7 Pantallas (Angular)

- **Planillas → Escala salarial** (nombre del RQ): lista de escalas con estado y fecha de aplicación.
- **Armar escala**: fecha de aplicación, check «Salario global», aumento profesional y no profesional (monto o
  porcentaje). Muestra dos tablas, categorías profesionales y no profesionales (RQ punto 2), con monto anterior,
  nuevo y la marca de ajuste manual; cada línea es editable en borrador.
- **Detalle**: botones Enviar / Anular (configurar) y Aprobar / Rechazar (revisar; solo visibles con ese permiso).
- **Catálogo de categorías**: montos en solo lectura con enlace a la escala vigente; nuevo check «Profesional».

### 5.8 Migraciones y despliegue

- Contexto principal: `Inc32CategoriaProfesional` (columna `profesional`).
- Planillas: `Inc32EscalaSalarial` (2 tablas, RLS, política, GRANT sin DELETE, triggers de inmutabilidad e índice
  único parcial).
- Sin permisos nuevos. Doc `docs/despliegue-inc32.md`. En producción no se arma la escala inicial: la arma y aprueba
  el personal real.

## 6. Lo que queda al constructor

Nombres de clases y archivos, división en tareas, forma exacta de los DTO, diseño visual dentro del estándar de
pantallas de planillas, y el texto de mensajes de validación.

## 7. Decisiones mías (para revisar)

1. Profesional / no profesional como columna nueva `profesional` en la categoría, marcada a mano por RH.
2. Aprobación con `planilla.revisar` (acceso reservado) y armado con `planilla.configurar`: sin permisos nuevos y
   con el mismo doble control de planillas; el «Grupo de notificación» son los titulares de `planilla.revisar`.
3. Una sola escala abierta a la vez por institución.
4. La fecha de aplicación puede quedar en el pasado; el efecto retroactivo es del Inc 37.
5. La escala inicial se arma desde los montos actuales del catálogo y también se aprueba.
6. Redondeo a 2 decimales, mitad hacia arriba.
7. Reglas 8 a 14 de §5.2 (qué categorías entran, tipo congelado en la línea, montos obligatorios, aumentos no
   negativos, fecha estrictamente posterior, quién puede anular, aviso de profesionales).
