# Planillas, Inc 33.2: novedades, pluses reconocidos, vínculo confirmado y datos faltantes — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Completar sobre `main` (Inc 33.1, base de pago) lo que el motor del Inc 35 necesita y `main` todavía no tiene: novedades de Gente 360, pluses reconocidos a la persona, vínculo usuario-persona confirmado para Mi planilla, reporte de datos faltantes con su interfaz reutilizable y aviso dos días antes del corte. No calcula ni paga.

**Architecture:** `main` es la base y no se cambian sus decisiones (adelanto, responsable de créditos, IBAN reescrito desde el respaldo, conceptos `SalarioBase`/`SalarioGlobal`). Se portan piezas ya revisadas de la rama `feat/planillas-insumos-inc33` (worktree `C:/PROYECTO/GENTE360/.worktrees/planillas-insumos`, punta `9482c8e`), reescritas al modelo de `main`: el plus reconocido pasa a ser un `InsumoPropuesto` más y se resuelve en la bandeja «Por revisar» de `main`; las novedades y el reporte son tablas y servicios nuevos; el vínculo agrega una columna en `public.usuario` y cierra el grupo `/planillas/mi-planilla`.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL 17 con RLS, Angular 22 (standalone + signals), xUnit + Testcontainers, Vitest.

**Spec:** `docs/despliegue-inc33.md` (lo que `main` ya entrega y sus límites) + plan de origen `docs/superpowers/plans/2026-12-28-planillas-insumos-inc33.md` y su bitácora `.superpowers/sdd/2026-12-28-planillas-insumos-inc33/progress.md`, ambos en el worktree `planillas-insumos` (leer con `git -C C:/PROYECTO/GENTE360/.worktrees/planillas-insumos show 9482c8e:<ruta>`). Historias: HU-PLA-07, 08 (componentes), 09 (carrera), R11 y el reporte de datos faltantes de la entrega 1.

**Base:** `main@a2cf7f4`. Rama `feat/planillas-inc33-2`, worktree `C:/PROYECTO/GENTE360/.worktrees/planillas-inc33-2`.

---

## Qué ya tiene `main` y NO se porta

| Pieza de la rama vieja | Commit | Por qué se descarta |
| --- | --- | --- |
| Calendario `periodo_pago` + pantalla | T1 `16ed564`, T9 `periodos` | `main` tiene `PeriodoPago` (`Desde`/`Hasta` inclusivos, `CorteNovedades`, `FechaAdelanto`) y `PlanillasPeriodosEndpoints` |
| Perfil de pago (esquema y régimen) | T2 `f93d6f0` | `main` tiene `PerfilPago : InsumoPropuesto` (solo `Esquema`); el régimen de pensión no se agrega aquí |
| Cuenta IBAN, `ValidadorIban`, `ProtectorCuentasPago`, `AvisosPlanilla`, pantalla `cuentas` | T6 `6f174bb`, T9 | `main` tiene `CuentaPago`, `Iban`, `IProtectorCuentas`, aviso por `GeneradorEventos` y la revisión que reescribe el IBAN |
| Créditos fiscales y `RequisitosCreditoFiscal` | T7 `83acfb6`, `87a637c` | `main` tiene `CreditoFiscal` por identificación y la persona responsable que valida |
| Suspensión diaria de créditos vencidos (`VencimientoCreditosFiscales`) | T7 | **Excluida a propósito:** `main` deja el cierre en manos de la responsable hasta confirmar la norma (despliegue-inc33 §5). Aquí solo se *informa* en el reporte (`credito_dependiente_sin_registro`) |
| Personas de planilla (lista y detalle), `PersonasPlanillaTests` | T8, T9 `personas`, `persona-detalle` | `main` tiene `GET /planillas/personas` y `/personas/{id}` y la pantalla con detalle en línea |
| Mi planilla (cuenta y créditos) | T10 `3a0b5fc`, `9482c8e` | `main` tiene `features/planillas/mi-planilla.ts`; solo se porta el estado «vínculo sin confirmar» |
| Enlace plus → concepto | — | Inc 31 en `main` (`plus_salarial.concepto_id` con FK a `uq_concepto_admite_plus`, `EstadoPagoPlus`). No reconoce pluses a personas: eso es la Task 2 |

## Rulings que se heredan de la bitácora (progress.md)

- **T3, traslape con Global (fix `0abdeef`):** al proponer y al aprobar un componente se buscan perfiles `Global` aprobados (pasados, vigentes o futuros) que se traslapen con `[desde, hasta ?? ∞)` y se evalúa la versión del concepto en `max(inicio componente, inicio perfil)`. Al aprobar un perfil `Global` se buscan componentes aprobados con `VigenteHasta` nulo o mayor que su inicio, con la misma regla. Cubre los dos órdenes.
- **T4:** (1) el trigger permite `Error → Recibida|Error` cambiando `tipo`, `fecha_rige`, `detalle`, `huella`, `mensaje`; (2) `Validar` por defecto rechaza `FechaRige` fuera de 1900–2999; (3) `Ingreso` vs `Movimiento` queda fuera de la huella (un nombramiento previo insertado tarde no re-versiona; se anota para el Inc 35); el worker fija el tenant (`FijarTenant`) antes de sincronizar.
- **T5:** trigger + CHECK en la BD; toda cuenta nace sin confirmar (trigger en INSERT); cambiar `persona_id`, pasar a clave temporal o reactivar anula la confirmación; el backfill confirma vínculos previos salvo con `debe_cambiar_clave`; desligar también suspende los accesos `planilla`; `/me/clave` (la propia titular) **no** anula; en una BD demo nueva la custodia confirma antes de usar Mi planilla.
- **T8 / D1 / R1:** la escala manda y solo se informa. `IEscalaSalarial` con `EscalaSalarialSinAprobar` (siempre null) hasta el Inc 32; el reporte emite `escala_sin_monto` y omite la comparación; con un doble que devuelve monto emite `diferencia_plaza_escala` (Alerta, nunca Bloquea).
- **T7, discapacidad:** el crédito de `main` no tiene causal, así que no hay nada que enmascarar. Regla que se mantiene: ninguna vista de analista, mensaje del reporte ni bitácora muestra la causal, la identificación ni el nombre del dependiente (referencia = id del crédito). Si un incremento futuro agrega causal, `Discapacidad` se devuelve como «Confidencial» sin el permiso de discapacidad del Inc 18.
- **T6, riesgo residual aceptado (aplica igual a `main`):** una persona con un segundo usuario sin persona ligada y con `planilla.revisar` podría resolver lo propio. Se documenta; no se corrige aquí.

