# Carrera profesional, Inc 27.1: Cierre del trámite — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Que una solicitud de carrera profesional pueda recorrerse completa desde las pantallas: registrar, respaldar, verificar, solicitar, estudiar, corregir, aprobar, recurrir y entregar a planilla.

**Problema de origen:** ninguna solicitud se puede aprobar. `EvaluadorRequisitos.Jornada` exige `Nombramiento.JornadaId` y nada en el sistema lo asigna. Las pruebas del Inc 27 no lo detectaron porque escribían ese dato directamente en la base.

**Architecture:** Se completa lo existente; no se crean motores nuevos. La primera tarea es una prueba de principio a fin que solo usa la API. Cada tarea posterior la acerca a verde.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL con RLS, Angular 22, xUnit + Testcontainers, Vitest.

**Base:** `origin/main@e792145` o posterior. Rama `feat/carrera-cierre-tramite`, worktree `.worktrees/carrera-cierre-tramite`. No tocar `feat/planillas-inc28`.

**Spec:** `docs/superpowers/specs/2026-12-25-carrera-profesional-design.md`

---

## Global Constraints

- Rigen todas las restricciones globales del plan del Inc 27: RLS y `GRANT` por tabla, filtro explícito por institución, migraciones EF, `\uXXXX` en literales C# y templates `.ts`, signals sin `[(ngModel)]`, `IReloj`, `decimal`.
- **Regla nueva de pruebas:** toda tarea con dato de negocio incluye al menos una prueba que lo crea **por la API**, no por `DbContext`. El sembrado directo solo se permite para instituciones, usuarios, roles y feriados.
- **Regla nueva de terminado:** una función no está terminada si no tiene pantalla, salvo que la tarea lo diga.
- **Falla segura:** un dato ausente deja el requisito «por revisar»; nunca se presume 100 %, «propio» o «cumple».
- La separación de funciones existente no se relaja: nadie resuelve lo propio, quien estudió no resuelve y quien denegó no resuelve el recurso.
- No se toca el cálculo de puntos, las reglas ni las fechas de rige y vencimiento.
- Si la planilla (Inc 28) se integra antes, regenerar las migraciones propias sobre el nuevo snapshot; no resolver el snapshot a mano.

## Review Focus

1. **Dinero por jornada:** `Jornada.Proporcion` nació con valor 1 para todas las filas y nunca tuvo pantalla. Ese 1 no es un dato confirmado.
2. **Documentos propios:** el funcionario solo adjunta a sus propios atestados y nunca a uno verificado.
3. **Privacidad:** los identificadores ajenos responden 404.
4. **Cadena de aprobación:** recalcular el estudio invalida los pasos ya aprobados.
5. **Regresión:** las 215 pruebas de Carrera siguen verdes. Si una falla por sembrar jornada con el valor implícito, se corrige el dato de la prueba, no la regla.

## Orden

Entrega A (indispensable): T1 a T7. Entrega B (operación): T8 a T13. **Detenerse al terminar la entrega A** para revisión.

---

# Entrega A — El trámite funciona de principio a fin

## Task 1: Prueba de principio a fin, en rojo

**Files:**
- Create: `backend/tests/Gente360.Pruebas/Carrera/TramiteCompletoTests.cs`

- [ ] **Step 1:** Escribir `Tramite_completo_solo_por_api`, con cuatro usuarios: funcionario, analista (`carrera.gestionar`, `atestados.verificar`, `personas.editar`), resolutor (`carrera.resolver`) y configuración. Pasos, todos por HTTP:
  1. Configura régimen Autoridad Presupuestaria, reglas y valor del punto.
  2. Crea la jornada, la plaza y el nombramiento con su jornada.
  3. Carga la evaluación anual y el salario de referencia por CSV; define el monto global de la categoría.
  4. El funcionario registra un curso de aprovechamiento de 130 horas, financiado por él.
  5. El funcionario adjunta certificado y comprobante de pago.
  6. El analista verifica el atestado.
  7. El funcionario presenta la solicitud; el analista la devuelve; el funcionario la corrige y reenvía.
  8. El analista indica el requisito del puesto a mano, valora la afinidad y calcula: 3 puntos y 10 horas de saldo.
  9. El resolutor aprueba con clave.
  10. `GET /me/carrera` muestra 3 puntos con el rige del semestre y vencimiento a 5 años.
  11. `GET /carrera/novedades/export` contiene el alta con 3 puntos y la proporción correcta.
