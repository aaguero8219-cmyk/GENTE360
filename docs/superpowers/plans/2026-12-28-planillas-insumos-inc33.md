# Planillas, Inc 33: Personas e insumos — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Que cada persona tenga en planillas todo lo que el motor (Inc 35) necesitará: calendario de pagos, esquema salarial, pluses reconocidos, novedades, cuenta IBAN y créditos fiscales, más un reporte de datos faltantes. No calcula ni paga.

**Architecture:** Seis tablas nuevas en el esquema `planilla` (`PlanillasDbContext`), con RLS, llaves compuestas y sin DELETE. Lo que cambia un pago (perfil, componente, novedad manual, cuenta) lo propone una persona y lo aprueba otra. Los datos de Gente 360 (nombramientos, ceses, carrera) se leen sin modificarlos: un sincronizador los copia como novedades inmutables y un lector (`IFuenteInsumos`) alimenta el reporte. El autoservicio `/mi-planilla` exige reautenticación y un vínculo usuario-persona confirmado por una persona custodia.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL 17 con RLS nativa, ASP.NET Data Protection, Angular 22 (standalone + signals), xUnit + Testcontainers (`postgres:17-alpine`), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-25-planillas-entrega1-design.md` (allí «Inc 29. Personas e insumos», HU-PLA 05, 07, 08, 09, 10 y 11) y `docs/superpowers/specs/2026-12-28-unificacion-nomina-planillas-design.md`, **que prevalece** donde difieran. Historias completas: Doc «Sistema de planillas del sector público», épica B.

**Base:** `main@dabc3eb` (Inc 28, 29 y 31 integrados). Rama `feat/planillas-insumos-inc33`, worktree `.worktrees/planillas-insumos`.

---

## Decisiones del usuario (28 dic 2026) y cómo se aplican

| # | Decisión | Aplicación en este incremento |
| --- | --- | --- |
| D1 | Si la plaza y la escala difieren, **la escala manda**; solo se informa | Ver R1 y R2 |
| D2 | La persona sustituta **no hereda** los pluses del puesto | Ver R3 |
| D3 | Frecuencia **configurable (mensual y quincenal)**; la del IFAM sin definir | Ver R4 |

## Rulings (decisiones de este plan)

- **R1. Escala antes del Inc 32.** Se define la costura `IEscalaSalarial.MontoAprobadoAsync(inst, categoriaSalarialId, fecha, ct)` → `MontoEscala?`. Este incremento registra `EscalaSalarialSinAprobar`, que **siempre devuelve null**: hoy `CategoriaSalarial.SalarioBase` no tiene aprobación ni versión, y usarlo como «escala» contradiría D1. Con null, el reporte emite `escala_sin_monto` (Alerta) y **omite** la comparación. El Inc 32 solo reemplaza el registro en `Program.cs`; el reporte ya sabe emitir `diferencia_plaza_escala` (Alerta, nunca Bloquea), y se prueba con un doble.
- **R2. Monto de la plaza a una fecha.** Último `MovimientoPlaza.MontoBase` con `Fecha <= fecha`; si la plaza no tiene movimientos, `Plaza.MontoBase` y Alerta `plaza_sin_historial`. Nunca se edita nada de Gente 360.
- **R3. Sustitución sin depender del Inc 30.** `main` no tiene `nombramiento.es_sustitucion`, `ausencia_titular_plaza` ni `planilla.plus_puesto` (viven en `feat/manual-puestos-etapa2`, sin integrar). D2 se cumple **por estructura**: `componente_persona` cuelga de la persona, no de la plaza, y ningún código de este incremento lee `plus_puesto` ni copia pluses de una plaza a una persona. El reporte trabaja por nombramiento, así que un titular ausente y su sustituto aparecen como dos filas independientes. Ninguna tarea toca tablas del Inc 30.
- **R4. Frecuencia.** El enum `FrecuenciaPago` (Inc 28) conserva sus cuatro valores para no invalidar datos guardados, pero **el calendario solo genera `Mensual` y `Quincenal`**. Sin frecuencia → 409 `frecuencia_no_definida`; `Semanal`/`Bisemanal` → 409 `frecuencia_no_soportada`. La lista de pendientes de configuración ya avisa `frecuencia_pago`.
- **R5. Fechas del calendario.** Mensual: 12 periodos (día 1 al último). Quincenal: 24 (1–15 y 16–fin de mes). Pago = último día del periodo, movido al día hábil anterior (lunes a viernes que no sea `Feriado` activo de la institución). Corte de novedades = pago menos `diasHabilesCorte` días hábiles (1 a 10, lo indica quien genera). Cada periodo admite editar pago y corte; un pago en día no hábil se mueve y la respuesta lo indica.
- **R6. Doble persona donde cambia un pago.** Perfil de pago, componente, novedad manual y cuenta IBAN usan `EstadoPropuesta` (Propuesto → Aprobado/Rechazado), `CHECK (resuelto_por <> propuesto_por)` y el trigger `planilla.proteger_aprobado()` de Inc 28. Proponer exige `planilla.calcular`; aprobar, `planilla.revisar`. Las novedades sincronizadas de Gente 360 ya fueron aprobadas en su origen y entran como `Recibida`.
- **R7. Carrera solo desde `NovedadCarrera`.** El sincronizador lee `novedad_carrera` directamente (sin CSV) y **no cambia** su `EstadoEntrega`: la exportación CSV sigue siendo de instituciones con planilla externa. `componente_persona` rechaza pluses de tipo `Puntos` (400 `plus_puntos_desde_carrera`) y una novedad manual solo admite conceptos con `admite_plus` (Pago y origen General), así que el concepto de carrera nunca se paga por otra vía.
- **R8. Un plus paga solo si está reconocido y tiene concepto.** Proponer un componente exige plus activo con `concepto_id`; si no, 409 `plus_sin_concepto`. Con perfil `Global` vigente, un plus cuyo concepto vigente tiene `PermiteSalarioGlobal = false` → 409 `componente_excluido_global`, y aprobar un perfil `Global` con componentes así vigentes → 409 `componentes_excluidos`.
- **R9. Cuenta IBAN.** Toda cuenta, la primera y los cambios, la revisa otra persona con `planilla.revisar` y reautenticación. Quien revisa no puede estar ligada a la persona titular. La cuenta que paga un periodo es la aprobada vigente en su `fecha_corte_novedades` (contrato para el Inc 35); por eso una cuenta aprobada después del corte se usa desde el periodo siguiente, y la respuesta dice desde qué pago. Dos aprobaciones de la misma persona el mismo día → 409 `cuenta_aprobada_hoy`. Ninguna respuesta del Inc 33 devuelve el IBAN completo; la bitácora no lleva ni los últimos cuatro.
- **R10. Aviso del cambio de cuenta.** Se crea en el mismo request (no por `GeneradorEventos`, que nunca avisa al actor) una notificación `planilla_cuenta_solicitada` con correo a **todo usuario activo ligado a la persona, incluido quien la pidió**, y a `RolConPermiso("planilla","revisar")`. Así una cuenta suplantada avisa al buzón real.
- **R11. Vínculo usuario-persona (riesgo heredado del Inc 28).** Columna nueva `usuario.persona_confirmada_id`. `/mi-planilla` exige `persona_id IS NOT NULL AND persona_confirmada_id = persona_id`. La migración copia `persona_id` para los vínculos existentes. `PUT /usuarios/{id}/persona` deja el vínculo sin confirmar y suspende los accesos `planilla` del usuario; lo confirma una persona custodia con reautenticación. Cualquier vía futura que cambie `persona_id` queda sin confirmar (falla cerrada).
- **R12. Créditos fiscales.** Los declara la persona titular sobre sus `dependiente_familiar` (con reautenticación); no requieren aprobación. Hijo: menor de 18, con discapacidad (sin fin) o estudiante hasta los 25 con documento. Cónyuge: uno vigente por persona. Al cumplirse `vigente_hasta` o desactivarse el dependiente, el pase diario lo suspende y avisa. Un mismo hijo (misma identificación) declarado por dos personas de la institución aparece como Alerta `credito_duplicado`. Los montos del crédito son parámetros nacionales (Inc 28) y no se tocan aquí.
- **R13. Sincronización de Gente 360 (HU-PLA-07).** Fuentes: `nombramiento` (tipo `Ingreso` si es el primero de la persona; si no, `Movimiento`), `cese` (`Cese`) y `novedad_carrera` (`CarreraAlta|Baja|Cambio`). Llave `(institucion_id, origen, origen_id, version)`; `huella` = SHA-256 de los campos que importan. Misma huella → no se inserta (idempotente). Huella distinta → `version + 1` y la anterior pasa a `Sustituida`. Una fila que falla al armarse queda `Error` con su mensaje y se reintenta en la siguiente corrida. Corre a pedido (`POST /planillas/novedades/sincronizar`) y en el pase diario.
- **R14. Severidad del reporte.** `Bloquea` = el Inc 35 no podrá calcular esa persona; `Alerta` = se calcula y se informa. En este incremento el reporte solo informa; ninguna pantalla habla de pagar.
- **R15. Consulta salarial.** `GET /planillas/personas/{id}` muestra montos (permiso `planilla.ver`) y registra `planilla_persona_consultada` en bitácora con el id de la persona, sin montos (HU-PLA-53).

## Global Constraints

- **RLS por institución:** toda tabla nueva lleva `institucion_id`, `ENABLE ROW LEVEL SECURITY`, política `aislamiento_institucion` (`institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint`), FK a `public.institucion`, y toda consulta filtra además por `ctx.InstitucionId!.Value`.
- **Sin DELETE:** `GRANT SELECT, INSERT, UPDATE` a `gente360_app`, nunca DELETE ni TRUNCATE. Lo reemplazado se retira con fecha (`retirado_en`, `vigente_hasta`, `anulada_en`). Toda tabla nueva se siembra en `NoFugaTests` con filas de ambas instituciones; no se agrega a `TablasSinSembrar`.
- **Convención de tablas** (Inc 28/29): `HasAlternateKey(Id, InstitucionId)`, `UseIdentityAlwaysColumn()`, snake_case, enums `HasConversion<string>().HasMaxLength(n)` con su `CHECK ... IN (...)`, hijos por FK compuesta `(x_id, institucion_id)`. FK a `public.persona(id, institucion_id)` y `public.dependiente_familiar(id, institucion_id)` por SQL. Montos `numeric(18,2)`, cantidades `numeric(9,2)`.
- **Migraciones:** `dotnet ef migrations add <Nombre> --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura --output-dir Migraciones/Planillas` desde `backend`, **compilando antes**. RLS, CHECK, EXCLUDE, triggers y GRANT van en `migrationBuilder.Sql(...)`; `Down` los revierte. La única migración de `public` es `Inc33VinculoPersona` (`--context Gente360DbContext`, `--output-dir Migraciones`).
- **Choque con el Inc 30:** `feat/manual-puestos-etapa2` trae `Inc30PlusPuesto` (planilla) e `Inc30ManualEtapa2`/`Inc271CadenaPlazo` (public). La rama que se integre segunda **regenera sus migraciones** sobre el snapshot nuevo (borrar y volver a `migrations add`), nunca edita el snapshot a mano.
- **Una conexión a la vez:** nunca consultar un contexto con una transacción abierta en el otro (pruebas con `MaxPoolSize=1`). Leer Gente 360 primero y escribir planilla después.
- **Compuerta:** endpoints dentro de `app.MapGroup("/planillas").RequiereModulo(Planillas).RequierePermiso(Planilla, "ver")`; subgrupos `RequierePermiso(RecursosReservados.Planilla, "calcular"|"configurar"|"revisar")`. Nunca `RequiereAdminInstitucion` ni `EsAdminInstitucion`. `/mi-planilla`: `RequireAuthorization().RequiereModulo(Planillas).RequiereVinculoPersonaConfirmado()`, sin permiso `planilla.*`.
- **Bitácora** `IBitacoraServicio.Registrar(accion, entidad, id, detalleJson, ct)` **después** del commit, con ids y códigos; **nunca** montos, cantidades salariales, IBAN ni sus últimos cuatro.
- **Fechas y dinero:** `DateOnly`, `decimal`, `IReloj.HoyCR()`; montos en JSON como texto con punto decimal (patrón Inc 28).
- **Encoding:** en `.cs` y templates backtick `.ts`, `\uXXXX`; en `.html` externos, entidades; en `.md`, tildes. Commits sin tildes.
- **Angular 22:** standalone, OnPush, signals, `@if`/`@for`, nunca `[(ngModel)]`; patrón de `features/planillas/conceptos.ts` y `planillas.testing.ts`.
- **Sin pagar:** ningún texto ni botón ofrece «pagar» o «autorizar pago».
- **Pruebas:** una prueba: `dotnet test tests/Gente360.Pruebas --filter "FullyQualifiedName~X" -- xUnit.MaxParallelThreads=2` (desde `backend`). Front: `npx ng test --watch=false --include <archivo>` (desde `frontend`). La batería completa solo en la Task 11.
- **Sin permisos nuevos:** se reutilizan `planilla.ver|calcular|configurar|revisar`; no hay grants nuevos en producción.
- **Claude nunca mergea** el PR.

## Review Focus

1. **IBAN que se filtra.** Cualquier respuesta, bitácora, log, excepción o notificación con el IBAN o sus últimos cuatro donde no corresponde. → Task 6, `Bitacora_y_notificaciones_de_cuenta_no_llevan_iban` (busca el IBAN completo y los cuatro dígitos en `bitacora.detalle` y `notificacion.cuerpo`).
2. **Cuenta suplantada.** Un administrador que religa su usuario a otra persona, o que restablece la clave de la titular, y registra un IBAN. → Task 5, `Religar_usuario_bloquea_mi_planilla_hasta_que_custodia_confirme`; Task 6, `Cuenta_solicitada_avisa_a_todos_los_usuarios_ligados_incluido_el_actor` y `Quien_esta_ligado_a_la_persona_no_revisa_su_cuenta`.
3. **Fechas límite del calendario.** Fin de mes en domingo, febrero, feriado el día de pago, corte que cae en fin de semana. → Task 1, pruebas unitarias con fechas de 2027.
4. **Novedad repetida o corregida.** Sincronizar dos veces no duplica; un nombramiento corregido crea versión 2 y sustituye la 1; una fila con error se reintenta. → Task 4, `Sincronizar_dos_veces_no_duplica`, `Nombramiento_corregido_crea_version_2`, `Fila_con_error_se_reintenta`.
5. **Doble pago por carrera o por el puesto.** Plus de tipo Puntos reconocido a la persona, novedad manual con el concepto de carrera, plus del puesto que llega solo. → Task 3, `Plus_de_tipo_puntos_no_se_reconoce_a_la_persona`; Task 4, `Novedad_manual_con_concepto_de_carrera_la_rechaza_la_bd`; Task 8, `Plus_sin_reconocimiento_no_aparece_en_insumos`.

## Orden y dependencias

`T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → T9 → T10 → T11`. T6 usa el calendario (T1) y el vínculo (T5). T8 lee lo de T1–T7. T9 y T10 son el frontend.

---

## Task 1: Calendario de pagos (HU-PLA-05)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Calendario/PeriodoPago.cs`, `EstadoPeriodo.cs`, `GeneradorCalendario.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs` (`DbSet<PeriodoPago> Periodos`)
- Create: migración `Inc33PeriodoPago`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasPeriodosEndpoints.cs`; Modify: `PlanillasEndpoints.cs` (`g.MapPlanillasPeriodos();`)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs` (sembrar `planilla.periodo_pago`)
- Test: `backend/tests/Gente360.Pruebas/Unidad/GeneradorCalendarioTests.cs`, `backend/tests/Gente360.Pruebas/Planillas/PeriodosTests.cs`

