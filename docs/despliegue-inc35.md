# Despliegue del Inc 35: motor de cálculo de planilla

Primer cálculo de planilla: rebajos por persona (pensión alimentaria, embargo, voluntario), carga masiva de rebajos por lote,
corridas de cálculo (worker en segundo plano) y resultados por persona con líneas y alertas. Todavía no genera pagos ni asientos.
Base: `docs/despliegue-inc33-2.md` y `docs/despliegue-inc32.md` (mismo procedimiento de migraciones).

## 1. Antes de desplegar

- Respaldar la base de cada ambiente:
  `docker exec gente360-pg-{qa,prod} pg_dump -U postgres -d gente360 -Fc > respaldo-pre-inc35.dump`.
- Aplicar primero, si faltan, las migraciones anteriores de planillas (Inc 33.2 y Inc 34).

## 2. Migración

Una sola, en `PlanillasDbContext`: `Inc35Motor`. Compilar primero (con `--no-build` sale el binario viejo) y aplicar un script
idempotente por ambiente:

```
dotnet build backend
dotnet ef migrations script --idempotent --context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura | docker exec -i gente360-pg-qa psql -U postgres -d gente360 -v ON_ERROR_STOP=1
dotnet ef migrations script --idempotent --context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura | docker exec -i gente360-pg-prod psql -U postgres -d gente360 -v ON_ERROR_STOP=1
```

Aplicar primero a QA, verificar (sección 3) y luego a producción.

| Cambio | Reglas en la base de datos |
| --- | --- |
| `concepto.clase_rebajo` y `concepto.es_rebajo` (generada) | `ck_concepto_clase_rebajo`: solo los conceptos de naturaleza `Rebajo` llevan clase, y debe ser `PensionAlimentaria`, `Embargo` o `Voluntario`. `uq_concepto_es_rebajo` sostiene la llave foránea de `rebajo_persona`. `proteger_concepto()` impide cambiar la clase |
| `rebajo_persona` | Estados `Propuesto`/`Aprobado`/`Rechazado`; vigencia coherente; respaldo, beneficiario y su identificación obligatorios; otra persona resuelve (nadie sobre lo propio); motivo si se rechaza; saldo inicial positivo; solo apunta a conceptos de naturaleza Rebajo de su institución. Triggers: `planilla.proteger_aprobado_rebajo` (lo aprobado solo cierra su vigencia), `proteger_parametro_rechazado` (lo rechazado no cambia) e `impedir_resolver_propio` |
| `lote_rebajos` y `lote_rebajos_error` | Estados `Cargado`/`Aprobado`/`Rechazado`; contadores coherentes; otra persona resuelve; huella SHA-256 (64 hex) con índice único `ux_lote_rebajos_huella` (institución + huella, mientras el lote no esté `Rechazado`); fila de error mayor que cero |
| `corrida` | Estados `Pendiente`, `EnProceso`, `Terminada`, `Sustituida`, `Anulada`, `Fallida`; avance coherente; `Fallida` exige `codigo_error`; `Anulada` exige quién y cuándo. Índices únicos parciales `ux_corrida_en_curso_periodo` (una sola corrida `Pendiente`/`EnProceso` por periodo) y `ux_corrida_terminada_periodo` (una sola `Terminada` por periodo) |
| `resultado_persona`, `resultado_linea`, `resultado_alerta` | `con_error` coincide con la presencia de `codigo_error`; la clase de línea es `Pago`, `CargaPersona`, `Renta`, `Rebajo` o `CargaPatronal`; llaves compuestas hacia el padre. Trigger `planilla.proteger_resultado_corrida` (`tr_resultado_*_inmutable`): un resultado solo se actualiza mientras su corrida está `EnProceso`; los de una corrida `Terminada`, `Sustituida`, `Anulada` o `Fallida` quedan inmutables (los cambios de estado son de la fila `corrida`, que no está protegida por este trigger) |

Son **7 tablas nuevas**: `rebajo_persona`, `lote_rebajos`, `lote_rebajos_error`, `corrida`, `resultado_persona`, `resultado_linea`,
`resultado_alerta`. Todas llevan `aislamiento_institucion` (RLS) y la aplicación solo tiene SELECT, INSERT y UPDATE: ninguna otorga
DELETE.

**Backfill de conceptos.** Todo concepto `Rebajo` que ya existiera queda con clase `Voluntario` (la menos privilegiada: se aplica al
final y sin prelación legal). El 30-dic-2026 QA y producción tenían 0 conceptos Rebajo, así que ahí es un no-op; si algún ambiente
tuviera alguno, revisar que `Voluntario` sea la clase correcta y, si no, corregirla antes de aprobar rebajos.

## 3. Comprobaciones posteriores

Ejecutar con `docker exec -i gente360-pg-{qa,prod} psql -U postgres -d gente360`:

```sql
-- 7 tablas con RLS activa y política: esperado 7 filas con rowsecurity = true y 1 política cada una
SELECT c.relname, c.relrowsecurity, count(p.polname) AS politicas
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
LEFT JOIN pg_policy p ON p.polrelid = c.oid AND p.polname = 'aislamiento_institucion'
WHERE n.nspname = 'planilla' AND c.relname IN ('rebajo_persona','lote_rebajos','lote_rebajos_error','corrida',
  'resultado_persona','resultado_linea','resultado_alerta')
GROUP BY c.relname, c.relrowsecurity ORDER BY 1;

-- GRANT: esperado SELECT, INSERT, UPDATE y ningún DELETE para gente360_app (0 filas en la segunda consulta)
SELECT table_name, string_agg(privilege_type, ', ' ORDER BY privilege_type)
FROM information_schema.role_table_grants
WHERE grantee = 'gente360_app' AND table_schema = 'planilla'
  AND table_name IN ('rebajo_persona','lote_rebajos','lote_rebajos_error','corrida','resultado_persona','resultado_linea','resultado_alerta')
GROUP BY table_name ORDER BY 1;
SELECT table_name FROM information_schema.role_table_grants
WHERE grantee = 'gente360_app' AND table_schema = 'planilla' AND privilege_type = 'DELETE'
  AND table_name IN ('rebajo_persona','lote_rebajos','lote_rebajos_error','corrida','resultado_persona','resultado_linea','resultado_alerta');

-- CHECK: esperado 1 (concepto) + 9 (rebajo_persona) + 7 (lote_rebajos y su tabla de errores) + 4 (corrida) + 1 + 1 = 23 filas
SELECT conrelid::regclass AS tabla, conname FROM pg_constraint
WHERE contype = 'c' AND connamespace = 'planilla'::regnamespace
  AND conname ~ '^ck_(concepto_clase_rebajo|rebajo_persona_|lote_rebajos_|corrida_|resultado_persona_error|resultado_linea_clase)'
ORDER BY 1, 2;

-- Triggers de rebajo_persona: esperado tr_rebajo_persona_aprobado, tr_rebajo_persona_rechazado, tr_rebajo_persona_propio
SELECT tgname FROM pg_trigger WHERE tgrelid = 'planilla.rebajo_persona'::regclass AND NOT tgisinternal ORDER BY 1;
SELECT proname FROM pg_proc WHERE pronamespace = 'planilla'::regnamespace AND proname = 'proteger_aprobado_rebajo';

-- Índices únicos parciales: esperado 3 filas
SELECT indexname FROM pg_indexes WHERE schemaname = 'planilla'
  AND indexname IN ('ux_lote_rebajos_huella','ux_corrida_en_curso_periodo','ux_corrida_terminada_periodo');

-- Concepto: columnas nuevas y backfill (esperado 0 filas con Rebajo sin clase)
SELECT column_name FROM information_schema.columns WHERE table_schema='planilla' AND table_name='concepto'
  AND column_name IN ('clase_rebajo','es_rebajo');
SELECT count(*) FROM planilla.concepto WHERE naturaleza = 'Rebajo' AND clase_rebajo IS NULL;
```

## 4. Parámetros nacionales

El Inc 35 agrega 4 parámetros: `PENSION_TOPE`, `EMBARGO_FRACCION_1`, `EMBARGO_FRACCION_2` y `EMBARGO_MULTIPLO`. Importarlos con
`POST /plataforma/planillas/parametros/importar`; quedan en estado **Propuesto**.

**No aprobarlos sin confirmación escrita de la asesoría legal.** Lo mismo aplica a `MINIMO_INEMBARGABLE`, que debe confirmar el MTSS.

Consecuencia mientras no estén aprobados: la corrida **no inventa valores**. Toda persona que tenga un rebajo de pensión alimentaria,
embargo o voluntario aprobado sale con el error `parametro_no_aprobado` y no se calcula. Las personas sin rebajos se calculan con
normalidad. Es el comportamiento esperado, no una falla.

## 5. Permisos

Sin permisos nuevos: se reutilizan los de `planilla`, asignados a los roles por el personal autorizado de cada institución.

| Función | Permiso |
| --- | --- |
| Ver corridas, resultados y rebajos | `planilla.ver` |
| Solicitar una corrida, proponer rebajos y cargar lotes, anular corridas | `planilla.calcular` (perfil financiero: `calcular` + `ver`) |
| Aprobar o rechazar rebajos y lotes | `planilla.revisar` (quien revisa) |

La revisión de un rebajo individual está en `/planillas/revision/rebajo/{id}` (singular). Un lote se resuelve completo en
`/planillas/revision/rebajos/lotes/{id}/aprobar` o `.../rechazar`; todavía no existe un endpoint para listar lotes.

## 6. Puesta en marcha por institución