- [ ] **Step 2:** Agregar `Tramite_de_medio_tiempo_entrega_proporcion_050`, igual pero con jornada de 0,50.
- [ ] **Step 3:** Ejecutar y **registrar en qué paso falla**. Se confirma con `[Fact(Skip = "Inc 27.1: se habilita en T7")]`. Commit `test(carrera): tramite de principio a fin, pendiente`.

## Task 2: Jornada con proporción confirmada

**Files:**
- Modify: `Dominio/Asistencia/Jornada.cs` (`decimal? Proporcion`, sin valor inicial), `Api/Endpoints/AsistenciaConfigEndpoints.cs` (`JornadaAlta`, `JornadaCambio`, `JornadaDto`)
- Modify: `Api/Endpoints/NombramientosEndpoints.cs`, `PlazasEndpoints.cs`, `Infraestructura/Plazas/PlazaRepositorio.cs`, `Infraestructura/Expediente/NombramientoRepositorio.cs`, `Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs:230`
- Create: `Infraestructura/Carrera/ProporcionJornada.cs`; migración `Inc271JornadaProporcion`
- Modify: `EstudioCarrera.cs`, `RevisionPorMovimiento.cs`, `ResolucionCarrera.cs`, `CarreraSimuladorEndpoints.cs`
- Test: `Carrera/JornadaProporcionTests.cs`

**Interfaces:**
- Produces: `IProporcionJornada.ResolverAsync(long inst, Nombramiento? n, CancellationToken ct) : decimal?`. **Única fuente** de la proporción; reemplaza las cuatro consultas repetidas. Precedencia: jornada del nombramiento, luego la de su plaza; si no hay, `null`.

- [ ] **Step 1: Pruebas que fallan:** `Migracion_deja_sin_confirmar_las_jornadas_existentes`, `Alta_de_jornada_exige_proporcion_entre_0_y_1`, `Nombramiento_guarda_jornada_del_catalogo`, `Nombramiento_hereda_la_jornada_de_la_plaza`, `Accion_de_personal_aplicada_conserva_la_jornada`, `Jornada_de_otra_institucion_se_rechaza`, `Sin_proporcion_el_estudio_queda_por_revisar`, `Medio_tiempo_cumple_y_menos_de_medio_no`, `Simulador_y_estudio_usan_la_misma_proporcion`, `Simulador_sin_proporcion_lo_advierte_y_no_presume_100`.
- [ ] **Step 2: Migración.** Columna nullable, quitar el valor por defecto, ajustar `ck_jornada_proporcion` a `proporcion IS NULL OR (proporcion > 0 AND proporcion <= 1)` y `UPDATE jornada SET proporcion = NULL`: ningún valor actual fue confirmado por una persona.
- [ ] **Step 3: Implementar.** `JornadaId` es opcional en las altas para no romper integraciones; el texto `Jornada` se conserva porque la plaza y el nombramiento se calzan por él. Al elegir una del catálogo, el texto toma su nombre.
- [ ] **Step 4:** Reemplazar las cuatro consultas por `IProporcionJornada`. Commit `feat(carrera): jornada con proporcion confirmada y fuente unica (Inc271JornadaProporcion)`.

## Task 3: Asignar la jornada a los nombramientos existentes

**Files:**
- Create: `Api/Endpoints/JornadasNombramientosEndpoints.cs`; pantalla `features/parametrizacion/jornadas/jornadas-nombramientos.*`
- Modify: `jornadas.ts/.html` (campo proporción), `nombramiento-form.ts/.html` (selector de jornada), `plaza-form.*`

**Interfaces:** `GET /nombramientos/sin-jornada` agrupa los vigentes por texto de jornada, con cantidad; `POST /nombramientos/asignar-jornada` con `{ texto, jornadaId }` aplica al grupo. Permiso `personas.editar`, con alcance.

