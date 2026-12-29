# Unificación de nómina y planillas — Diseño

Aprobado por el usuario el 28 de diciembre de 2026. Prevalece sobre
`2026-12-27-nomina-salarial-programa-design.md` y `2026-12-25-planillas-entrega1-design.md` cuando difieran.
Versión comentable: https://claude.ai/artifact/6nNvk1d8CCUAaf1DdtjDy1

## 1. Decisiones

1. Hay **un solo motor de cálculo y un solo pago**, ambos en planillas. Los sub-incrementos #5 y #6 de nómina se
   construyen allí.
2. La **escala salarial (#4) va antes que la estructura salarial (#3)**.
3. Cada plus se paga por medio de un `Concepto` aprobado (`plus_salarial.concepto_id`).
4. Los puntos de carrera profesional llegan únicamente desde el módulo de carrera (`NovedadCarrera`).
5. Un plus asignado al puesto (`plus_puesto`) **no paga**. Paga cuando se reconoce a la persona (`componente_persona`).

## 2. Dueño de cada dato

| Dato | Dueño |
| --- | --- |
| Monto del salario base | Escala salarial, por categoría y vigencia |
| Ocupación del puesto y sustituciones | Plazas y nombramientos |
| Pluses que admite un puesto | Manual de puestos (`planilla.plus_puesto`) |
| Plus reconocido a una persona | Planillas (`componente_persona`, Inc 33) |
| Puntos y valor del punto | Carrera profesional |
| Cotización, renta, aguinaldo y salario escolar de cada pago | `Concepto` / `ConceptoVersion` |
| Tasas, tramos y mínimos | Parámetros de planillas |
| Monto calculado y pagado | Planillas |

El motor calcula **por nombramiento, no por plaza**: desde el Inc 30 una plaza puede tener titular ausente y sustituto.

`manual-puestos.gestionar` no es un permiso reservado. Por eso asignar un plus al puesto nunca puede cambiar un pago.

## 3. Incrementos

| Incremento | Contenido | Depende de |
| --- | --- | --- |
| Inc 30 | Manual de Puestos Etapa 2 (nómina #2), en curso | Inc 29 |
| Inc 31 | Vínculo de plus a concepto y concepto reservado para carrera | Inc 29 |
| Inc 32 | Escala salarial (nómina #4) | Inc 30 |
| Inc 33 | Personas e insumos (antes «Inc 29» de planillas) | Inc 31 |
| Inc 34 | Estructura salarial legal (nómina #3) | Inc 30, 31 y 32 |
| Inc 35 | Motor: precálculo, cargas, renta y salario global (antes «Inc 30» de planillas; nómina #5) | Inc 32, 33 y 34 |
| Inc 36 | Novedades de tiempo (antes «Inc 31» de planillas) | Inc 35 y asistencia |
| Inc 37 | Rebajos, retroactivos, cierre, pago y vista en expediente (nómina #6) | Inc 36 |

Inc 32 e Inc 33 pueden construirse a la vez.

## 4. Reglas para quien construya

- **Escala:** ampliar `CategoriaSalarial`. No crear otro catálogo de montos. A una fecha, cada categoría devuelve un solo
  monto aprobado.
- **Estructura salarial:** la base se lee de la escala y no se edita allí.
- **Aumentos masivos:** crean una versión de la escala. El retroactivo espera al Inc 37.
- **Tablas de `planilla`:** nunca se otorga DELETE a `gente360_app`. Lo que se reemplaza queda retirado con fecha
  (patrón `columna_estructura_plus.retirada_en`). `NoFugaTests` lo verifica; toda tabla nueva se declara allí.
- **Ninguna pantalla ofrece pagar** antes del Inc 37.

## 5. Prueba contra doble pago (cierre del Inc 35)

Base de 800.000, anualidades de 120.000 y 17 puntos a 2.273, más un plus de tipo Puntos asignado al puesto.
Resultado: una sola línea de carrera por 38.641 y un bruto de 958.641. Debe fallar todo intento de pagar un plus sin
concepto aprobado o sin reconocimiento a la persona.

## 6. Decisiones

### Tomadas por el usuario el 28 de diciembre de 2026

| Decisión | Resolución | Aplica en |
| --- | --- | --- |
| Salario si la plaza y la escala difieren | **La escala manda.** La diferencia solo se informa en el reporte de datos faltantes; no bloquea. Mientras no exista la escala (Inc 32), el reporte indica «categoría sin monto aprobado en la escala» y omite la comparación | Inc 33 (reporte), Inc 35 (cálculo) |
| Pluses del puesto para la persona sustituta | **No los hereda.** Solo cuenta lo reconocido a la persona en `componente_persona` | Inc 33 |
| Frecuencia de pago | **Configurable por institución: mensual o quincenal.** La del IFAM queda sin definir; sin frecuencia no se genera el calendario | Inc 33 |

El detalle de cómo se aplican está en `docs/superpowers/plans/2026-12-28-planillas-insumos-inc33.md`.

### Pendientes

| Decisión | Propuesta | Necesaria para |
| --- | --- | --- |
| Frecuencia de pago del IFAM (valor concreto) | Mensual o quincenal; la configura la institución | Generar el calendario del IFAM |
| Monto mínimo inembargable | Confirmarlo con el MTSS | Inc 37 |