**Interfaces:**
- Produces:
  - `enum EstadoPeriodo { Programado }` (Inc 35/37 agregan los suyos).
  - `class PeriodoPago { long Id; long InstitucionId; int Anio; int Numero; FrecuenciaPago Frecuencia; DateOnly FechaInicio; DateOnly FechaFin; DateOnly FechaCorteNovedades; DateOnly FechaPago; EstadoPeriodo Estado; long CreadoPor; DateTimeOffset CreadoEn; DateTimeOffset? RetiradoEn; long? RetiradoPor; }`
  - `sealed record PeriodoPropuesto(int Numero, DateOnly Inicio, DateOnly Fin, DateOnly Corte, DateOnly Pago);`
  - `static class GeneradorCalendario { static IReadOnlyList<PeriodoPropuesto> Generar(int anio, FrecuenciaPago frecuencia, int diasHabilesCorte, IReadOnlySet<DateOnly> feriados); static DateOnly DiaHabilAnterior(DateOnly fecha, IReadOnlySet<DateOnly> feriados); static DateOnly RestarDiasHabiles(DateOnly fecha, int dias, IReadOnlySet<DateOnly> feriados); static bool EsHabil(DateOnly fecha, IReadOnlySet<DateOnly> feriados); }` — `Generar` lanza `ArgumentException` para `Semanal`/`Bisemanal`.
  - `record PeriodoDto(long Id, int Anio, int Numero, string Frecuencia, DateOnly FechaInicio, DateOnly FechaFin, DateOnly FechaCorteNovedades, DateOnly FechaPago, string Estado, bool PagoMovido)`
  - `GET /planillas/periodos?anio=2027` (ver); `POST /planillas/periodos/generar` `{ anio, diasHabilesCorte, reemplazar? }` (configurar); `PUT /planillas/periodos/{id:long}` `{ fechaCorteNovedades?, fechaPago? }` (configurar).
- Consumes: `ConfiguracionPlanilla.FrecuenciaPago`; `IFeriadoRepositorio.FechasActivasAsync(inst, anio, anio, ct)`.

