# Despliegue del Inc 31: concepto que paga cada plus

## 1. Migración

`Inc31PlusConcepto`, contexto `PlanillasDbContext`. Requiere respaldo previo y se aplica con el mismo comando de
`docs/despliegue-inc28.md`, paso 2. No siembra datos ni toca los existentes.

| Cambio | Efecto |
| --- | --- |
| `planilla.concepto.origen` | `General` o `CarreraProfesional`. **Los conceptos existentes quedan `General`** |
| Un solo concepto de carrera por institución | Índice único parcial `ux_concepto_carrera_por_institucion`; debe ser de naturaleza `Pago` |
| `planilla.plus_salarial.concepto_id` | Concepto que paga el plus; nulo = sin configurar |
| `fk_plus_salarial_concepto` | La base de datos solo admite conceptos de la misma institución, de naturaleza `Pago` y de origen `General` |

El origen no se puede cambiar después del alta. Si una institución ya había creado como `General` el concepto para los
puntos de carrera, debe crear otro con origen «Puntos de carrera profesional» y no usar el anterior.

## 2. Permisos

Sin permisos nuevos. Consulta `planilla.ver`; vincula o quita `planilla.configurar`. La versión del concepto la aprueba otra
persona con `planilla.revisar`.

## 3. Puesta en marcha por institución

1. En «Conceptos de planilla», proponer el concepto de carrera con origen «Puntos de carrera profesional» y aprobarlo con
   otra persona.
2. Proponer y aprobar un concepto por cada plus que se paga.
3. En «Pluses salariales», usar el botón «Concepto» de cada plus.
4. Revisar los pendientes de «Configuración de planilla»: no debe quedar ningún plus activo sin concepto o con uno no
   vigente.

Un plus «Listo para pagar» todavía no paga nada: falta el motor de cálculo y el reconocimiento a cada persona.

## 4. Reversión

`Down` elimina el origen y los vínculos. Los conceptos y los pluses se conservan.
