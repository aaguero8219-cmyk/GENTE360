# Despliegue del Inc 33.2: personas e insumos

Vínculo usuario-persona confirmado, pluses reconocidos a la persona, novedades (sincronizadas y manuales), reporte de datos
faltantes y aviso previo al corte. Todavía no calcula ni paga (eso es el Inc 35).
Base: `docs/despliegue-inc33.md` (Inc 33.1).

## 1. Antes de desplegar

- Respaldar la base de datos.
- Las llaves de cifrado (`DataProtection:Ruta`) siguen siendo las del Inc 33.1; confirmar que están en el respaldo periódico.

## 2. Migraciones

Aplicar en este orden, con el mismo comando de `docs/despliegue-inc28.md`, paso 2 (cambiando `--context`):

1. `Gente360DbContext`: `Inc332VinculoPersona`.
2. `PlanillasDbContext`: `Inc332ComponentePersona` e `Inc332Novedad`.

No siembran datos de negocio. El primer contexto debe ir antes: el vínculo confirmado lo exige la pantalla de planilla.

| Cambio | Reglas en la base de datos |
| --- | --- |
| `usuario.persona_confirmada_id` | Solo puede ser nula o igual a `persona_id` (CHECK). Un trigger la anula al cambiar `persona_id`, al poner `debe_cambiar_clave` o al reactivar al usuario, y un usuario nuevo nace sin confirmar, aunque el cambio se haga por SQL directo |
| `componente_persona` | Otra persona aprueba; nadie resuelve lo propio; lo aprobado solo se cierra; lo rechazado no cambia; cantidad mayor que cero; vigencias sin traslapes (EXCLUDE) |
| `novedad_planilla` | Solo las transiciones de estado admitidas; la manual exige concepto de pago y un solo importe (monto o cantidad); otra persona la aprueba; nadie la resuelve ni la anula sobre sus propios datos; `anulada_por` y `anulada_en` van juntos |

Las dos tablas nuevas llevan `aislamiento_institucion` (RLS) y la aplicación solo tiene SELECT, INSERT y UPDATE: ninguna otorga DELETE.

Verificado el 29-dic-2026 sobre una copia de QA: ambas migraciones se aplican, el respaldo de vínculos confirma lo esperado y
`Down` de cada una las deja sin rastro (ver reversión, sección 6).

## 3. Permisos

Sin permisos nuevos.

| Pantalla | Permiso |
| --- | --- |
| Novedades (sincronizadas y manuales) | `planilla.ver`; sincronizar y proponer, `planilla.calcular`; aprobar y rechazar, `planilla.revisar`; anular una propuesta, `planilla.calcular`; anular una aprobada, `planilla.revisar` |
| Datos faltantes | `planilla.ver` |
| Pluses reconocidos (en Personas de planilla) | `planilla.ver`; proponer, `planilla.calcular`; aprobar o rechazar, `planilla.revisar` (en «Por revisar») |
| Vínculos usuario-persona (en Accesos reservados) | Solo la custodia de planilla, con reautenticación |
| Mi planilla | Módulo activo y vínculo confirmado |

## 4. Puesta en marcha

1. **Vínculos existentes.** La migración confirma todo vínculo usuario-persona que ya exista, salvo el de quien tenga una clave
   temporal (`debe_cambiar_clave`): ese usuario debe cambiarla y luego la custodia confirma su vínculo. Quienes ya usan «Mi planilla» no
   pierden el acceso.
2. **Base demo nueva.** Los vínculos nacen sin confirmar: la custodia los confirma en Accesos reservados > Planilla > Vínculos.
   Desde entonces, religar a una persona, reactivar a un usuario o restablecerle la clave anula la confirmación y suspende sus
   accesos de planilla hasta que la custodia confirme otra vez.
3. **Primera sincronización.** En «Novedades», pulsar «Sincronizar»: lee nombramientos, ceses y carrera, y registra las novedades con
   su huella. Repetirla sin cambios en los datos no genera novedades nuevas.
4. Reconocer a cada persona los pluses que le correspondan (proponer y aprobar con otra persona) y revisar «Datos faltantes» antes
   del corte.
5. Dos días antes del corte de novedades de cada periodo abierto, llega un correo a quienes tienen `planilla.calcular` o `planilla.revisar` si quedan pendientes (novedades propuestas o con error, y esquemas, pluses, cuentas o créditos por resolver). El aviso solo lleva conteos y fechas, sin montos. Si no hay pendientes, no se envía.

## 5. Límites de esta entrega

- Un crédito fiscal cuyo dependiente fue dado de baja solo se informa (`credito_dependiente_sin_registro`); no se cierra solo. Lo cierra
  la persona responsable hasta definir la norma.
- Las novedades manuales se aprueban solo en la pantalla de novedades; no aparecen en «Por revisar».
- Las novedades de tipo `Ingreso` y `Movimiento` no entran en la huella: solo cambian por los datos propios del nombramiento, no por
  cambios en el puesto o la unidad.
- Riesgo residual: un segundo usuario sin persona ligada que tenga `planilla.revisar` podría aprobar lo que propone la misma persona
  con otra cuenta. Corregirlo exige una regla de unicidad usuario-persona, que se plantea como incremento aparte; mientras tanto,
  asignar `planilla.revisar` solo a usuarios ligados a una persona.
- Anular una novedad Aprobada exige `planilla.revisar`, nadie la anula sobre sus propios datos, y `anulada_por` registra quién lo hizo.

## 6. Reversión

Cada migración tiene `Down`. Revertir en orden inverso:
`Inc332Novedad`, luego `Inc332ComponentePersona` (ambas en `PlanillasDbContext`) y por último `Inc332VinculoPersona` (`Gente360DbContext`).
El comando es el `database update` de `docs/despliegue-inc28.md` apuntando a la migración previa
(`Inc33AdelantoResponsable` y `Inc271CadenaPlazo`, respectivamente).
`Down` elimina las dos tablas nuevas con sus datos y la columna `persona_confirmada_id` con su trigger, función y CHECK;
los vínculos quedan como estaban, sin confirmación.