**SQL de la migración:** FK `fk_periodo_pago_institucion`; `CHECK (fecha_fin >= fecha_inicio)`, `CHECK (fecha_corte_novedades <= fecha_pago)`, `CHECK (frecuencia IN ('Mensual','Quincenal'))`, `CHECK (estado IN ('Programado'))`; `EXCLUDE USING gist (institucion_id WITH =, daterange(fecha_inicio, fecha_fin, '[]') WITH &&) WHERE (retirado_en IS NULL)`; índice único parcial `(institucion_id, anio, numero) WHERE retirado_en IS NULL`; RLS + GRANT sin DELETE.

- [ ] **Step 1: Pruebas unitarias que fallan** (`GeneradorCalendarioTests`, sin feriados salvo que se indique):

```csharp
[Fact] void Mensual_2027_genera_12_y_enero_paga_el_viernes_29()   // 31-ene-2027 es domingo -> Pago 2027-01-29; con 3 dias habiles Corte 2027-01-26
[Fact] void Quincenal_2027_genera_24_y_la_primera_paga_el_15()    // P1: 01-01..15-01, Pago 2027-01-15 (viernes), Corte 2027-01-12
[Fact] void Quincenal_febrero_2027_cierra_el_28_y_paga_el_26()     // P4: 16-02..28-02 (domingo) -> Pago 2027-02-26
[Fact] void Feriado_el_dia_de_pago_lo_mueve_al_habil_anterior()   // feriados {2027-04-30}: abril mensual paga 2027-04-29; sin feriado, 2027-04-30
[Fact] void Corte_salta_fines_de_semana_y_feriados()               // RestarDiasHabiles(2027-01-18 lunes, 1, {}) == 2027-01-15
[Fact] void Semanal_y_bisemanal_no_se_generan()                    // Assert.Throws<ArgumentException>
```

- [ ] **Step 2: Ejecutar; fallan.** `dotnet test tests/Gente360.Pruebas --filter "FullyQualifiedName~GeneradorCalendarioTests" -- xUnit.MaxParallelThreads=2` → no compila.
- [ ] **Step 3: Implementar `GeneradorCalendario`** (R5). Pasan.
- [ ] **Step 4: Pruebas de integración que fallan** (`PeriodosTests`, helper `Escenario` como en `PlusConceptoTests`):
  - `Sin_frecuencia_responde_409_frecuencia_no_definida`
  - `Frecuencia_semanal_responde_409_frecuencia_no_soportada`
  - `Generar_mensual_crea_12_periodos_con_fechas_movidas` (año 2027 y un `Feriado` activo sembrado el 2027-04-30: abril queda con pago 2027-04-29 y `PagoMovido = true`)
  - `Generar_de_nuevo_sin_reemplazar_da_409_y_con_reemplazar_retira_los_anteriores` (los retirados conservan `retirado_en`; `GET` solo devuelve vivos)
  - `Dias_habiles_de_corte_fuera_de_1_a_10_da_400`
  - `Editar_pago_en_sabado_lo_mueve_al_viernes_y_corte_posterior_al_pago_da_400`
  - `Generar_y_editar_exigen_configurar_y_consultar_solo_ver`
  - `Otra_institucion_no_ve_ni_edita_periodos` (404 por id ajeno)
  - `Admin_sin_permiso_reservado_recibe_403`
- [ ] **Step 5: Entidad, mapeo, migración y endpoints.** Bitácora `periodos_generados` (entidad `periodo_pago`, id = año, detalle `{frecuencia, cantidad}`) y `periodo_pago_editado`. Sembrar una fila por institución en `NoFugaTests` (año 2040).
- [ ] **Step 6: Ejecutar `PeriodosTests` y `NoFugaTests`; pasan.**
- [ ] **Step 7: Commit** `feat(planillas): calendario de pagos mensual o quincenal con dias habiles (Inc33PeriodoPago)`

---

## Task 2: Perfil de pago — esquema salarial y régimen (HU-PLA-08)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Personas/PerfilPago.cs`, `EsquemaSalarial.cs`, `RegimenPension.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<PerfilPago> Perfiles`); migración `Inc33PerfilPago`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasPersonasEndpoints.cs` (este task: perfiles); Modify: `PlanillasEndpoints.cs`
- Modify: `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/PerfilPagoTests.cs`

**Interfaces:**
- Produces:
  - `enum EsquemaSalarial { Compuesto, Global }`; `enum RegimenPension { IvmCcss, MagisterioNacional, PoderJudicial, Otro }`
  - `class PerfilPago { long Id; long InstitucionId; long PersonaId; EsquemaSalarial Esquema; RegimenPension Regimen; string Respaldo; DateOnly VigenteDesde; DateOnly? VigenteHasta; EstadoPropuesta Estado; long PropuestoPor; DateTimeOffset PropuestoEn; long? ResueltoPor; DateTimeOffset? ResueltoEn; }`
  - `record PerfilDto(long Id, long PersonaId, string Esquema, string Regimen, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, long? ResueltoPor)`
  - `GET /planillas/personas/{personaId:long}/perfiles` (ver); `POST /planillas/personas/{personaId:long}/perfiles` `{ esquema, regimen, respaldo, vigenteDesde }` (calcular); `POST /planillas/perfiles/{id:long}/aprobar|rechazar` (revisar).
  - `static class PlanillasPersonasEndpoints { static void MapPlanillasPersonas(this RouteGroupBuilder planillas); }` (Tasks 3 y 8 agregan rutas aquí).

**SQL:** FK `(persona_id, institucion_id) → public.persona(id, institucion_id)`; `CHECK` de enums, `CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde)`, `CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por)`, `CHECK (btrim(respaldo) <> '')`; `EXCLUDE USING gist (institucion_id WITH =, persona_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado')`; índice único parcial `(institucion_id, persona_id) WHERE estado = 'Propuesto'`; trigger `BEFORE UPDATE ... EXECUTE FUNCTION planilla.proteger_aprobado()`; RLS + GRANT sin DELETE.

- [ ] **Step 1: Pruebas que fallan** (`PerfilPagoTests`; persona creada con `d.Admin()` como en `CeseTests`):
  - `Proponer_exige_esquema_regimen_respaldo_y_vigencia` (cada uno ausente → 400 con su clave)
  - `Quien_propone_no_aprueba` (409; y por SQL directo `23514`)
  - `Aprobar_cierra_el_perfil_anterior_en_la_misma_transaccion` (anterior desde 2027-01-01, nuevo desde 2027-07-01 → anterior `VigenteHasta = 2027-07-01`)
  - `Nuevo_perfil_que_empieza_antes_o_igual_al_vigente_da_409`
  - `Solo_una_propuesta_a_la_vez_por_persona`
  - `Perfil_aprobado_no_se_edita_por_sql_directo`
  - `Persona_de_otra_institucion_da_404`
  - `Proponer_exige_calcular_y_aprobar_revisar` (cliente con solo `ver` → 403)
- [ ] **Step 2: Ejecutar; fallan.**
- [ ] **Step 3: Implementar** entidad, mapeo, migración y endpoints. Aprobar sigue el orden de Inc 28 (cerrar la vigencia anterior, guardar, y después aprobar); `23P01` y `23514` → 409. Bitácora `perfil_pago_propuesto|aprobado|rechazado` (entidad `perfil_pago`, id, `personaId`).
- [ ] **Step 4: Ejecutar `PerfilPagoTests` y `NoFugaTests`; pasan.**
- [ ] **Step 5: Commit** `feat(planillas): perfil de pago con esquema global o compuesto y doble aprobacion (Inc33PerfilPago)`

---

## Task 3: Pluses reconocidos a la persona (`componente_persona`)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Personas/ComponentePersona.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<ComponentePersona> Componentes`); migración `Inc33ComponentePersona`
- Modify: `PlanillasPersonasEndpoints.cs`
- Modify: `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/ComponentePersonaTests.cs`

**Interfaces:**
- Produces:
  - `class ComponentePersona { long Id; long InstitucionId; long PersonaId; long PlusId; decimal Cantidad; decimal? Monto; string Respaldo; long? DocumentoId; DateOnly VigenteDesde; DateOnly? VigenteHasta; EstadoPropuesta Estado; long PropuestoPor; DateTimeOffset PropuestoEn; long? ResueltoPor; DateTimeOffset? ResueltoEn; }` — `Cantidad` = años, cantidad o unidades según `TipoPlus`; `Monto` null = lo calcula la estructura salarial (Inc 34).
  - `record ComponenteDto(long Id, long PersonaId, long PlusId, string CodigoPlus, string TipoPlus, string Cantidad, string? Monto, string Respaldo, long? DocumentoId, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, long? ResueltoPor)`
  - `GET /planillas/personas/{personaId:long}/componentes` (ver); `POST /planillas/personas/{personaId:long}/componentes` `{ plusId, cantidad, monto?, respaldo, documentoId?, vigenteDesde }` (calcular); `POST /planillas/componentes/{id:long}/aprobar|rechazar` (revisar); `POST /planillas/componentes/{id:long}/cerrar` `{ vigenteHasta }` (calcular).