- [ ] **Step 1: Pruebas que fallan:** `Agrupa_por_texto_y_cuenta`, `Asignar_solo_afecta_vigentes_sin_jornada`, `No_sobrescribe_una_jornada_ya_asignada`, `Exige_proporcion_confirmada`, `Respeta_alcance_e_institucion`, `Registra_en_bitacora_la_cantidad`.
- [ ] **Step 2: Implementar.** La pantalla **sugiere** por coincidencia de nombre, pero la persona confirma cada grupo. No hay asignación automática.
- [ ] **Step 3:** Commit `feat(jornadas): proporcion, seleccion en nombramientos y asignacion por grupo`.

## Task 4: El funcionario sube sus respaldos

**Files:**
- Modify: `Api/Endpoints/DocumentosEndpoints.cs` (extraer la carga a `CargaDocumento.ProcesarAsync`, compartida), `MisAtestadosEndpoints.cs`
- Create: `Api/Endpoints/CargaDocumento.cs`
- Modify: `features/mi-expediente/mi-expediente.html/.ts`, `expediente/documento-carga.ts`, `expediente/atestado-respaldos.ts`
- Test: `Integracion/MisRespaldosTests.cs`, `mi-expediente.spec.ts`

**Interfaces:** `GET|POST /me/atestados/{tipo}/{aid}/documentos`, `DELETE /me/atestados/{tipo}/{aid}/documentos/{docId}`.

**Reglas:** solo atestados propios; se adjunta en `Pendiente` o `RequiereSubsanacion`. En `EnRevision`, `Verificado` o `Rechazado` responde 409. Tipo documental y confidencialidad los fija el servidor: el funcionario elige entre «certificado o título» y «comprobante de pago», y la confidencialidad es normal. Solo elimina lo que él mismo subió y mientras se pueda adjuntar.

- [ ] **Step 1: Pruebas que fallan:** `Adjunta_a_su_atestado_pendiente`, `Atestado_ajeno_da_404`, `Atestado_verificado_da_409`, `Respeta_tamano_y_extension`, `No_puede_fijar_persona_ni_confidencialidad`, `No_elimina_documento_subido_por_RH`, `RH_ve_el_respaldo_en_el_expediente`, `Carga_de_RH_sigue_igual`.
- [ ] **Step 2: Implementar.** La refactorización no cambia el contrato de `/personas/{id}/documentos`.
- [ ] **Step 3: Pantalla.** Botón «Adjuntar respaldo» en cada atestado y, al registrar uno, invitación inmediata a subir los archivos. Un curso pagado por la persona muestra los dos documentos esperados y cuál falta.
- [ ] **Step 4:** Commit `feat(expediente): el funcionario adjunta los respaldos de sus atestados`.

## Task 5: Comprobante de pago como requisito

**Files:**
- Modify: `Dominio/Carrera/EvaluadorRequisitos.cs` (`AtestadoEstudio` + `bool TieneComprobantePago`), `Infraestructura/Carrera/EstudioCarrera.cs`, `CarreraSolicitudesEndpoints.cs`, `Expediente/TiposDocumentalesCarrera.cs`
- Test: `EvaluadorRequisitosTests.cs`, `EstudioCarreraTests.cs`, `SolicitudCarreraTests.cs`

- [ ] **Step 1: Pruebas que fallan:** `Curso_propio_sin_comprobante_no_cumple`, `Curso_propio_con_comprobante_cumple`, `Grado_no_exige_comprobante`, `Curso_financiado_por_institucion_sigue_sin_puntuar_por_su_propia_causa`, `Comprobante_de_otro_atestado_no_sirve`, `Solicitud_advierte_el_comprobante_faltante`.
- [ ] **Step 2: Implementar** el renglón `ComprobantePago`: no legal, igual que `Financiamiento`. El curso sin comprobante no puntúa, pero no bloquea los demás. `AsegurarComprobantePagoAsync` se invoca al activar el módulo y al adjuntar.
- [ ] **Step 3:** Al presentar la solicitud se **advierte** el faltante sin impedirla, porque puede corregirse mediante devolución. Commit `feat(carrera): comprobante de pago exigido en el estudio`.

## Task 6: Requisito del puesto y mis solicitudes

**Files:**
- Modify: `features/carrera/estudio-carrera.*`, `carrera.service.ts`, `CarreraSolicitudesEndpoints.cs`
- Create: `features/carrera/mis-solicitudes.component.*`; ruta `mi-expediente/carrera/solicitudes`; ítem «Mis solicitudes de carrera»
- Test: `MisSolicitudesCarreraTests.cs`, `carrera-entrega4.spec.ts`