## Global Constraints

- **RLS por institución:** toda tabla nueva lleva `institucion_id`, FK a `public.institucion`, `ENABLE ROW LEVEL SECURITY` y política `aislamiento_institucion` (`USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`); toda consulta filtra además por `ctx.InstitucionId!.Value`.
- **Sin DELETE:** `GRANT SELECT, INSERT, UPDATE ON planilla.<t> TO gente360_app`. Lo reemplazado se cierra con fecha (`vigente_hasta`, `anulada_en`).
- **Dos personas:** `CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por)` (en novedades `<> registrado_por`) + trigger `planilla.impedir_resolver_propio()` de `main` (nadie resuelve sobre sus propios datos) + el mismo chequeo en la API (403).
- **Migraciones:** encima de los snapshots de `main`, generadas con `dotnet ef migrations add` (compilar antes; nunca copiar Designer ni snapshot de la rama vieja). Desde `backend`: público `--context Gente360DbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura --output-dir Migraciones`; planilla igual con `--context PlanillasDbContext --output-dir Migraciones/Planillas`. CHECK, EXCLUDE, triggers, RLS y GRANT en `migrationBuilder.Sql(...)`; `Down` los revierte y elimina lo creado.
- **Una conexión a la vez:** leer `Gente360DbContext` primero y escribir `PlanillasDbContext` después; nunca consultar un contexto con transacción abierta en el otro.
- **Compuerta:** rutas de analista dentro del grupo `/planillas` de `PlanillasEndpoints` (módulo + `planilla.ver`); subgrupos `RequierePermiso(RecursosReservados.Planilla, "calcular"|"revisar")`. Nunca `RequiereAdminInstitucion`. Sin permisos nuevos.
- **Bitácora:** `PlanillasInsumosComun.RegistrarAsync` (entidad `persona_planilla`, detalle solo ids) o `IBitacoraServicio.Registrar` con ids y códigos, **después** del commit; nunca montos, cantidades, IBAN, identificaciones ni nombres de dependientes.
- **Encoding:** `\uXXXX` en strings C# y en templates TS con backticks; entidades en `.html` externos; tildes reales en `.md`. Mensajes de commit sin tildes.
- **Angular 22:** standalone, OnPush, signals, `@if`/`@for`, nunca `[(ngModel)]` (usar `[ngModel]="x()" (ngModelChange)="x.set($event)"`). Patrón de `features/planillas/personas.ts` y `planillas.testing.ts`.
- **Sin pagar:** ningún texto, botón ni notificación dice «pagar» ni «autorizar pago».
- **NoFugaTests:** las tablas nuevas `planilla.componente_persona` y `planilla.novedad_planilla` se **siembran** con filas de ambas instituciones (no van a `TablasSinSembrar`).
- **Notificaciones:** cada tipo nuevo se suma al catálogo y sube el conteo de `CatalogoTiposNotificacionTests` (hoy `46`).
- **Pruebas:** TDD por tarea con clases enfocadas: `dotnet test tests/Gente360.Pruebas --filter "FullyQualifiedName~<Clase>" -- xUnit.MaxParallelThreads=2` (desde `backend`); `npx ng test --watch=false --include <spec>` (desde `frontend`). La batería completa solo en la Task 7.
- **Commits** con trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Claude nunca mergea el PR.

## Review Focus

1. **Otra vía que cambia el vínculo sin anular la confirmación** (UPDATE directo, sembrador, reactivar, restablecer clave). → Task 1, `Trigger_anula_la_confirmacion_por_sql_directo` (UPDATE de `persona_id`, `debe_cambiar_clave=true` y `activo` false→true por SQL; cada uno deja `persona_confirmada_id` nulo).
2. **Componente excluido que queda bajo un perfil Global por el orden inverso.** → Task 2, `Orden_inverso_perfil_global_aprobado_despues_bloquea_aprobar_el_componente`.
3. **Aprobar un plus cierra por error otro plus o el esquema** (la rama genérica de `ResolverAsync` cierra «la abierta» de la persona). → Task 2, `Aprobar_componente_no_cierra_otros_componentes_ni_el_perfil`.
4. **Personas que hoy usan Mi planilla quedan bloqueadas tras desplegar.** → Task 1, `Vinculo_existente_queda_confirmado_por_la_migracion` (salvo clave temporal) y las pruebas de Mi planilla de `InsumosTests` siguen verdes.
5. **El reporte filtra montos o datos del dependiente.** → Task 4, `Reporte_no_incluye_montos_ni_datos_del_dependiente`.

## Orden y dependencias

`T1` (independiente) · `T2 → T3 → T4` (T4 lee componentes y novedades; migraciones de planilla en cadena) · `T5` tras T2–T4 · `T6` tras T1 · `T7` al final.

---

## Task 1: Vínculo usuario-persona confirmado (R11) — **SENSIBLE: usar el modelo más capaz para implementar y revisar**