En **producción no se siembra nada**: ni conceptos, ni roles, ni permisos, ni aprobaciones, ni parámetros aprobados. QA ya tiene
datos demo. Para cada institución:

1. Crear el concepto `SALARIO_BASE` (naturaleza `Pago`). El motor lo exige para el salario base.
2. Crear los conceptos de rebajo con su clase (`PensionAlimentaria`, `Embargo` o `Voluntario`); la clase no se puede cambiar después.
3. Asignar a los roles del perfil financiero `planilla.calcular` + `planilla.ver`, y a quien revisa `planilla.revisar`.
4. Aprobar los parámetros de la sección 4 solo con las confirmaciones indicadas.
5. Cargar rebajos por persona (con respaldo y beneficiario) o por lote, y aprobarlos con otra persona.
6. Solicitar la corrida del periodo y revisar sus resultados y alertas.

**Archivos de lote.** CSV (UTF-8, o Windows-1252 como lo guarda Excel) o XLSX. El mismo archivo no puede cargarse dos veces mientras
su lote esté vivo (`Cargado` o `Aprobado`); si se rechaza, puede volver a cargarse.

**`vigente_hasta` es EXCLUSIVA.** En la plantilla, como en la pantalla, `vigente_hasta` es el **primer día en que la rebaja ya no se
aplica**, no el último día con rebaja. Una orden judicial que rige «hasta el 15 de marzo inclusive» se carga como `2027-03-16`; si se
carga `2027-03-15`, se cobra un día menos. Vacía = sin fin. Avisar a quien prepara los archivos.

**Revisión de un lote.** Quien revisa ve, en la pantalla del lote (`GET /planillas/rebajos/lotes/{id}/rebajos`, con `planilla.ver`),
cada rebaja del lote completa: persona e identificación, concepto, forma, monto/tasa/saldo, beneficiario, referencia y vigencia. La
bandeja «Por revisar» sigue sin montos; la fila de una rebaja suelta enlaza a las rebajas de la persona.

**Cierre de una rebaja.** Lo hace quien tiene `planilla.calcular`, pero nunca sobre su propio salario (`403 datos_propios`), y una
pensión alimentaria o un embargo no se cierra con una fecha anterior a hoy (`400 cierre_retroactivo`). El cierre todavía no tiene doble
control (propuesta + aprobación de otra persona); ver la sección 7.

**Estados de la corrida.** `Pendiente` → `EnProceso` → `Terminada`. Una terminada puede quedar `Sustituida` (por una nueva) o
`Anulada`. Tras 3 intentos fallidos pasa a `Fallida` con `codigo_error`, y libera el periodo para solicitar otra.

**Anular la corrida terminada deja el periodo sin resultado vigente.** La corrida `Sustituida` anterior **no** vuelve a quedar
vigente: el periodo se queda sin corrida `Terminada` hasta que se solicite y termine una nueva. Mientras tanto, en planillas
quincenales, la segunda quincena del mes calcula la renta proyectada con la alerta `quincena_anterior_sin_calcular`. Después de anular,
volver a calcular el periodo antes de seguir.

## 7. Límites de esta entrega

- **Una sola instancia de la API procesa corridas.** El worker reclama con `FOR UPDATE SKIP LOCKED` pero no tiene arrendamiento
  (lease): con más de una instancia activa, una corrida detenida a medias no se recupera de forma segura. Operar con una instancia
  hasta que exista el lease.
- No hay endpoint para listar lotes de rebajos.
- **Cierre de pensiones y embargos sin doble control.** La spec asigna `cerrar` a `planilla.calcular`: un analista puede cerrar a
  futuro el embargo de un tercero sin una segunda persona (solo se impide el cierre sobre el propio salario y el retroactivo). El
  cierre como propuesta con aprobación de otra persona queda pendiente para un incremento posterior.
- **Nombramientos simultáneos.** El salario base y los componentes se pagan por nombramiento (se suman); la carrera profesional se paga
  una vez por persona con jornada = mín(1, suma de jornadas vigentes). Dos nombramientos distintos seguidos con igual base se
  redondean por separado: puede haber 0,01 de diferencia contra el monto mensual.
- Las alertas y los errores de lote nunca llevan montos. Alerta nueva `minimo_inembargable_al_recibir_ausente`: un embargo recibido antes
  de que existiera un `MINIMO_INEMBARGABLE` aprobado usa el mínimo vigente en el periodo.

## 8. Reversión

`Inc35Motor` tiene `Down`. Revertir con el `database update` de `docs/despliegue-inc28.md` apuntando a la migración previa de
`PlanillasDbContext`. `Down` elimina las 7 tablas con sus datos (y la función `proteger_resultado_corrida`), las columnas `clase_rebajo` y `es_rebajo`, y restaura
`proteger_concepto()`. Respaldar antes: se pierden las corridas, resultados y rebajos cargados.