**Interfaces:** `GET /me/carrera/solicitudes` y `GET /me/carrera/solicitudes/{id}`: número, tipo, estado, recibo, atestados, motivo y plazo de devolución, motivo de denegación, plazo de recurso, recurso y puntos otorgados. Sin nombres de quienes la estudian.

- [ ] **Step 1: Pruebas que fallan, estudio:** `Muestra_el_formulario_de_requisito_solo_sin_manual_vigente`, `Exige_grado_o_capacitaciones_y_la_fuente`, `Envia_requisito_a_mano_al_calcular_y_al_aprobar`, `Conserva_lo_digitado_si_el_servidor_rechaza`.
- [ ] **Step 2: Pruebas que fallan, mis solicitudes:** `Solo_lista_las_propias`, `Ajena_da_404`, `Devuelta_muestra_motivo_plazo_y_reenviar`, `Denegada_ofrece_recurso_con_plazo`, `Usuario_sin_persona_recibe_409`.
- [ ] **Step 3: Implementar.** Desde una devuelta se puede ir a corregir el atestado y luego **Reenviar**. Desde una denegada se abre «Recurso de carrera» con la solicitud y el plazo; el ítem suelto de ese menú se retira.
- [ ] **Step 4:** Un atestado verificado debe poder corregirse si la solicitud fue devuelta: el analista usa «Pedir subsanación» sobre el atestado. Probar `Devuelta_permite_subsanar_y_reenviar`. Commit `feat(carrera): requisito del puesto a mano y seguimiento de mis solicitudes`.

## Task 7: Resolver recursos y cierre de la entrega A

**Files:**
- Modify: `CarreraRecursosEndpoints.cs` (bandeja)
- Create: `features/carrera/recursos-bandeja.component.*`; ruta `carrera/recursos`, permiso `carrera.resolver`

**Interfaces:** `GET /carrera/recursos?estado=pendiente|resuelto`, con alcance de población.

- [ ] **Step 1: Pruebas que fallan:** `Bandeja_lista_pendientes_con_alcance`, `Quien_denego_ve_el_caso_pero_no_puede_resolver`, `Extemporaneo_solo_permite_rechazar`, `Acoger_exige_clave_y_fundamento`.
- [ ] **Step 2: Implementar.** La respuesta indica `puedeResolver` y el motivo, para no ofrecer botones que terminan en 403.
- [ ] **Step 3: Habilitar T1.** Quitar `Skip`; ambas pruebas deben pasar **sin modificarse**. Si fue necesario cambiarlas, explicar por qué en el commit.
- [ ] **Step 4: Recorrido en navegador** con datos ficticios y cuatro cuentas, siguiendo los pasos de T1. Guardar capturas en el reporte de la tarea.
- [ ] **Step 5:** Batería completa. Commit `feat(carrera): bandeja de recursos y tramite completo verificado`. **Detenerse para revisión.**

---

# Entrega B — Operación

## Task 8: Carrera en el expediente de la persona

**Files:** Modify `features/expediente/expediente.ts/.html`; Create `features/carrera/carrera-persona.component.*` (extraer de `mi-carrera` la tabla y los totales).

- [ ] Pestaña «Carrera profesional», visible con `carrera.ver` y módulo activo; usa `GET /personas/{id}/carrera`, que ya existe. Pruebas: `Oculta_sin_permiso`, `Oculta_con_modulo_inactivo`, `Muestra_vigentes_historicos_y_saldo_de_horas`.

## Task 9: Puntos sin vencimiento

- [ ] En esa pestaña, acción «Marcar sin vencimiento» con `carrera.gestionar`, solo para puntos con rige anterior al corte. Pide resolución y documento de continuidad, y usa el endpoint existente. Mostrar «En revisión» cuando corresponda. Prueba: `Posterior_al_corte_no_ofrece_la_accion`.

## Task 10: Novedades a planilla

**Files:** Create `features/carrera/novedades-carrera.component.*`; ruta `carrera/novedades`; Modify `CarreraNovedadesEndpoints.cs`.