**Files:**
- Modify: `backend/src/Gente360.Dominio/Seguridad/Usuario.cs` (`long? PersonaConfirmadaId`), `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (columna `persona_confirmada_id`)
- Create: migración `Inc332VinculoPersona` (Gente360DbContext)
- Modify: `backend/src/Gente360.Dominio/Seguridad/ICustodiaAccesos.cs`, `backend/src/Gente360.Infraestructura/Seguridad/CustodiaAccesos.cs`, `backend/src/Gente360.Api/Endpoints/AccesosReservadosEndpoints.cs`, `backend/src/Gente360.Api/Endpoints/UsuariosEndpoints.cs`
- Create: `backend/src/Gente360.Api/Seguridad/FiltroVinculoPersona.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/MiPlanillaEndpoints.cs` (grupo y `TitularAsync`)
- Modify: `backend/tests/Gente360.Pruebas/Planillas/InsumosTests.cs` (`Armar` confirma los vínculos)
- Test: `backend/tests/Gente360.Pruebas/Planillas/VinculoPersonaTests.cs`

**Port:** todo desde `9482c8e` (estado tras el fix `2c606aa`): `git show 9482c8e:backend/src/Gente360.Api/Seguridad/FiltroVinculoPersona.cs`, `git show 9482c8e:backend/src/Gente360.Infraestructura/Migraciones/20261229163649_Inc33VinculoPersona.cs` (solo el contenido de `Up`/`Down`), `git diff dabc3eb 2c606aa -- backend/src/Gente360.Api/Endpoints/UsuariosEndpoints.cs backend/src/Gente360.Api/Endpoints/AccesosReservadosEndpoints.cs backend/src/Gente360.Dominio/Seguridad/ backend/src/Gente360.Infraestructura/Seguridad/CustodiaAccesos.cs backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`, pruebas `git show 9482c8e:backend/tests/Gente360.Pruebas/Planillas/VinculoPersonaTests.cs`.

**Cambios para encajar en `main`:**
- El grupo de `main` es `/planillas/mi-planilla` (no `/mi-planilla`) y no tiene `/vinculo`: no se crea `GET /mi-planilla/vinculo` ni `MiPlanillaHelper`; las pruebas usan `GET /planillas/mi-planilla/`.
- `RequiereVinculoPersonaConfirmado()` se agrega al grupo después de `RequiereModulo`. Con `PersonaId` nulo **deja pasar** (así `TitularAsync` conserva la respuesta de `main`: 409 «Su usuario no está ligado a un funcionario.»); con `PersonaConfirmadaId != PersonaId` responde 403 `{ error = "vinculo_no_confirmado", mensaje = "Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos." }`.
- `TitularAsync` repite el chequeo (defensa en profundidad) con la misma respuesta 403.
- `UsuariosEndpoints`: aplicar los tres cambios del diff (asignar persona, reactivar, restablecer clave) sobre el archivo de `main`.

**Interfaces:**
- Produces: `Usuario.PersonaConfirmadaId`; `ICustodiaAccesos.VinculosPorConfirmarAsync(long inst, CancellationToken ct) -> Task<IReadOnlyList<VinculoPorConfirmar>>`; `ICustodiaAccesos.ConfirmarVinculoAsync(long inst, long custodioId, long usuarioId, bool verificado, CancellationToken ct) -> Task<ResultadoConfirmacion>`; `sealed record VinculoPorConfirmar(long UsuarioId, string Nombre, string Correo, long PersonaId, string Persona, bool ClaveTemporal)`; `GET /accesos-reservados/{recurso}/vinculos` y `POST /accesos-reservados/{recurso}/vinculos/{usuarioId:long}/confirmar` `{ verificado }` (solo `recurso = planilla`, si no 404; custodia apta; step-up `entidad = "vinculo_persona"`, `entidadId = usuarioId`); `RouteGroupBuilder RequiereVinculoPersonaConfirmado(this RouteGroupBuilder g)`.
- SQL (en `Up`): columna `persona_confirmada_id bigint NULL`; backfill `UPDATE usuario SET persona_confirmada_id = persona_id WHERE persona_id IS NOT NULL AND NOT debe_cambiar_clave`; `ck_usuario_persona_confirmada CHECK (persona_confirmada_id IS NULL OR persona_confirmada_id = persona_id)`; función `usuario_vinculo_sin_confirmar()` y trigger `trg_usuario_vinculo_sin_confirmar BEFORE INSERT OR UPDATE OF persona_id, debe_cambiar_clave, activo ON usuario`. `Down` quita trigger, función, CHECK y columna.

- [ ] **Step 1: Pruebas que fallan** (`VinculoPersonaTests`, portadas y ajustadas a la ruta de `main`):
  - `Vinculo_existente_queda_confirmado_por_la_migracion` (y `Vinculo_con_clave_temporal_no_se_confirma_en_la_migracion`)
  - `Religar_usuario_bloquea_mi_planilla_hasta_que_custodia_confirme` (`PUT /usuarios/{id}/persona` → `GET /planillas/mi-planilla/` 403 `vinculo_no_confirmado`; tras confirmar, 200)
  - `Restablecer_clave_por_admin_anula_la_confirmacion`, `Reactivar_anula_la_confirmacion`, `Cambiar_la_propia_clave_no_anula`
  - `Trigger_anula_la_confirmacion_por_sql_directo` (Review Focus 1) y `Usuario_nuevo_nace_sin_confirmar` (INSERT con `persona_confirmada_id` lleno queda nulo)
  - `Religar_y_desligar_suspenden_los_accesos_planilla`
  - `Custodia_no_confirma_su_propio_vinculo`, `Confirmar_sin_reautenticacion_no_aplica`, `Usuario_con_clave_temporal_no_se_confirma`
  - `Sin_persona_conserva_el_409_de_main` y `Custodia_no_ve_vinculos_de_otra_institucion`
- [ ] **Step 2: Ejecutar; fallan.** `dotnet test tests/Gente360.Pruebas --filter "FullyQualifiedName~VinculoPersonaTests" -- xUnit.MaxParallelThreads=2` → no compila.
- [ ] **Step 3: Implementar** (columna, migración, custodia, endpoints, filtro, `TitularAsync`). Bitácora `usuario_persona_vinculo_confirmado` (entidad `usuario`, id).
- [ ] **Step 4: Ajustar `InsumosTests.Armar`:** tras crear a `titular`, `otra` y `revisa` (todos ligados), confirmar su vínculo con `UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = ANY(@ids)` (no dispara el trigger porque no toca sus columnas).
- [ ] **Step 5: Ejecutar `VinculoPersonaTests`, `InsumosTests` y `CustodiaAccesosTests`; pasan.**
- [ ] **Step 6: Commit** `feat(seguridad): mi planilla exige el vinculo usuario-persona confirmado por una custodia (Inc332VinculoPersona)`

---

## Task 2: Pluses reconocidos a la persona (`componente_persona`) — recomendado: modelo más capaz (toca la resolución de `main`)

**Files:**
- Modify: `backend/src/Gente360.Dominio/Planillas/Insumos/InsumoPropuesto.cs` (clase `ComponentePersona`; método `bool RigeEn(DateOnly fecha)` en `InsumoPropuesto`, que `PlanillasInsumosComun.Rige` pasa a usar)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs` (`DbSet<ComponentePersona> ComponentesPersona`, mapeo con `Insumo(e, "componente_persona")`)
- Create: migración `Inc332ComponentePersona` (PlanillasDbContext)
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasComponentesEndpoints.cs`, `backend/src/Gente360.Api/Endpoints/ReglaSalarioGlobal.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasPersonasEndpoints.cs` (`Resolucion<ComponentePersona>`, `ResolverAsync`, `PorRevisarAsync`), `PlanillasEndpoints.cs` (`g.MapPlanillasComponentes();`), `PlanillasInsumosComun.cs` (`ComponenteDto`, `Mapear`)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs` (`["planilla_componente_propuesta"] = ["planilla_insumo_por_revisar"]`; el texto de `planilla_insumo_por_revisar` pasa a «…de esquema salarial, plus reconocido, cuenta o cr\u00e9dito fiscal…»)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/ComponentePersonaTests.cs`

**Port:** `git show 9482c8e:backend/src/Gente360.Api/Endpoints/PlanillasComponentesEndpoints.cs` (lógica de `ChocaConGlobalAsync`, `HayComponentesExcluidosAsync`, `Excluido`, `TryDecimal2`, validaciones de plus), SQL de `git show 9482c8e:backend/src/Gente360.Infraestructura/Migraciones/Planillas/20261229023905_Inc33ComponentePersona.cs`, pruebas `git show 9482c8e:backend/tests/Gente360.Pruebas/Planillas/ComponentePersonaTests.cs`, siembra de NoFuga `git show 9482c8e:backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`.

**Cambios para encajar en `main`:**
- `ComponentePersona : InsumoPropuesto` con `long PlusId`, `decimal Cantidad` (`numeric(9,2)`), `decimal? Monto` (`numeric(18,2)`, null = lo calcula la estructura del Inc 34). Sin `DocumentoId` (en `main` el respaldo es texto, ≤ 300) y con `MotivoRechazo`.
- Proponer, listar y cerrar viven en `PlanillasComponentesEndpoints`; aprobar y rechazar van por la bandeja de `main`: `Resolucion<ComponentePersona>(revisar, "componente", "componente_persona")` → `POST /planillas/revision/componente/{id}/aprobar` `{ propuestoEn }` y `/rechazar` `{ propuestoEn, motivo }`.
- En `ResolverAsync`: cerrar «la abierta» solo si `x is PerfilPago or CuentaPago` (hoy `x is not CreditoFiscal`). Antes de aprobar un `ComponentePersona`: plus activo con `ConceptoId` (si no, 409 `{ codigo = "plus_sin_concepto" }`) y `ReglaSalarioGlobal.ChocaConGlobalAsync` (409 `componente_excluido_global`). Antes de aprobar un `PerfilPago` `Global`: `ReglaSalarioGlobal.HayComponentesExcluidosAsync` (409 `componentes_excluidos`). Ruling T3 (ver arriba).
- `PorRevisarAsync` agrega filas `tipo = "componente"` con detalle `"Plus {codigo}: {cantidad}"` (más el monto si lo hay, con `cifras` de texto) y el mismo `Impedimento`.

**Interfaces:**
- Produces: `class ComponentePersona : InsumoPropuesto { long PlusId; decimal Cantidad; decimal? Monto; }`; `record ComponenteDto(long Id, long PlusId, string CodigoPlus, string TipoPlus, string Cantidad, string? Monto, string Respaldo, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo)`; `static class ReglaSalarioGlobal { static Task<bool> ChocaConGlobalAsync(PlanillasDbContext db, long inst, long personaId, long conceptoId, DateOnly desde, DateOnly? hasta, CancellationToken ct); static Task<bool> HayComponentesExcluidosAsync(PlanillasDbContext db, long inst, long personaId, DateOnly desde, CancellationToken ct); }`.
- Rutas: `GET /planillas/personas/{personaId:long}/componentes` (ver); `POST /planillas/personas/{personaId:long}/componentes` `{ plusId, cantidad, monto?, respaldo, vigenteDesde }` (calcular; montos y cantidades como texto con punto); `POST /planillas/componentes/{id:long}/cerrar` `{ hasta }` (calcular; solo aprobado con vigencia abierta, si no 409 `componente_no_cerrable`).
- SQL: mismo bloque de `main` para insumos (FK institución y persona, `ck_componente_persona_estado|vigencia|respaldo|dos_personas|resolucion|motivo`, triggers `proteger_aprobado`, `proteger_parametro_rechazado`, `impedir_resolver_propio`) + `fk_componente_persona_plus FOREIGN KEY (plus_id, institucion_id) REFERENCES planilla.plus_salarial (id, institucion_id)`, `CHECK (cantidad > 0)`, `CHECK (monto IS NULL OR monto >= 0)`, `ex_componente_persona_sin_solape EXCLUDE USING gist (institucion_id WITH =, persona_id WITH =, plus_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado')`, índice único parcial `(institucion_id, persona_id, plus_id) WHERE estado = 'Propuesto'`; RLS + GRANT sin DELETE. `Down`: `DropTable`.

- [ ] **Step 1: Pruebas que fallan** (`ComponentePersonaTests`, armado como `InsumosTests`):
  - `Reconocer_plus_crea_propuesta_y_otra_persona_la_aprueba_desde_por_revisar`
  - `Plus_inactivo_o_sin_concepto_da_409_plus_sin_concepto`; `Plus_de_tipo_puntos_no_se_reconoce_a_la_persona` (400 `plus_puntos_desde_carrera`)
  - `Con_perfil_global_un_plus_excluido_da_409`; `Aprobar_perfil_global_con_componentes_excluidos_vigentes_da_409`
  - `Orden_inverso_perfil_global_aprobado_despues_bloquea_aprobar_el_componente` (componente propuesto desde 2027-01-01 → perfil Global aprobado desde 2027-03-01 → aprobar componente = 409; Review Focus 2)
  - `Aprobar_componente_no_cierra_otros_componentes_ni_el_perfil` (Review Focus 3)
  - `Dos_componentes_aprobados_del_mismo_plus_no_se_traslapan` (409)
  - `Nadie_resuelve_su_propio_plus_tampoco_en_la_bd` (API 403; SQL directo `23514`)
  - `Cerrar_fija_vigente_hasta_y_no_borra`; `Bitacora_de_componentes_no_lleva_cantidad_ni_monto`
  - `Componente_de_otra_institucion_da_404` y `Admin_sin_permiso_reservado_recibe_403`
- [ ] **Step 2: Ejecutar; fallan.** `--filter "FullyQualifiedName~ComponentePersonaTests"`.
- [ ] **Step 3: Implementar** entidad, mapeo, migración, endpoints, cambios en `ResolverAsync`/`PorRevisarAsync`/`GeneradorEventos`. Bitácora con `RegistrarAsync`: `planilla_componente_propuesta`, `planilla_componente_aprobada|rechazada` (ya sale de `ResolverAsync`), `planilla_componente_cerrada`. Sembrar `componente_persona` en NoFuga para ambas instituciones (con su `plus_salarial` previo).
- [ ] **Step 4: Ejecutar `ComponentePersonaTests`, `InsumosTests` y `NoFugaTests`; pasan.**
- [ ] **Step 5: Commit** `feat(planillas): pluses reconocidos a la persona con doble aprobacion y regla del salario global (Inc332ComponentePersona)`

---

## Task 3: Novedades de planilla desde Gente 360 (HU-PLA-07, 09)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Novedades/NovedadPlanilla.cs`, `OrigenNovedad.cs`, `TipoNovedadPlanilla.cs`, `EstadoNovedad.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/SincronizadorNovedadesPlanilla.cs`
- Modify: `PlanillasDbContext.cs` (`DbSet<NovedadPlanilla> Novedades`); Create: migración `Inc332Novedad`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasNovedadesEndpoints.cs`; Modify: `PlanillasEndpoints.cs`, `Program.cs` (scoped), `backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs`
- Modify: `NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/SincronizadorNovedadesTests.cs`, `NovedadesTests.cs`

**Port:** los cuatro archivos de dominio, `SincronizadorNovedadesPlanilla.cs` y `PlanillasNovedadesEndpoints.cs` con `git show 9482c8e:<ruta>`; mapeo `git diff 0abdeef d38a37b -- backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs`; SQL (bloques `migrationBuilder.Sql`, líneas ~70–140) de `git show 9482c8e:backend/src/Gente360.Infraestructura/Migraciones/Planillas/20261229035755_Inc33Novedad.cs`; paso del worker `git diff 0abdeef d38a37b -- backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs`; registro `git diff 0abdeef d38a37b -- backend/src/Gente360.Api/Program.cs`; pruebas `git show 9482c8e:backend/tests/Gente360.Pruebas/Planillas/{SincronizadorNovedadesTests,NovedadesTests}.cs`.

**Cambios para encajar en `main`:**
- Las novedades sincronizadas (nombramiento → `Ingreso`/`Movimiento`, cese → `Cese`, `novedad_carrera` → `CarreraAlta|Baja|Cambio`) entran `Recibida`, son de solo lectura y no cambian `novedad_carrera.estado_entrega`. Las manuales (`PagoManual`, concepto con `admite_plus` = General y Pago, por lo que `SalarioBase`/`SalarioGlobal`/carrera quedan fuera por la FK) se registran con `calcular` y se resuelven con `revisar` en la pantalla de novedades (no en la bandeja «Por revisar»; ver preguntas).
- Agregar a la migración `CREATE TRIGGER tr_novedad_planilla_propio BEFORE INSERT OR UPDATE ON planilla.novedad_planilla FOR EACH ROW EXECUTE FUNCTION planilla.impedir_resolver_propio();` y, en la API, 403 si `novedad.PersonaId == actor.PersonaId` al aprobar o rechazar.
- Los errores de conflicto usan `PlanillasInsumosComun.EsConflicto` y respuestas `{ codigo, mensaje }`.
- Rulings T4 (arriba), incluido el trigger `planilla.proteger_novedad()` con `Error → Recibida|Error` que admite cambiar `tipo` y `fecha_rige`.

**Interfaces:**
- Produces (iguales a la rama vieja): `NovedadPlanilla`, enums `OrigenNovedad { Nombramiento, Cese, Carrera, Manual }`, `TipoNovedadPlanilla { Ingreso, Movimiento, Cese, CarreraAlta, CarreraBaja, CarreraCambio, PagoManual }`, `EstadoNovedad { Recibida, Sustituida, Error, Propuesta, Aprobada, Rechazada, Anulada }`; `SincronizadorNovedadesPlanilla.SincronizarAsync(long inst, CancellationToken ct) -> Task<ResultadoSincronizacion>`; `record ResultadoSincronizacion(int Nuevas, int Versionadas, int SinCambio, int ConError)`; `record NovedadDto(...)` como en `9482c8e`.
- Rutas: `GET /planillas/novedades?desde&hasta&personaId&estado` (ver); `POST /planillas/novedades/sincronizar` y `POST /planillas/novedades` (calcular); `POST /planillas/novedades/{id:long}/aprobar|rechazar` (revisar); `POST /planillas/novedades/{id:long}/anular` (calcular).
- Worker: `SincronizarNovedadesPlanillaAsync(scope, inst, ct)` en su propio try/catch, solo con planillas activo, tras `FijarTenant`.

- [ ] **Step 1: Pruebas de sincronización que fallan:** `Primer_nombramiento_llega_como_ingreso_y_el_segundo_como_movimiento`, `Cese_llega_con_su_fecha_de_rige`, `Novedad_de_carrera_llega_sin_cambiar_su_estado_de_entrega`, `Sincronizar_dos_veces_no_duplica`, `Nombramiento_corregido_crea_version_2`, `Fila_con_error_se_reintenta`, `Solo_sincroniza_la_institucion_indicada`.
- [ ] **Step 2: Pruebas de API que fallan:** `Novedad_manual_exige_concepto_de_pago_y_monto_o_cantidad`, `Novedad_manual_con_concepto_de_carrera_o_salario_base_la_rechaza_la_bd` (API 400; SQL `23503`), `Quien_registra_no_aprueba`, `Nadie_aprueba_una_novedad_sobre_si_mismo` (API 403; SQL `23514`), `Novedad_recibida_no_se_edita_ni_se_anula`, `Anular_conserva_la_fila_con_anulada_en`, `Sincronizar_exige_calcular_y_listar_solo_ver`, `Otra_institucion_no_ve_novedades`, `Admin_sin_permiso_reservado_recibe_403`.
- [ ] **Step 3: Ejecutar; fallan.** `--filter "FullyQualifiedName~Novedades"`.
- [ ] **Step 4: Implementar.** Bitácora `novedades_sincronizadas` (conteos) y `novedad_registrada|aprobada|rechazada|anulada` (id, persona, código del concepto; nunca monto). Sembrar `novedad_planilla` en NoFuga (una sincronizada `Recibida` por institución).
- [ ] **Step 5: Ejecutar ambas clases y `NoFugaTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): novedades de Gente 360 y carrera sin duplicar, y novedades manuales con doble aprobacion (Inc332Novedad)`

---

## Task 4: Reporte de datos faltantes y aviso de corte

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Insumos/IFuenteInsumos.cs`, `IEscalaSalarial.cs`, `IReporteDatosFaltantes.cs`, `DatoFaltante.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/FuenteInsumosGente360.cs`, `EscalaSalarialSinAprobar.cs`, `ReporteDatosFaltantes.cs`, `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorCortePlanillas.cs`
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasDatosFaltantesEndpoints.cs`
- Modify: `PlanillasEndpoints.cs`, `Program.cs`, `NotificacionesWorker.cs`, `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs`, `backend/tests/Gente360.Pruebas/Unidad/CatalogoTiposNotificacionTests.cs` (46 → 47)
- Test: `backend/tests/Gente360.Pruebas/Planillas/DatosFaltantesTests.cs`, `SemillaInsumos.cs`, `backend/tests/Gente360.Pruebas/Notificaciones/GeneradorCortePlanillasTests.cs`

**Port:** interfaces, `DatoFaltante`, `FuenteInsumosGente360`, `EscalaSalarialSinAprobar` tal cual de `9482c8e`; `ReporteDatosFaltantes.cs`, `GeneradorCortePlanillas.cs`, `SemillaInsumos.cs`, `DatosFaltantesTests.cs`, `GeneradorCortePlanillasTests.cs` de `9482c8e` **reescritos** a las tablas de `main`; solo la ruta `/planillas/datos-faltantes` de `git show 9482c8e:backend/src/Gente360.Api/Endpoints/PlanillasInsumosEndpoints.cs` (no las de personas); entrada `planilla_corte_proximo` de `git show 9482c8e:backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs`; registros DI y paso del worker de `git diff 87a637c d857ffa -- backend/src/Gente360.Api/Program.cs backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs`.

**Cambios para encajar en `main`:** `db.Periodos` usa `Desde <= fecha <= Hasta` (sin `RetiradoEn`) y `CorteNovedades`; perfil, cuenta, crédito y componente se leen de `PerfilesPago`, `CuentasPago`, `CreditosFiscales`, `ComponentesPersona` con `RigeEn(fecha)`; `SemillaInsumos` inserta filas con las columnas de `main` (`cuenta_pago.iban_cifrado` cifrado con `IProtectorCuentas` y `ultimos4`; `credito_fiscal.dependiente_identificacion`; `periodo_pago.anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago, creado_por, creado_en`).

**Códigos del reporte** (mensaje sin montos ni datos del dependiente; `Referencia` = id o código):

| Código | Severidad | Condición en el modelo de `main` |
| --- | --- | --- |
| `sin_calendario` | Bloquea | Ningún `periodo_pago` con `desde <= fecha <= hasta` |
| `nombramiento_sin_plaza` | Bloquea | `PlazaId` nulo |
| `plaza_sin_categoria` | Bloquea | Plaza sin `CategoriaSalarialId` |
| `escala_sin_monto` | Alerta | `IEscalaSalarial` devuelve null (siempre hasta el Inc 32) |
| `diferencia_plaza_escala` | Alerta | Monto de la plaza ≠ escala; «se usará la escala» |
| `plaza_sin_historial` | Alerta | Monto tomado de `Plaza.MontoBase` |
| `jornada_sin_catalogo` | Bloquea | `Nombramiento.JornadaId` nulo |
| `sin_perfil_pago` | Bloquea | Ningún `perfil_pago` aprobado que rija en la fecha |
| `perfil_distinto_de_categoria` | Alerta | Esquema ≠ sugerido por la categoría (`Global`↔`Global`, `BaseMasPluses`↔`Compuesto`, como `EsquemaSugerido` de `main`) |
| `componente_concepto_no_vigente` | Bloquea | Componente que rige cuyo plus no tiene concepto con versión aprobada vigente |
| `componente_excluido_global` | Bloquea | Perfil `Global` con componente cuyo concepto no lo permite |
| `carrera_con_global` | Alerta | Perfil `Global` y novedad de carrera `Recibida` vigente |
| `sin_cuenta` | Bloquea | Ninguna `cuenta_pago` aprobada que rija en la fecha |
| `cuenta_por_revisar` | Alerta | Cuenta `Propuesto` |
| `credito_por_validar` | Alerta | **Nuevo:** crédito `Propuesto` (lo valida la responsable) |
| `credito_duplicado` | Alerta | Misma `dependiente_identificacion` con crédito aprobado que rige en dos personas |
| `credito_dependiente_sin_registro` | Alerta | **Nuevo:** crédito que rige sin dependiente activo con esa identificación; no se cierra nada |
| `novedad_sin_aprobar` | Alerta | Novedad manual `Propuesta` con rige ≤ fecha |
| `novedad_con_error` | Bloquea | Novedad `Error` de la persona |

**Interfaces:**
- Produces: `interface IReporteDatosFaltantes { Task<IReadOnlyList<DatoFaltante>> GenerarAsync(long inst, DateOnly fecha, CancellationToken ct); }` (el Inc 35 lo reutiliza); `IFuenteInsumos`, `IEscalaSalarial`, `MontoEscala`, `DatoFaltante`, `SeveridadDato` con las firmas de `9482c8e`; `GET /planillas/datos-faltantes?fecha=&periodoId=` (ver; `periodoId` usa su `CorteNovedades`); `GeneradorCortePlanillas.GenerarAsync(long inst, CancellationToken ct) -> Task<int>`; tipo `planilla_corte_proximo` (Aviso, solo correo, a `RolConPermiso("planilla","calcular")` y `("planilla","revisar")`).
- Corte: avisa cuando `hoy == CorteNovedades - 2 días` y el periodo está `Abierto`, solo si hay pendientes (novedades `Propuesta` o `Error` con rige ≤ `Hasta`, más perfiles, componentes, cuentas y créditos `Propuesto`); cuerpo con conteos y fechas, sin montos ni la palabra «pagar»; `ClaveDedup = plcorte:{periodoId}:{uid}`.

- [ ] **Step 1: Pruebas que fallan** (`DatosFaltantesTests`): `Persona_completa_no_tiene_bloqueos` (solo `escala_sin_monto`), `Escala_inexistente_se_informa_sin_comparar`, `Con_escala_distinta_se_informa_y_no_bloquea` (doble de `IEscalaSalarial`), `Monto_de_la_plaza_sale_del_ultimo_movimiento_a_la_fecha`, `Cada_codigo_bloqueante_aparece_cuando_falta_su_dato` (Theory sobre los 9 `Bloquea`), `Credito_duplicado_marca_a_ambas_personas`, `Credito_sin_dependiente_activo_solo_alerta`, `Reporte_no_incluye_montos_ni_datos_del_dependiente` (Review Focus 5), `Otra_institucion_y_admin_sin_permiso_no_ven_el_reporte`.
- [ ] **Step 2: Pruebas que fallan** (`GeneradorCortePlanillasTests`, reloj fijo `IReloj`): `Avisa_dos_dias_antes_del_corte_solo_si_hay_pendientes`, `No_avisa_dos_veces_el_mismo_periodo`, `Sin_planillas_activo_no_avisa`, `Aviso_no_dice_pagar`.
- [ ] **Step 3: Ejecutar; fallan.**
- [ ] **Step 4: Implementar.** Registrar `IFuenteInsumos`, `IEscalaSalarial` (`EscalaSalarialSinAprobar`, comentario «el Inc 32 reemplaza este registro»), `IReporteDatosFaltantes`, `GeneradorCortePlanillas`; paso diario `GenerarCortePlanillasAsync` con su try/catch.
- [ ] **Step 5: Ejecutar ambas clases y `CatalogoTiposNotificacionTests`; pasan.**
- [ ] **Step 6: Commit** `feat(planillas): reporte de datos faltantes reutilizable por el motor y aviso dos dias antes del corte`

---

## Task 5: Pantallas de analista (novedades, datos faltantes, pluses)

**Files:**
- Modify: `frontend/src/app/core/api/planillas.api.ts` (novedades, sincronizar, registrar/aprobar/rechazar/anular novedad, datos faltantes, componentes listar/proponer/cerrar; tipo `PorRevisar.tipo` admite `'componente'`)
- Create: `frontend/src/app/features/planillas/novedades.ts|html|spec.ts`, `datos-faltantes.ts|html|spec.ts`
- Modify: `features/planillas/personas.ts|html` (sección «Pluses reconocidos» en el detalle), `revision.ts` (etiqueta `'componente'` → «Plus reconocido»), `planillas.ts` (menú), `app.routes.ts`, `insumos.spec.ts`

**Port:** `git show 9482c8e:frontend/src/app/features/planillas/{novedades,datos-faltantes}.{ts,html,spec.ts}`; bloque de componentes de `git show 9482c8e:frontend/src/app/features/planillas/persona-detalle.html` y su lógica en `persona-detalle.ts`; métodos de `git diff dabc3eb 9482c8e -- frontend/src/app/core/api/planillas.api.ts` que correspondan a novedades, datos faltantes y componentes. Ajustar a `main`: aprobar/rechazar componentes llama a la revisión de `main` (`/planillas/revision/componente/{id}/...` con `propuestoEn`), los componentes se cargan aparte al abrir el detalle de `personas.ts`, y los estados usan `Propuesto|Aprobado|Rechazado`.

| Ruta | Guard | Contenido |
| --- | --- | --- |
| `/planillas/novedades` | `moduloGuard('planillas')` + `planilla.ver` | Filtros; sincronizar y registrar con `calcular`; aprobar/rechazar con `revisar`; las recibidas no ofrecen acciones |
| `/planillas/datos-faltantes` | + `planilla.ver` | Primero los `Bloquea`; enlace a la persona |
| `/planillas/personas` (detalle) | sin cambio | Pluses reconocidos; proponer y cerrar con `calcular` |

- [ ] **Step 1: Specs que fallan:** `novedades.spec.ts` (una `Recibida` no ofrece anular; registrar sin monto ni cantidad no envía), `datos-faltantes.spec.ts` (muestra primero los `Bloquea`), en `insumos.spec.ts`: `personas_lista_los_pluses_y_propone_uno` y `revision_de_componente_se_aprueba_directo`; ninguna pantalla contiene «Pagar».
- [ ] **Step 2: Ejecutar;** `npx ng test --watch=false --include src/app/features/planillas/<archivo>.spec.ts` → fallan.
- [ ] **Step 3: Implementar.** Montos con `cifras.ts`; estados con texto; `aria-describedby` en cada campo.
- [ ] **Step 4: Ejecutar los specs y `npx ng build`;** pasan y respetan el presupuesto.
- [ ] **Step 5: Commit** `feat(planillas): pantallas de novedades, datos faltantes y pluses reconocidos`

---

## Task 6: Vínculos por confirmar y estado de Mi planilla

**Files:**
- Modify: `frontend/src/app/core/api/accesos-reservados.api.ts`, `features/planillas/accesos.ts|html|spec.ts`, `features/planillas/mi-planilla.ts|html`, `insumos.spec.ts`

**Port:** `git diff dabc3eb 9482c8e -- frontend/src/app/core/api/accesos-reservados.api.ts frontend/src/app/features/planillas/accesos.ts frontend/src/app/features/planillas/accesos.html frontend/src/app/features/planillas/accesos.spec.ts` (sección «Vínculos por confirmar» con `StepUpService`); manejo del 403 de `git show 9482c8e:frontend/src/app/features/mi-planilla/mi-planilla.ts` llevado al `features/planillas/mi-planilla.ts` de `main`.

**Interfaces:** Consume `GET /accesos-reservados/planilla/vinculos` y `POST .../vinculos/{usuarioId}/confirmar` (Task 1). En `mi-planilla.ts`, signal `sinConfirmar` que se activa con 403 y `error.error === 'vinculo_no_confirmado'`.

- [ ] **Step 1: Specs que fallan:** `accesos.spec.ts`: un vínculo con clave temporal no se puede confirmar y confirmar usa `stepUp.post`; `insumos.spec.ts`: `mi_planilla_sin_vinculo_confirmado_explica_y_oculta_formularios` (muestra «Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos.» y no muestra los formularios de cuenta ni de crédito).
- [ ] **Step 2: Ejecutar; fallan.**
- [ ] **Step 3: Implementar.**
- [ ] **Step 4: Ejecutar los specs y `npx ng build`; pasan.**
- [ ] **Step 5: Commit** `feat(planillas): confirmar vinculos usuario-persona y aviso en mi planilla cuando falta`

---

## Task 7: Verificación, despliegue y PR

**Files:**
- Create: `docs/despliegue-inc33-2.md`
- Modify: `docs/despliegue-inc33.md` (§5: el aviso previo al corte se entrega en la 33.2, con enlace)

- [ ] **Step 1: Batería completa** (coordinar con otras sesiones que estén corriendo suites): desde `backend`, `dotnet test tests/Gente360.Pruebas -- xUnit.MaxParallelThreads=2`; desde `frontend`, `npx ng test --watch=false` y `npx ng build`. Los rojos conocidos y ajenos (TOTP/MFA flaky) se corren aislados y se anotan.
- [ ] **Step 2: `docs/despliegue-inc33-2.md`**, mismo formato que `despliegue-inc33.md`: (1) respaldo de BD; (2) migraciones en orden: `Gente360DbContext` → `Inc332VinculoPersona`; `PlanillasDbContext` → `Inc332ComponentePersona`, `Inc332Novedad` (comando del paso 2 de `despliegue-inc28.md`), con tabla de reglas en BD; (3) permisos: ninguno nuevo; tabla de pantallas (Novedades y Datos faltantes `planilla.ver`, acciones `calcular`/`revisar`; Vínculos en Accesos, solo custodia); (4) puesta en marcha: los vínculos existentes quedan confirmados salvo con clave temporal; en una BD demo nueva la custodia debe confirmarlos; primera sincronización con «Sincronizar»; (5) límites: crédito sin dependiente solo se informa, novedades manuales fuera de «Por revisar», `Ingreso`/`Movimiento` fuera de la huella, riesgo residual del segundo usuario; reversión por `Down`.
- [ ] **Step 3: Migraciones sobre copia de QA** (`gente360-pg-qa` :5433): aplicar ambos contextos, verificar RLS, política `aislamiento_institucion` y GRANT sin DELETE en las dos tablas nuevas, y probar `Down` de cada migración nueva.
- [ ] **Step 4: Revisión de seguridad** de las Tasks 1 y 2 por un agente que no las programó, con el Review Focus como lista.
- [ ] **Step 5: Commit** `docs(planillas): despliegue del Inc 33.2`, push de `feat/planillas-inc33-2` y PR hacia `main` (cuerpo con resumen, migraciones, pruebas y lo excluido). Claude no mergea.

---

## Preguntas abiertas para el usuario

1. **Frecuencia del IFAM:** usted decidió «configurable, sin definir para el IFAM»; `despliegue-inc33.md` dice «Para el IFAM: mensual con adelanto». Solo cambia la redacción del documento. ¿Se deja o se corrige?
2. **Novedades manuales:** se portan de la T4 (doble aprobación en la pantalla de novedades). ¿Las quiere también en la bandeja «Por revisar» de `main`, o fuera de la 33.2?
3. **Crédito con dependiente dado de baja:** aquí solo se informa (`credito_dependiente_sin_registro`). ¿Lo confirma mientras no se defina la norma?
4. **Riesgo residual T6** (segundo usuario sin persona con `planilla.revisar`): ¿se acepta y se documenta, o se abre un incremento con la regla de unicidad usuario-persona?
