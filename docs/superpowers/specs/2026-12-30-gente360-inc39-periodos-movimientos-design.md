# Inc 39 — Períodos, anualidades y movimientos en el expediente

Pedido del 30 de diciembre de 2026: mostrar en el expediente los períodos de vacaciones vigentes, las anualidades de la institución y las reconocidas, los períodos actuales y los reconocidos; y un historial de movimientos exportable, completo o por tipo, a Excel o PDF.

## Qué ya existía

- Saldo de vacaciones por período, en la pestaña Vacaciones.
- Antigüedad calculada desde la fecha base, con las licencias sin goce descontadas.
- Hoja de servicios (Inc 24) en Excel y PDF: cuatro secciones fijas, sin filtro.
- No había registro de anualidades. En planillas existe el componente de pago por persona, que lleva montos.

## Decisiones

| # | Decisión | Motivo |
|---|---|---|
| R-39-1 | El año de servicio se calcula desde la fecha de ingreso. Las licencias sin goce retrasan su cumplimiento. | La fecha base de antigüedad puede incluir tiempo de otras instituciones. |
| R-39-2 | Cumplir el año no reconoce la anualidad. La reconoce un registro aprobado con resolución. | La anualidad depende de requisitos que decide la institución. |
| R-39-3 | Una sola tabla, `reconocimiento_anualidad`, con origen `Institucion` u `OtraInstitucion`. | Mismo trámite, mismos estados y misma bitácora. |
| R-39-4 | Registra una persona y aprueba otra. Nadie registra ni resuelve lo propio. Se exige en la API y en la base. | Separación de funciones. |
| R-39-5 | No se admiten dos registros activos sobre el mismo año ni sobre el mismo tramo externo. | Evita el doble reconocimiento. |
| R-39-6 | El tiempo externo que coincide con el servicio en la institución se señala, no se bloquea. | Puede ser válido, por ejemplo docencia; lo valora quien aprueba. |
| R-39-7 | El registro no cambia el pago ni el saldo de vacaciones. | Eso exige una regla de negocio que no se ha definido. |
| R-39-8 | El historial se arma al consultarlo, desde los módulos que ya registran cada hecho. | Sin copias que se desactualicen. |
| R-39-9 | El historial no lleva diagnósticos, justificaciones ni montos. | Son datos sensibles que el reporte no necesita. |

## Permisos

- Consultar: `expediente.ver` y alcance de población. La persona consulta lo suyo en Mi expediente.
- Registrar y anular: `anualidades.gestionar`. Aprobar y rechazar: `anualidades.aprobar`. Son nuevos y no se asignan a ningún rol.
- En el historial de otra persona, las incapacidades exigen `incapacidades.registrar` y la carrera exige `carrera.ver`.

## Tipos de movimiento

Nombramientos, acciones de personal, ceses, vacaciones, permisos, incapacidades, horas extra, atestados, carrera profesional, anualidades y actualizaciones de datos.

## API

- `GET /personas/{id}/periodos`, `GET /me/periodos`
- `POST /personas/{id}/anualidades` y `/{rid}/aprobar|rechazar|anular`
- `GET /personas/{id}/movimientos[.xlsx|.pdf]?tipo&desde&hasta`, `GET /me/movimientos[.xlsx|.pdf]`

## Pendiente de definir

1. Si el tiempo reconocido debe aumentar los días de vacaciones por año.
2. Si la anualidad aprobada debe generar el componente de pago en planillas.