- Consumes: `PlusSalarial` (`Activo`, `Tipo`, `ConceptoId`), `ConceptoVersion.PermiteSalarioGlobal`, `PerfilPago` de la Task 2.

**SQL:** FK compuesta `(plus_id, institucion_id) → planilla.plus_salarial(id, institucion_id)`; FK a `public.persona`; `CHECK (cantidad > 0)`, `CHECK (monto IS NULL OR monto >= 0)`, vigencia y dos personas como en Task 2; `EXCLUDE ... (institucion_id WITH =, persona_id WITH =, plus_id WITH =, daterange(...) WITH &&) WHERE (estado = 'Aprobado')`; trigger `proteger_aprobado`; RLS + GRANT sin DELETE. `DocumentoId` se valida en la API: documento activo de la misma persona (`Documentos` con `EntidadTipo`/persona).

- [ ] **Step 1: Pruebas que fallan:**
  - `Reconocer_plus_crea_propuesta_y_otra_persona_la_aprueba`
  - `Plus_inactivo_o_sin_concepto_da_409_plus_sin_concepto`
  - `Plus_de_tipo_puntos_no_se_reconoce_a_la_persona` (400 `plus_puntos_desde_carrera`)
  - `Con_perfil_global_un_plus_excluido_da_409` (concepto con `permiteSalarioGlobal=false`)
  - `Aprobar_perfil_global_con_componentes_excluidos_vigentes_da_409` (vuelve a la Task 2: agregar la validación al aprobar perfil)
  - `Dos_componentes_aprobados_del_mismo_plus_no_se_traslapan` (409 por `23P01`)
  - `Cerrar_fija_vigente_hasta_y_no_borra` (la fila sigue, `GRANT` sin DELETE)
  - `Documento_de_otra_persona_da_400`
  - `Componente_de_otra_institucion_da_404` y `Admin_sin_permiso_reservado_recibe_403`
- [ ] **Step 2: Ejecutar; fallan.**
- [ ] **Step 3: Implementar** (R7, R8). Cantidades y montos llegan como texto con punto decimal (patrón de tasas de Inc 28). Bitácora `componente_persona_propuesto|aprobado|rechazado|cerrado` con id, `personaId`, código del plus; nunca cantidad ni monto.
- [ ] **Step 4: Ejecutar `ComponentePersonaTests`, `PerfilPagoTests` y `NoFugaTests`; pasan.**
- [ ] **Step 5: Commit** `feat(planillas): pluses reconocidos a la persona, unica via para pagar un plus (Inc33ComponentePersona)`

---

## Task 4: Novedades — sincronización de Gente 360 y registro manual (HU-PLA-07, 09)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Novedades/NovedadPlanilla.cs`, `OrigenNovedad.cs`, `TipoNovedadPlanilla.cs`, `EstadoNovedad.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/SincronizadorNovedadesPlanilla.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<NovedadPlanilla> Novedades`); migración `Inc33Novedad`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasNovedadesEndpoints.cs`; Modify: `PlanillasEndpoints.cs`, `Program.cs` (registro scoped), `Api/Notificaciones/NotificacionesWorker.cs` (paso diario en su propio try/catch, como `GenerarNormativaPlanillasAsync`)
- Modify: `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/NovedadesTests.cs`, `SincronizadorNovedadesTests.cs`

**Interfaces:**
- Produces:
  - `enum OrigenNovedad { Nombramiento, Cese, Carrera, Manual }`; `enum TipoNovedadPlanilla { Ingreso, Movimiento, Cese, CarreraAlta, CarreraBaja, CarreraCambio, PagoManual }`; `enum EstadoNovedad { Recibida, Sustituida, Error, Propuesta, Aprobada, Rechazada, Anulada }`
  - `class NovedadPlanilla { long Id; long InstitucionId; long PersonaId; OrigenNovedad Origen; string OrigenId; int Version; string Huella; TipoNovedadPlanilla Tipo; DateOnly FechaRige; string DetalleJson; long? ConceptoId; decimal? Monto; decimal? Cantidad; EstadoNovedad Estado; string? Mensaje; long? RegistradoPor; DateTimeOffset RegistradoEn; long? ResueltoPor; DateTimeOffset? ResueltoEn; DateTimeOffset? AnuladaEn; }`
  - `class SincronizadorNovedadesPlanilla(Gente360DbContext general, PlanillasDbContext planillas, TimeProvider reloj) { Task<ResultadoSincronizacion> SincronizarAsync(long inst, CancellationToken ct); protected virtual void Validar(FilaOrigen fila); }`; `record ResultadoSincronizacion(int Nuevas, int Versionadas, int SinCambio, int ConError)`; `sealed record FilaOrigen(OrigenNovedad Origen, string OrigenId, long PersonaId, TipoNovedadPlanilla Tipo, DateOnly FechaRige, string DetalleJson, string Huella)`. `Validar` rechaza `FechaRige` por defecto; una excepción en `Validar` o al armar la fila deja esa fila en `Error` y la corrida sigue.
  - `record NovedadDto(long Id, long PersonaId, string Persona, string Origen, string OrigenId, int Version, string Tipo, DateOnly FechaRige, JsonElement Detalle, long? ConceptoId, string? Monto, string? Cantidad, string Estado, string? Mensaje, long? RegistradoPor)`
  - `GET /planillas/novedades?desde&hasta&personaId&estado` (ver); `POST /planillas/novedades` `{ personaId, conceptoId, fechaRige, monto?, cantidad?, motivo }` (calcular); `POST /planillas/novedades/sincronizar` (calcular); `POST /planillas/novedades/{id:long}/aprobar|rechazar` (revisar); `POST /planillas/novedades/{id:long}/anular` (calcular).

**SQL:** FK a `public.persona`; índice único `(institucion_id, origen, origen_id, version)`; `CHECK` de enums; `CHECK ((origen = 'Manual') = (concepto_id IS NOT NULL))`; `CHECK (origen <> 'Manual' OR ((monto IS NULL) <> (cantidad IS NULL)))`; `CHECK (monto IS NULL OR monto > 0)`, `CHECK (cantidad IS NULL OR cantidad > 0)`; `CHECK (resuelto_por IS NULL OR resuelto_por <> registrado_por)`. Columna `concepto_admite_plus boolean GENERATED ALWAYS AS (true) STORED` y FK `(concepto_id, institucion_id, concepto_admite_plus) → planilla.concepto(id, institucion_id, admite_plus)` (reusa `uq_concepto_admite_plus` del Inc 31: solo Pago y General). Trigger `planilla.proteger_novedad()` que solo admite: `Error → Recibida|Error` (puede cambiar `detalle`, `huella`, `mensaje`), `Recibida → Sustituida`, `Propuesta → Aprobada|Rechazada` (con `resuelto_*`), `Aprobada|Propuesta → Anulada` (con `anulada_en`); cualquier otro cambio → `check_violation`. RLS + GRANT sin DELETE.

**Sincronización (R13):** lee primero de `Gente360DbContext` (`Nombramientos`, `Ceses`, `NovedadesCarrera` de la institución) y después escribe en `PlanillasDbContext`. `OrigenId` = id de la fila origen en texto. Huella SHA-256 hex de: nombramiento `(puesto, clase, especialidad, unidad_id, jornada, jornada_id, condicion, plaza_id, vigencia_desde, vigencia_hasta)`; cese `(motivo, fecha, nombramiento_id)`; carrera `(tipo, puntos, proporcion, fecha_efectiva, reconocimiento_id)`. `FechaRige`: `vigencia_desde`, `fecha`, `fecha_efectiva`. Detalle carrera sin `valor`. Nunca escribe en `public`.

- [ ] **Step 1: Pruebas de sincronización que fallan** (`SincronizadorNovedadesTests`):
  - `Primer_nombramiento_llega_como_ingreso_y_el_segundo_como_movimiento`
  - `Cese_llega_con_su_fecha_de_rige`
  - `Novedad_de_carrera_llega_sin_cambiar_su_estado_de_entrega` (`novedad_carrera.estado_entrega` sigue `Pendiente`)
  - `Sincronizar_dos_veces_no_duplica` (segundo resultado: `Nuevas = 0`, `SinCambio = n`)
  - `Nombramiento_corregido_crea_version_2` (la 1 queda `Sustituida`)
  - `Fila_con_error_se_reintenta` (subclase de prueba cuyo `Validar` lanza para un `OrigenId` dado: queda `Error` con mensaje y las demás filas entran; con el sincronizador normal, la siguiente corrida la pasa a `Recibida`)
  - `Solo_sincroniza_la_institucion_indicada`
- [ ] **Step 2: Pruebas de API que fallan** (`NovedadesTests`):
  - `Novedad_manual_exige_concepto_de_pago_y_monto_o_cantidad` (ambos o ninguno → 400)
  - `Novedad_manual_con_concepto_de_carrera_la_rechaza_la_bd` (API 400 y SQL directo `23503`)
  - `Quien_registra_no_aprueba`
  - `Novedad_recibida_de_gente360_no_se_edita_ni_se_anula` (API 409; SQL directo `23514`)
  - `Anular_conserva_la_fila_con_anulada_en`
  - `Sincronizar_exige_calcular_y_listar_solo_ver`
  - `Otra_institucion_no_ve_novedades` y `Admin_sin_permiso_reservado_recibe_403`