- [ ] `GET /carrera/novedades?periodo=` para **ver antes de exportar**; exportar marca las filas como entregadas, por lo que exige confirmación. Incluye cargar el archivo de puntos pagados y ver diferencias. Pruebas: `Consultar_no_marca_entregadas`, `Exportar_dos_veces_no_repite`, `Conciliar_ignora_guiones_y_espacios_en_cedula`.
- [ ] El CSV se conserva para planillas externas. La planilla de Gente 360 leerá `NovedadCarrera` directamente en su Inc 29.

## Task 11: Cadena de aprobación

**Files:** Create `Dominio/Carrera/AprobacionCarrera.cs`, `Infraestructura/Carrera/CadenaCarrera.cs`, migración `Inc271CadenaCarrera`; Modify `CarreraSolicitudesEndpoints.cs`, `CarreraEstudioEndpoints.cs`, `CarreraResolucionEndpoints.cs`, `estudio-carrera.*`, `carrera-config.component.*` (lista de cadenas en lugar del id numérico).

**Reglas:**
- Al presentar la solicitud se copian los pasos de `PasoAprobacionTipo`, con el patrón de `AprobacionAccion`.
- Sin cadena configurada, todo funciona como hoy.
- Los pasos previos aprueban en orden con `POST /carrera/solicitudes/{id}/pasos/aprobar`. El último paso **es** la resolución y exige `carrera.resolver`.
- Recalcular o devolver reinicia los pasos. Rechazar un paso devuelve el caso a estudio con motivo.
- Ningún paso lo aprueba el solicitante ni quien estudió.

- [ ] Pruebas: `Sin_cadena_resuelve_como_antes`, `No_resuelve_con_pasos_pendientes`, `Aprueba_solo_quien_corresponde_y_en_orden`, `Recalcular_reinicia_los_pasos`, `Cambiar_la_configuracion_no_altera_tramites`, `Aprobador_que_estudio_no_puede_aprobar`.

## Task 12: Plazo de devolución por institución

- [ ] `ParametrosCarrera.PlazoDevolucionDias`: entero, valor inicial 10, `CHECK` de 1 a 90, migración `Inc271PlazoDevolucion`. Se agrega a `GET|PUT /carrera/parametros`; si no se envía, conserva el actual.
- [ ] Se usa cuando la persona analista no indica plazo; ella puede ajustarlo por caso.
- [ ] La pantalla de configuración muestra ese campo y «Conservar la fecha original de recibo si se corrige a tiempo». El estudio propone el plazo de la institución.
- [ ] La bitácora guarda valor anterior y nuevo. Pruebas: `Dos_instituciones_con_plazos_distintos`, `Rechaza_0_y_91`, `Ajuste_por_caso`, `Ya_devueltas_no_cambian`.

## Task 13: Aviso de resolución no aplicada y cierre

- [ ] Tipo `carrera_resolucion_pendiente_aplicar`, dirigido a `RolConPermiso("carrera", "resolver")`, a partir de la bitácora `carrera_resolucion_firmada_sin_aplicar`, igual que `accion_personal_pendiente_aplicar`. Actualizar `CatalogoTiposNotificacionTests`.
- [ ] Batería completa, recorrido en navegador de la entrega B y `docs/despliegue-inc27.1.md`: migraciones, permisos `carrera.*` y orden de puesta en marcha (jornadas, reglas, valor del punto, modo solo histórico, conciliación, modo completo).
- [ ] Abrir PR a `main`. **No integrarlo.**

---

## Fuera de este plan

| Tema | Motivo |
| --- | --- |
| Puntos que harían superar el salario global | Depende de los lineamientos de MIDEPLAN de 2026. Sigue «por revisar» y no se aprueba |
| Reglamento propio del IFAM | Decisión del responsable: no considerarlo por ahora |
| Datos reales de puntos, evaluaciones y salarios | Los entrega Recursos Humanos |

## Qué se comprobó al redactarlo

- Se leyó el código de `origin/main@e792145`: ninguna línea asigna `JornadaId` a nombramientos o plazas, y ningún DTO de jornada incluye la proporción.
- Se ejecutó el módulo con datos ficticios: carga de puntos, reportes, consulta propia y control de acceso responden. Un funcionario recibe 403 al subir un documento propio.
- Los nombres de archivos y endpoints nuevos son propuestas; el código no se compiló.