- [ ] **Step 3: Ejecutar; fallan.**
- [ ] **Step 4: Implementar** entidad, migración, sincronizador, endpoints y paso diario (`SincronizarNovedadesPlanillaAsync`, solo con planillas activo). Bitácora `novedades_sincronizadas` (conteos), `novedad_registrada|aprobada|rechazada|anulada` (id, persona, código del concepto; nunca monto).
- [ ] **Step 5: Ejecutar ambas clases y `NoFugaTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): novedades sincronizadas de Gente 360 y carrera, y novedades manuales con doble aprobacion (Inc33Novedad)`

---

## Task 5: Vínculo usuario-persona confirmado (riesgo heredado del Inc 28)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Seguridad/Usuario.cs` (`long? PersonaConfirmadaId`), `Gente360DbContext.cs` (columna `persona_confirmada_id`)
- Create: migración `Inc33VinculoPersona` (`--context Gente360DbContext`)
- Modify: `Dominio/Seguridad/ICustodiaAccesos.cs`, `Infraestructura/Seguridad/CustodiaAccesos.cs`, `Api/Endpoints/AccesosReservadosEndpoints.cs`, `Api/Endpoints/UsuariosEndpoints.cs`
- Create: `backend/src/Gente360.Api/Seguridad/FiltroVinculoPersona.cs`, `backend/src/Gente360.Api/Endpoints/MiPlanillaEndpoints.cs` (grupo `/mi-planilla` con `GET /mi-planilla/vinculo` → `{ personaId }`); Modify: `Program.cs` (`app.MapMiPlanilla();`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/VinculoPersonaTests.cs`

**Interfaces:**
- Produces:
  - `ICustodiaAccesos.VinculosPorConfirmarAsync(long inst, CancellationToken ct) -> Task<IReadOnlyList<VinculoPorConfirmar>>`; `ICustodiaAccesos.ConfirmarVinculoAsync(long inst, long custodioId, long usuarioId, bool verificado, CancellationToken ct) -> Task<ResultadoConfirmacion>` (reutiliza `NoEsCustodio`, `EsPropio`, `UsuarioInactivo`, `ClaveTemporal`).
  - `sealed record VinculoPorConfirmar(long UsuarioId, string Nombre, string Correo, long PersonaId, string Persona, bool ClaveTemporal);`
  - `GET /accesos-reservados/{recurso}/vinculos` y `POST /accesos-reservados/{recurso}/vinculos/{usuarioId:long}/confirmar` `{ verificado }` (solo `recurso = planilla`, si no 404; custodia; step-up `VerificarAsync(http, actor, inst, "vinculo_persona", usuarioId, ct)`).
  - `static RouteGroupBuilder RequiereVinculoPersonaConfirmado(this RouteGroupBuilder g)`: 403 `{ error = "sin_persona" }` si `PersonaId` es null; 403 `{ error = "vinculo_no_confirmado" }` si `PersonaConfirmadaId != PersonaId`.
  - `static class MiPlanillaHelper { static Task<(long Inst, long PersonaId, Usuario Actor)?> PropiaAsync(HttpContext http, CancellationToken ct); }`

**Migración:** `ADD COLUMN persona_confirmada_id bigint NULL`; `UPDATE usuario SET persona_confirmada_id = persona_id WHERE persona_id IS NOT NULL;` (vínculos previos quedan confirmados); `Down` la elimina.

- [ ] **Step 1: Pruebas que fallan:**
  - `Vinculo_existente_queda_confirmado_por_la_migracion`
  - `Religar_usuario_bloquea_mi_planilla_hasta_que_custodia_confirme` (`PUT /usuarios/{id}/persona` → `GET /mi-planilla/vinculo` 403 `vinculo_no_confirmado`; tras confirmar, 200 con el nuevo `personaId`)
  - `Mi_planilla_con_modulo_inactivo_responde_403`
  - `Religar_suspende_los_accesos_planilla_del_usuario`
  - `Custodia_no_confirma_su_propio_vinculo` y `Confirmar_sin_reautenticacion_no_aplica`
  - `Usuario_con_clave_temporal_no_se_confirma`
  - `Desligar_deja_sin_persona_y_mi_planilla_responde_sin_persona`
  - `Custodia_no_ve_vinculos_de_otra_institucion`
- [ ] **Step 2: Ejecutar; fallan.**
- [ ] **Step 3: Implementar.** En `PUT /usuarios/{id}/persona`, en el mismo `SaveChanges`, `PersonaConfirmadaId = null`; después del commit, `SuspenderAccesoAsync(inst, id, RecursosReservados.Planilla, null, "vinculo_persona_cambiado", ct)`. Bitácora `usuario_persona_vinculo_confirmado`.
- [ ] **Step 4: Ejecutar `VinculoPersonaTests` y `CustodiaAccesosTests`; pasan.**
- [ ] **Step 5: Commit** `feat(seguridad): el vinculo usuario-persona lo confirma una custodia antes de usar mi planilla (Inc33VinculoPersona)`

---

## Task 6: Cuenta IBAN (HU-PLA-10)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Personas/CuentaPago.cs`, `ValidadorIban.cs`, `ReglaCuentaPago.cs`
- Create: `backend/src/Gente360.Infraestructura/Seguridad/ProtectorCuentasPago.cs`, `backend/src/Gente360.Infraestructura/Planillas/AvisosPlanilla.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<CuentaPago> Cuentas`); migración `Inc33CuentaPago`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasCuentasEndpoints.cs`; Modify: `MiPlanillaEndpoints.cs` (cuenta), `Program.cs`, `PlanillasEndpoints.cs`, `Dominio/Notificaciones/CatalogoTiposNotificacion.cs`, `CatalogoTiposNotificacionTests.cs`
- Modify: `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/ValidadorIbanTests.cs`, `Unidad/ReglaCuentaPagoTests.cs`, `Planillas/CuentaPagoTests.cs`

**Interfaces:**
- Produces:
  - `class CuentaPago { long Id; long InstitucionId; long PersonaId; string IbanCifrado; string Ultimos4; long? DocumentoId; DateOnly? VigenteDesde; DateOnly? VigenteHasta; EstadoPropuesta Estado; long PropuestoPor; DateTimeOffset PropuestoEn; long? ResueltoPor; DateTimeOffset? ResueltoEn; string? MotivoRechazo; }`
  - `static class ValidadorIban { static string? Normalizar(string? entrada); }` — quita espacios, mayúsculas; válido solo si `CR` + 20 dígitos (22 caracteres) y módulo 97 = 1; si no, null.
  - `static class ReglaCuentaPago { static DateOnly? PrimerPagoConCuentaNueva(DateOnly aprobadaEl, IEnumerable<PeriodoPago> periodosVivos); }` — `FechaPago` del primer periodo con `FechaCorteNovedades >= aprobadaEl`; null sin calendario.
  - `interface IProtectorCuentasPago { string Cifrar(string iban); string? Descifrar(string? cifrado); }`; `ProtectorCuentasPago.Proposito = "Gente360.Planillas.CuentaPago.v1"`.
  - `sealed class AvisosPlanilla(Gente360DbContext db, INotificacionRepositorio notificaciones, IEntregaRepositorio entregas, ResolutorDestinatarios resolutor, TimeProvider reloj) { Task CuentaSolicitadaAsync(long inst, long cuentaId, long personaId, CancellationToken ct); Task CuentaResueltaAsync(long inst, long cuentaId, long personaId, bool aprobada, DateOnly? primerPago, CancellationToken ct); }` (Task 7 y 8 agregan métodos).
  - Tipos de notificación (`SoloCorreo`): `planilla_cuenta_solicitada`, `planilla_cuenta_resuelta`.
  - `record MiCuentaDto(CuentaResumen? Vigente, CuentaResumen? Pendiente)`; `record CuentaResumen(long Id, string Ultimos4, string Estado, DateOnly? VigenteDesde, DateOnly? PrimerPago, string? MotivoRechazo)`
  - `GET /mi-planilla/cuenta`; `POST /mi-planilla/cuenta` `{ iban, documentoId? }` con step-up (`entidad = "cuenta_pago"`, `entidadId = personaId`).
  - `GET /planillas/cuentas/por-revisar` (revisar): `record CuentaPorRevisarDto(long Id, long PersonaId, string Persona, string Ultimos4, string? UltimosAnterior4, long? DocumentoId, DateTimeOffset PropuestoEn)`; `POST /planillas/cuentas/{id:long}/aprobar` (revisar + step-up) devuelve `{ vigenteDesde, primerPago }`; `POST /planillas/cuentas/{id:long}/rechazar` `{ motivo }` (revisar + step-up).

**SQL:** FK a `public.persona`; `CHECK (ultimos4 ~ '^[0-9]{4}$')`; `CHECK (estado <> 'Aprobado' OR vigente_desde IS NOT NULL)`; dos personas; `EXCLUDE ... (institucion_id WITH =, persona_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado')`; índice único parcial `(institucion_id, persona_id) WHERE estado = 'Propuesto'`; trigger `proteger_aprobado`; RLS + GRANT sin DELETE.

- [ ] **Step 1: Pruebas unitarias que fallan:**

```csharp
ValidadorIban.Normalizar("CR05 0152 0200 1026 2840 66") == "CR05015202001026284066"
ValidadorIban.Normalizar("cr05015202001026284066")      == "CR05015202001026284066"
ValidadorIban.Normalizar("CR05015202001026284067")      == null   // digito de control
ValidadorIban.Normalizar("CR0501520200102628406")       == null   // 21 caracteres
ValidadorIban.Normalizar("GB82WEST12345698765432")      == null   // no es CR
// ReglaCuentaPago con GeneradorCalendario.Generar(2027, Mensual, 3, {}) (corte enero 2027-01-26, febrero 2027-02-23):
PrimerPagoConCuentaNueva(2027-01-26, ...) == 2027-01-29   // el dia del corte todavia entra
PrimerPagoConCuentaNueva(2027-01-27, ...) == 2027-02-26   // despues del corte: periodo siguiente
PrimerPagoConCuentaNueva(2027-01-27, [])  == null
Iban_cifrado_no_se_descifra_con_el_proposito_del_doble_factor   // ProtectorSecretos.Descifrar(ProtectorCuentasPago.Cifrar(x)) == null
```

- [ ] **Step 2: Pruebas de integración que fallan** (`CuentaPagoTests`; titular con `UsuarioConCredenciales(inst, correo, personaId, clave)` y vínculo confirmado):
  - `Registrar_valida_formato_y_exige_reautenticacion` (IBAN inválido → 400 `iban`; sin cabeceras step-up → 400 `step_up_requerido`)
  - `Registrar_guarda_cifrado_y_solo_devuelve_los_ultimos_cuatro` (`iban_cifrado` ≠ IBAN en la BD; respuesta con `"4066"` y sin el IBAN)
  - `Solo_una_solicitud_pendiente_por_persona`
  - `Cuenta_solicitada_avisa_a_todos_los_usuarios_ligados_incluido_el_actor` (notificación `planilla_cuenta_solicitada` para el titular y para quien tiene `revisar`, con entrega por correo)
  - `Quien_esta_ligado_a_la_persona_no_revisa_su_cuenta` (409 `revision_propia`)
  - `Aprobar_cierra_la_cuenta_anterior_y_devuelve_el_primer_pago`
  - `Segunda_aprobacion_el_mismo_dia_da_409`
  - `Bitacora_y_notificaciones_de_cuenta_no_llevan_iban` (ni el IBAN ni `"4066"` en `bitacora.detalle` ni en `notificacion.cuerpo`)
  - `Revisar_exige_planilla_revisar_y_admin_sin_permiso_recibe_403`
  - `Mi_cuenta_de_otra_institucion_o_sin_vinculo_no_responde` (403)
- [ ] **Step 3: Ejecutar; fallan.**
- [ ] **Step 4: Implementar** (R9, R10). Registrar `IProtectorCuentasPago` como singleton y `AvisosPlanilla` como scoped. El documento opcional debe ser un documento activo de la persona. Bitácora `cuenta_pago_solicitada|aprobada|rechazada` con id y `personaId`.
- [ ] **Step 5: Ejecutar las tres clases, `CatalogoTiposNotificacionTests` y `NoFugaTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): cuenta IBAN cifrada con reautenticacion, aviso y revision de otra persona (Inc33CuentaPago)`

---

## Task 7: Créditos fiscales (HU-PLA-11)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Personas/CreditoFiscal.cs`, `RequisitosCreditoFiscal.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/VencimientoCreditosFiscales.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<CreditoFiscal> Creditos`); migración `Inc33CreditoFiscal`
- Modify: `MiPlanillaEndpoints.cs`, `PlanillasPersonasEndpoints.cs`, `AvisosPlanilla.cs`, `NotificacionesWorker.cs`, `CatalogoTiposNotificacion.cs`, `CatalogoTiposNotificacionTests.cs`, `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/RequisitosCreditoFiscalTests.cs`, `Planillas/CreditoFiscalTests.cs`

**Interfaces:**
- Produces:
  - `enum TipoCreditoFiscal { Hijo, Conyuge }`; `enum CausalCreditoHijo { MenorEdad, Discapacidad, Estudiante }`; `enum EstadoCreditoFiscal { Vigente, Suspendido, Retirado }`
  - `class CreditoFiscal { long Id; long InstitucionId; long PersonaId; long DependienteId; TipoCreditoFiscal Tipo; CausalCreditoHijo? Causal; long? DocumentoId; DateOnly VigenteDesde; DateOnly? VigenteHasta; EstadoCreditoFiscal Estado; string? MotivoSuspension; DateTimeOffset? SuspendidoEn; long DeclaradoPor; DateTimeOffset DeclaradoEn; DateTimeOffset? RetiradoEn; }`
  - `sealed record EvaluacionCredito(bool Cumple, CausalCreditoHijo? Causal, DateOnly? Hasta, string? Motivo);`
  - `static class RequisitosCreditoFiscal { static EvaluacionCredito Evaluar(TipoCreditoFiscal tipo, DateOnly? nacimiento, bool discapacidad, bool estudiante, DateOnly desde); }`
  - `sealed class VencimientoCreditosFiscales(...) { Task<int> EjecutarAsync(long inst, DateOnly hoy, CancellationToken ct); }`
  - Tipo de notificación `planilla_credito_suspendido` (a los usuarios ligados a la persona y a `RolConPermiso("planilla","calcular")`).
  - `record CreditoDto(long Id, long DependienteId, string Dependiente, string Tipo, string? Causal, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, string? MotivoSuspension)`; `record DependienteDeclarableDto(long Id, string Nombre, string Parentesco, DateOnly? FechaNacimiento, bool TieneDiscapacidad)` (sin número de identificación).
  - `GET /mi-planilla/creditos` → `{ creditos: CreditoDto[], dependientes: DependienteDeclarableDto[] }`; `POST /mi-planilla/creditos` `{ dependienteId, tipo, estudiante, documentoId?, vigenteDesde }` (step-up, `entidad = "credito_fiscal"`); `POST /mi-planilla/creditos/{id:long}/retirar` (step-up).
  - `GET /planillas/personas/{personaId:long}/creditos` (ver); `POST /planillas/creditos/{id:long}/suspender` `{ motivo }` (calcular).

**SQL:** FK a `public.persona` y `(dependiente_id, institucion_id) → public.dependiente_familiar(id, institucion_id)`; `CHECK` de enums; `CHECK ((tipo = 'Hijo') = (causal IS NOT NULL))`; `CHECK (causal <> 'Estudiante' OR documento_id IS NOT NULL)`; índice único parcial `(institucion_id, persona_id, dependiente_id) WHERE retirado_en IS NULL`; índice único parcial `(institucion_id, persona_id) WHERE tipo = 'Conyuge' AND estado = 'Vigente'`; RLS + GRANT sin DELETE. El dependiente debe ser de la misma persona (API, 404).

- [ ] **Step 1: Pruebas unitarias que fallan:**

```csharp
Evaluar(Hijo, 2010-05-20, false, false, 2027-01-01) == (true, MenorEdad, 2028-05-20, null)
Evaluar(Hijo, 2005-03-10, false, true,  2027-01-01) == (true, Estudiante, 2030-03-10, null)
Evaluar(Hijo, 2000-01-01, false, true,  2027-01-01).Cumple == false   // ya tiene 27
Evaluar(Hijo, 2000-01-01, false, false, 2027-01-01).Cumple == false   // adulto sin causal
Evaluar(Hijo, 2000-01-01, true,  false, 2027-01-01) == (true, Discapacidad, null, null)
Evaluar(Hijo, null, false, false, 2027-01-01).Motivo == "dependiente_sin_fecha_nacimiento"
Evaluar(Conyuge, null, false, false, 2027-01-01) == (true, null, null, null)
```

- [ ] **Step 2: Pruebas de integración que fallan:**
  - `Declarar_reutiliza_el_dependiente_y_exige_reautenticacion`
  - `Dependiente_de_otra_persona_da_404`
  - `Hijo_que_no_cumple_da_409_con_el_motivo`
  - `Estudiante_sin_documento_da_400`
  - `Segundo_conyuge_vigente_da_409`
  - `Al_vencer_se_suspende_y_avisa` (`VencimientoCreditosFiscales.EjecutarAsync(inst, 2028-05-20)` → `Suspendido` y notificación `planilla_credito_suspendido`)
  - `Dependiente_desactivado_suspende_el_credito`
  - `Retirar_conserva_la_fila` y `Bitacora_de_creditos_no_lleva_identificacion_del_dependiente`
  - `Analista_ve_creditos_con_ver_y_suspende_con_calcular`
- [ ] **Step 3: Ejecutar; fallan.**
- [ ] **Step 4: Implementar** (R12) y llamar `VencimientoCreditosFiscales` en el pase diario con su propio try/catch, solo con planillas activo. Bitácora `credito_fiscal_declarado|retirado|suspendido` con id y `personaId`.
- [ ] **Step 5: Ejecutar ambas clases, `CatalogoTiposNotificacionTests` y `NoFugaTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): creditos fiscales sobre los dependientes, con vencimiento y aviso (Inc33CreditoFiscal)`

---

## Task 8: Personas, insumos y reporte de datos faltantes

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Insumos/IFuenteInsumos.cs`, `IEscalaSalarial.cs`, `IReporteDatosFaltantes.cs`, `DatoFaltante.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/FuenteInsumosGente360.cs`, `EscalaSalarialSinAprobar.cs`, `ReporteDatosFaltantes.cs`, `Notificaciones/GeneradorCortePlanillas.cs`
- Modify: `PlanillasPersonasEndpoints.cs`, `Program.cs`, `NotificacionesWorker.cs`, `CatalogoTiposNotificacion.cs`, `CatalogoTiposNotificacionTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/DatosFaltantesTests.cs`, `PersonasPlanillaTests.cs`, `Notificaciones/GeneradorCortePlanillasTests.cs`

**Interfaces:**
- Produces:
  - `sealed record NombramientoInsumo(long PersonaId, string Nombre, string Identificacion, long NombramientoId, string Puesto, long? PlazaId, string? NumeroPlaza, long? CategoriaSalarialId, TipoCategoriaSalarial? TipoCategoria, decimal? MontoBasePlaza, bool MontoDesdeHistorial, long? JornadaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);`
  - `interface IFuenteInsumos { Task<IReadOnlyList<NombramientoInsumo>> NombramientosVigentesAsync(long inst, DateOnly fecha, CancellationToken ct); }` (solo lectura de `Gente360DbContext`; R2).
  - `sealed record MontoEscala(decimal Monto, TipoCategoriaSalarial Tipo, DateOnly VigenteDesde);` `interface IEscalaSalarial { Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct); }`; `EscalaSalarialSinAprobar` devuelve siempre null (R1).
  - `enum SeveridadDato { Bloquea, Alerta }`; `sealed record DatoFaltante(string Codigo, SeveridadDato Severidad, long? PersonaId, string? Persona, string Mensaje, string? Referencia);`
  - `interface IReporteDatosFaltantes { Task<IReadOnlyList<DatoFaltante>> GenerarAsync(long inst, DateOnly fecha, CancellationToken ct); }` (el Inc 35 lo reutiliza).
  - `GET /planillas/datos-faltantes?fecha=&periodoId=` (ver; `periodoId` usa su `FechaCorteNovedades`).
  - `GET /planillas/personas?fecha=` (ver) → `PersonaFilaDto(long PersonaId, string Nombre, string Identificacion, string Puesto, string? Plaza, string? Esquema, bool CuentaVigente, int Componentes, int Bloqueos, int Alertas)`.
  - `GET /planillas/personas/{personaId:long}?fecha=` (ver) → `PersonaPlanillaDto(NombramientoInsumo Nombramiento, string? MontoEscala, PerfilDto? Perfil, IReadOnlyList<ComponenteDto> Componentes, CuentaResumen? Cuenta, IReadOnlyList<CreditoDto> Creditos, IReadOnlyList<NovedadDto> Novedades, IReadOnlyList<DatoFaltante> Faltantes)`; registra `planilla_persona_consultada` (R15).
  - `sealed class GeneradorCortePlanillas(...) { Task<int> GenerarAsync(long inst, CancellationToken ct); }`; tipo `planilla_corte_proximo` a `RolConPermiso("planilla","calcular")` y `("planilla","revisar")`.

**Códigos del reporte** (mensajes sin montos; referencia = id o código):

| Código | Severidad | Cuándo |
| --- | --- | --- |
| `sin_calendario` | Bloquea | Ningún periodo vivo cubre la fecha |
| `nombramiento_sin_plaza` | Bloquea | `PlazaId` null |
| `plaza_sin_categoria` | Bloquea | Plaza sin `CategoriaSalarialId` |
| `escala_sin_monto` | Alerta | `IEscalaSalarial` devuelve null (siempre, hasta el Inc 32) |
| `diferencia_plaza_escala` | Alerta | Monto de la plaza ≠ monto de la escala; «se usará la escala» |
| `plaza_sin_historial` | Alerta | Monto tomado de `Plaza.MontoBase` |
| `jornada_sin_catalogo` | Bloquea | `Nombramiento.JornadaId` null |
| `sin_perfil_pago` | Bloquea | Sin perfil aprobado vigente |
| `perfil_distinto_de_categoria` | Alerta | `Global` con categoría `BaseMasPluses`, o al revés |
| `componente_concepto_no_vigente` | Bloquea | Componente aprobado cuyo plus no tiene concepto con versión aprobada vigente |
| `componente_excluido_global` | Bloquea | Perfil `Global` con componente cuyo concepto no lo permite |
| `carrera_con_global` | Alerta | Perfil `Global` con novedad de carrera vigente |
| `sin_cuenta` | Bloquea | Sin cuenta aprobada vigente |
| `cuenta_por_revisar` | Alerta | Cuenta `Propuesto` |
| `credito_duplicado` | Alerta | Mismo `NumeroIdentificacion` de hijo con crédito vigente en dos personas |
| `novedad_sin_aprobar` | Alerta | Novedad manual `Propuesta` con rige ≤ fecha |
| `novedad_con_error` | Bloquea | Novedad `Error` de la persona |

- [ ] **Step 1: Pruebas que fallan** (`DatosFaltantesTests`):
  - `Persona_completa_no_tiene_bloqueos` (plaza con categoría, jornada de catálogo, perfil, cuenta y calendario; solo queda `escala_sin_monto`)
  - `Escala_inexistente_se_informa_sin_comparar` (no aparece `diferencia_plaza_escala`)
  - `Con_escala_distinta_se_informa_y_no_bloquea` (registrar un doble de `IEscalaSalarial` en la fábrica con otro monto → `diferencia_plaza_escala` con severidad `Alerta`)
  - `Monto_de_la_plaza_sale_del_ultimo_movimiento_a_la_fecha` (movimientos 2027-01-01 y 2027-07-01; fecha 2027-03-31 usa el primero)
  - `Cada_codigo_bloqueante_aparece_cuando_falta_su_dato` (Theory sobre los códigos `Bloquea` de la tabla)
  - `Credito_duplicado_marca_a_ambas_personas`
  - `Plus_sin_reconocimiento_no_aparece_en_insumos` (plus con concepto aprobado pero sin `componente_persona`: el detalle de la persona no lo lista)
  - `Reporte_no_incluye_montos` (ningún `Mensaje` contiene dígitos del monto de la plaza)
- [ ] **Step 2: Pruebas que fallan** (`PersonasPlanillaTests`): `Lista_solo_personas_con_nombramiento_vigente_a_la_fecha`, `Detalle_registra_consulta_en_bitacora_sin_montos`, `Otra_institucion_da_404`, `Admin_sin_permiso_reservado_recibe_403`, `Plataforma_recibe_403`. (`GeneradorCortePlanillasTests`): `Avisa_dos_dias_antes_del_corte_solo_si_hay_pendientes`, `No_avisa_dos_veces_el_mismo_periodo`, `Sin_planillas_activo_no_avisa` (reloj fijo `IReloj`, patrón `RevisionPorMovimientoTests`).
- [ ] **Step 3: Ejecutar; fallan.**
- [ ] **Step 4: Implementar.** Orden de lectura: `IFuenteInsumos` (public) y luego planilla. Registrar `IFuenteInsumos`, `IEscalaSalarial` (`EscalaSalarialSinAprobar`, con comentario «el Inc 32 reemplaza este registro»), `IReporteDatosFaltantes`, `GeneradorCortePlanillas`. Corte: `hoy == FechaCorteNovedades - 2 días`; pendientes = novedades `Propuesta` o `Error` del periodo y cuentas `Propuesto`; `ClaveDedup = plcorte:{periodoId}:{uid}`.
- [ ] **Step 5: Ejecutar las tres clases y `CatalogoTiposNotificacionTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): personas e insumos de Gente 360 y reporte de datos faltantes antes del primer calculo`

---

## Task 9: Pantallas de planillas (analista, revisión y custodia)

**Files:**
- Modify: `frontend/src/app/core/api/planillas.api.ts` (periodos, personas, perfiles, componentes, novedades, datos faltantes, cuentas por revisar), `core/api/accesos-reservados.api.ts` (vínculos)
- Create en `frontend/src/app/features/planillas/`: `periodos`, `personas`, `persona-detalle`, `novedades`, `datos-faltantes`, `cuentas` (`.ts`, `.html`, `.spec.ts` cada una)
- Modify: `features/planillas/accesos.ts/.html/.spec.ts` (sección «Vínculos por confirmar»), `features/planillas/planillas.ts` (menú), `app.routes.ts`, `planillas.testing.ts`

| Ruta | Guard | Contenido |
| --- | --- | --- |
| `/planillas/periodos` | `moduloGuard('planillas')` + `planilla.configurar` | Año, generar con días hábiles de corte, editar pago y corte; aviso si la frecuencia falta o no se soporta |
| `/planillas/personas` | `+ planilla.ver` | Lista con esquema, cuenta, componentes, bloqueos y alertas |
| `/planillas/personas/:id` | `+ planilla.ver` | Datos de Gente 360 en solo lectura, perfil, componentes, cuenta (últimos 4), créditos, novedades y faltantes; proponer con `calcular`, aprobar con `revisar` |
| `/planillas/novedades` | `+ planilla.ver` | Filtros, sincronizar y registrar con `calcular`, aprobar con `revisar` |
| `/planillas/datos-faltantes` | `+ planilla.ver` | Agrupado por severidad, enlace a la persona |
| `/planillas/cuentas` | `+ planilla.revisar` | Cuentas por revisar con `StepUpService` |

- [ ] **Step 1: Specs que fallan** (Vitest, patrón `conceptos.spec.ts`):
  - `periodos`: con 409 `frecuencia_no_definida` muestra «Defina la frecuencia de pago en Configuraci\u00f3n» y no muestra la tabla; marca los pagos movidos.
  - `persona-detalle`: los datos de Gente 360 no tienen campos editables; el botón aprobar no aparece en propuestas propias; ningún botón ni texto dice «Pagar».
  - `novedades`: una novedad `Recibida` no ofrece anular; registrar sin monto ni cantidad no envía.
  - `datos-faltantes`: muestra primero los `Bloquea`.
  - `cuentas`: aprobar llama `stepUp.post` y muestra el primer pago devuelto; nunca muestra más que los últimos 4.
  - `accesos`: un vínculo con clave temporal no se puede confirmar.
- [ ] **Step 2: Ejecutar cada spec;** `npx ng test --watch=false --include src/app/features/planillas/<archivo>.spec.ts` → fallan.
- [ ] **Step 3: Implementar.** Montos con `cifras.ts`; estados con texto, no solo color; etiquetas y `aria-describedby` en cada campo.
- [ ] **Step 4: Ejecutar los specs y `npx ng build`;** pasan y el build no excede el presupuesto.
- [ ] **Step 5: Commit** `feat(planillas): pantallas de calendario, personas, novedades, faltantes y cuentas`

---

## Task 10: Mi planilla — cuenta y créditos de la persona titular

**Files:**
- Create: `frontend/src/app/core/api/mi-planilla.api.ts`, `frontend/src/app/features/mi-planilla/mi-planilla.ts`, `mi-planilla.html`, `mi-planilla.spec.ts`
- Modify: `app.routes.ts` (`{ path: 'mi-planilla', canActivate: [moduloGuard('planillas')] }`), `shared/layout/shell.ts` (entrada en el grupo de autoservicio con `modulo: 'planillas'`, sin permiso)

**Interfaces:**
- Consumes: `GET|POST /mi-planilla/cuenta`, `GET|POST /mi-planilla/creditos`, `POST /mi-planilla/creditos/{id}/retirar` (Tasks 6 y 7); `StepUpService.post`.

- [ ] **Step 1: Spec que falla** (`mi-planilla.spec.ts`):
  - muestra la cuenta vigente como `**** 4066` y la pendiente con «En revisi\u00f3n»;
  - el IBAN inválido no se envía (validación local de longitud y prefijo `CR`; el servidor decide el dígito de control);
  - registrar usa `stepUp.post` y luego muestra «Se usar\u00e1 a partir del pago del …» cuando ya hay `primerPago`;
  - con 403 `vinculo_no_confirmado` muestra «Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos.» y oculta los formularios;
  - el formulario de crédito lista solo los dependientes declarables y pide documento si marca «estudiante».
- [ ] **Step 2: Ejecutar;** `npx ng test --watch=false --include src/app/features/mi-planilla/mi-planilla.spec.ts` → falla.
- [ ] **Step 3: Implementar.** El campo IBAN no se guarda en signals tras enviar (se limpia).
- [ ] **Step 4: Ejecutar el spec y `npx ng build`; pasan.**
- [ ] **Step 5: Commit** `feat(planillas): mi planilla con cuenta IBAN y creditos fiscales para la persona titular`

---

## Task 11: Verificación, despliegue e integración

**Files:**
- Create: `docs/despliegue-inc33.md`

- [ ] **Step 1: Batería completa** backend (`dotnet test tests/Gente360.Pruebas -- xUnit.MaxParallelThreads=2`, coordinando con otras sesiones que estén corriendo suites) y frontend (`npx ng test --watch=false`). Solo se modificaron pruebas previas en `NoFugaTests`, `CatalogoTiposNotificacionTests` y, si hizo falta, `CustodiaAccesosTests` por la firma nueva de `ICustodiaAccesos`.
- [ ] **Step 2: `docs/despliegue-inc33.md`:** orden `Gente360DbContext` (`Inc33VinculoPersona`) y después `PlanillasDbContext` (`Inc33PeriodoPago`, `Inc33PerfilPago`, `Inc33ComponentePersona`, `Inc33Novedad`, `Inc33CuentaPago`, `Inc33CreditoFiscal`); sin permisos nuevos; el key ring de Data Protection debe persistir entre despliegues (si se pierde, los IBAN no se descifran en el Inc 37); el IFAM no puede generar su calendario hasta configurar la frecuencia; los vínculos existentes quedan confirmados; reversión por `Down`.
- [ ] **Step 3: Recorrido manual en QA** con cuatro cuentas (analista `calcular`, revisión `revisar`, custodia y una persona titular): generar 2027 mensual, sincronizar novedades, proponer y aprobar perfil y un componente, registrar una cuenta desde Mi planilla (con reautenticación) y aprobarla, declarar un hijo, revisar el reporte de datos faltantes. Religar la cuenta de la titular y comprobar que Mi planilla queda bloqueada hasta la confirmación.
- [ ] **Step 4: Revisión de seguridad** de las Tasks 5 y 6 por una persona o agente que no las programó, con el Review Focus como lista.
- [ ] **Step 5: Migraciones sobre copia de QA:** aplicar ambos contextos y probar `Down` de cada migración nueva.
- [ ] **Step 6: PR** hacia `main`. Si el Inc 30 se integró antes, regenerar las migraciones del Inc 33 sobre los snapshots nuevos (ver Global Constraints).

---

## Cobertura de historias

| Historia | En este incremento | Queda para |
| --- | --- | --- |
| HU-PLA-05 Calendario | Generar por frecuencia, día hábil anterior, aviso dos días antes del corte | — |
| HU-PLA-07 Recibir datos de Gente 360 | Ingreso, movimiento y cese como novedad con rige, sin duplicar, reintento, solo lectura | Ascenso, traslado y cambio de jornada llegan como `Movimiento`; distinguirlos exige leer la acción de personal (Inc 35 si el motor lo necesita) |
| HU-PLA-08 Esquema salarial | Perfil global o compuesto; global rechaza componentes excluidos; alerta de carrera con global | «Compuesto que iguala al global»: requiere el cálculo, Inc 35 |
| HU-PLA-09 Carrera profesional | Altas, bajas y cambios recibidos desde `NovedadCarrera` | Retroactivo y proporción (Inc 35); devolver lo pagado y diferencias al cierre (Inc 37) |
| HU-PLA-10 Cuenta de pago | Formato, reautenticación, aviso, revisión de otra persona, cuenta anterior si cambia después del corte | Uso en el archivo bancario: Inc 37 |
| HU-PLA-11 Créditos fiscales | Reutiliza dependientes, suspende y avisa al vencer, alerta de duplicado | Monto del crédito en la renta: Inc 35 |
| Reporte de datos faltantes (spec entrega 1) | Completo, con la costura de la escala | Bloquear el cálculo: Inc 35 |

## Qué se comprobó al redactar este plan

- Firmas, tablas y rutas citadas se leyeron en `main@dabc3eb`: `ConfiguracionPlanilla.FrecuenciaPago` (enum de cuatro valores), `CategoriaSalarial` (sin aprobación ni versión), `Plaza`/`MovimientoPlaza` (`MontoBase`, `CategoriaSalarialId`), `Nombramiento.JornadaId`, `NovedadCarrera`, `DependienteFamiliar` (llave alterna con institución), `ProtectorSecretos.Proposito = "Gente360.Totp.v1"`, `IVerificadorStepUp`, `ICustodiaAccesos`, `PUT /usuarios/{id}/persona` (única escritura de `Usuario.PersonaId`), `GeneradorEventos` (no avisa al actor) y `uq_concepto_admite_plus` (Inc 31).
- `feat/manual-puestos-etapa2` (Inc 30) se revisó solo para confirmar que nada de este plan depende de él.
- El IBAN de prueba `CR05015202001026284066` da módulo 97 = 1; el último dígito cambiado a 7 no.
- Las fechas de 2027 se calcularon a mano (1-ene-2027 es viernes).
- El código C# y TypeScript **no se compiló**; las pruebas de cada tarea lo validan.
