# Inc 32 — Escala salarial — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Escalas salariales numeradas, versionadas y aprobadas por otra persona, que alimentan `IEscalaSalarial` y se copian al catálogo de categorías al llegar su fecha de aplicación.

**Architecture:** Dos tablas nuevas en el esquema `planilla` (`escala_salarial` + `escala_salarial_linea`) con doble control (arma `planilla.configurar`, resuelve otra persona con `planilla.revisar` + step-up), triggers de inmutabilidad y RLS. Un servicio arma escalas, otro lee el monto vigente (`EscalaSalarialAprobada`) y otro copia la escala vigente a `categoria_salarial` (al aprobar y en el worker diario). Pantallas Angular en `features/planillas`.

**Tech Stack:** .NET 10 Minimal API, EF Core + Npgsql (PostgreSQL, RLS), xUnit + Testcontainers, Angular 22 (signals, standalone, Vitest).

**Spec:** `docs/superpowers/specs/2026-12-29-escala-salarial-inc32-design.md` (aprobado). Manda sobre él `docs/superpowers/specs/2026-12-28-unificacion-nomina-planillas-design.md`.

## Global Constraints

- Strings C# y plantillas Angular **sin tildes ni ñ directas**: usar escapes (`\u00f3`, `\u00f1`). En `.md` sí van tildes.
- Angular: `@if`/`@for`, signals, nunca `[(ngModel)]`; `ChangeDetectionStrategy.OnPush`, plantilla `.html` aparte, `*.spec.ts` al lado.
- Tablas de `planilla`: RLS `aislamiento_institucion` + `GRANT SELECT, INSERT, UPDATE ... TO gente360_app` (**nunca DELETE**), copiando el bloque de `Migraciones/Planillas/20261226*_Inc28Conceptos.cs:148-153`. Toda tabla nueva se declara en `NoFugaTests.TablasSinSembrar` si la siembra no la puebla.
- Bitácora vía `IBitacoraServicio.Registrar(accion, entidad, entidadId, valorAnterior, ct)` **después del commit**, con JSON de ids/códigos/números y **nunca montos** (convención de planillas). Cada acción es un literal completo en el código (lo exige `GeneradorVocabularioTests`).
- Errores de negocio: 409 `{ codigo, mensaje }`; misma persona: 403 `{ codigo: "misma_persona", mensaje }`; validación de campos: `Results.ValidationProblem`.
- Redondeo de montos: 2 decimales, `MidpointRounding.AwayFromZero`. Columnas de monto `numeric(14,2)`.
- "Hoy" = `IReloj.HoyCR()` (o el `hoy` que recibe el worker).
- Ninguna pantalla ofrece pagar. No se generan acciones de personal (Inc 35).
- Pruebas backend: `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~<Clase>" -- xUnit.MaxParallelThreads=2`.

## Review Focus

1. Aprobar dos veces a la vez, o aprobar una escala cuya fecha quedó igual o anterior a otra aprobada: una sola gana; la otra recibe 409 (`fecha_no_posterior`), nunca dos montos para la misma fecha. → Task 2 (índice) + Task 5 (prueba de aprobación con fecha alcanzada).
2. Quien armó o envió intenta aprobar desde otra sesión, o por SQL directo: 403 en la API y CHECK en BD. → Task 2 + Task 5.
3. Categoría marcada `Global` sin `monto_global`, o categoría sin `SalarioBase` en la escala inicial: enviar responde `linea_sin_monto` con los códigos; nunca se aprueba una línea sin monto. → Task 5.
4. Escala aprobada con fecha futura: el catálogo NO cambia hoy; cambia el día en que el worker corre con `hoy >= fecha_aplicacion`, y correrlo dos veces no duplica bitácora. → Task 4.
5. Institución sin ninguna escala aprobada (producción hoy): el catálogo sigue editable y el importador sigue escribiendo montos; `IEscalaSalarial` devuelve null. → Task 1 + Task 4.

## Decisiones del plan sobre el spec

- **Bitácora sin montos (conflicto spec §5.2 regla 15 vs convención):** `categoria_salarial_monto_por_escala` registra `{ categoriaId, codigo, escalaId, numero }`, sin monto anterior ni nuevo. Los montos ya quedan en la línea de la escala (`monto_*_anterior` y `monto_*`), que es la historia.
- **Bloqueo de montos en el catálogo (regla 16) solo cuando la institución tiene al menos una escala `Aprobada`.** Sin escala aprobada todo sigue como hoy (lo que se prometió al usuario), y así la escala inicial puede partir de montos cargados a mano.
- **Ver escalas:** `planilla.configurar` o `planilla.revisar` (spec §5.5).

---

### Task 1: Categoría profesional y montos protegidos del catálogo

**Files:**
- Modify: `backend/src/Gente360.Dominio/Catalogos/CategoriaSalarial.cs` (agregar `public bool Profesional { get; set; }`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs:2217-2236` (`e.Property(x => x.Profesional).HasColumnName("profesional").HasDefaultValue(false)`)
- Create: migración del contexto principal `Inc32CategoriaProfesional` (`dotnet ef migrations add Inc32CategoriaProfesional --context Gente360DbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --output-dir Migraciones`)
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/IEscalasAprobadas.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/Escala/SinEscalasAprobadas.cs` (provisional; Task 4 lo borra)
- Modify: `backend/src/Gente360.Api/Endpoints/ClasificacionEndpoints.cs` (records `CategoriaAlta`/`CategoriaDto` líneas 24-27, `Aplicar` línea 307, PUT línea 277)
- Modify: `backend/src/Gente360.Infraestructura/Clasificacion/ImportadorRelacionPuestos.cs:84-97`
- Test: `backend/tests/Gente360.Pruebas/Integracion/ClasificacionEndpointsTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/ImportadorRelacionPuestosTests.cs`

**Interfaces:**
- Produces: `CategoriaSalarial.Profesional` (bool); `public interface IEscalasAprobadas { Task<bool> HayAlgunaAsync(long inst, CancellationToken ct); }` — true si la institución tiene alguna escala `Aprobada`. Como la tabla nace en Task 2, aquí se registra la implementación provisional `SinEscalasAprobadas` (siempre false); Task 4 la reemplaza por la real.

- [ ] **Step 1: Pruebas que fallan** en `ClasificacionEndpointsTests`:
  - `Categoria_guarda_y_devuelve_profesional`: POST con `profesional = true` → GET devuelve `profesional == true`; PUT con `profesional = false` lo cambia.
  - `Sin_escala_aprobada_los_montos_se_editan_como_hoy`: PUT con `salarioBase` distinto → 200 y el monto cambia.
  - `Con_escala_aprobada_editar_montos_responde_monto_por_escala`: registrar en la fábrica un `IEscalasAprobadas` falso que devuelve true; PUT con `salarioBase` distinto al actual → 409 con `codigo == "monto_por_escala"`; PUT con el mismo monto y otro `nivelSalarial` → 200. Alta (POST) con montos → 201 aunque haya escala aprobada.
  En `ImportadorRelacionPuestosTests`:
  - `Con_escala_aprobada_el_importador_no_escribe_salario_base`: categoría existente con `SalarioBase = 500000`, archivo con `salario_base = 600000`, `IEscalasAprobadas` falso = true → tras importar sigue en 500000. Sin escala aprobada → queda 600000 (comportamiento actual).
- [ ] **Step 2: Correr y ver que fallan.** `--filter "FullyQualifiedName~ClasificacionEndpointsTests|FullyQualifiedName~ImportadorRelacionPuestosTests"` → FAIL (no existe `profesional` / no hay bloqueo).
- [ ] **Step 3: Implementar.** Columna + migración (verificar que el `Up` solo agrega la columna con default `false`). `Profesional` en `CategoriaAlta` (opcional, default false), `CategoriaDto` y `Aplicar`. En el PUT, antes de `Aplicar`: si `await escalas.HayAlgunaAsync(inst, ct)` y (`a.SalarioBase != x.SalarioBase` o `a.MontoGlobal != x.MontoGlobal`) → 409 `{ codigo = "monto_por_escala", mensaje = "Los montos de la categor\u00eda los fija la escala salarial aprobada." }`. En el importador, si hay escala aprobada no asignar `cat.SalarioBase` (crear categorías nuevas sí con el monto, como alta). `IEscalasAprobadas` + `SinEscalasAprobadas` registrado scoped en `Program.cs` junto a la línea 138.
- [ ] **Step 4: Correr y ver que pasan** (mismo filtro) → PASS, más `ClasificacionEsquemaTests` y `PlazaClasificadaTests` sin regresiones.
- [ ] **Step 5: Commit** `feat(clasificacion): categoria profesional y montos protegidos cuando hay escala aprobada (Inc32CategoriaProfesional)`.

### Task 2: Esquema de la escala salarial

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/EscalaSalarial.cs`, `EscalaSalarialLinea.cs`, `EstadoEscala.cs` (`enum EstadoEscala { Borrador, PorAprobar, Aprobada, Rechazada, Anulada }`), `TipoAumento.cs` (`enum TipoAumento { Monto, Porcentaje }`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs` (DbSets `EscalasSalariales`, `LineasEscalaSalarial` + configuración)
- Create: migración planillas `Inc32EscalaSalarial` (`--context PlanillasDbContext --output-dir Migraciones/Planillas`)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs:326` (agregar `"planilla.escala_salarial"`, `"planilla.escala_salarial_linea"`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/EscalaEsquemaTests.cs` (nuevo)

**Interfaces:**
- Produces: entidades con las propiedades del spec §5.1. `EscalaSalarial`: `Id, InstitucionId, Numero (int), Estado (EstadoEscala), FechaAplicacion (DateOnly?), AplicaSalarioGlobal, TipoAumentoProfesional (TipoAumento?), ValorAumentoProfesional (decimal?), TipoAumentoNoProfesional, ValorAumentoNoProfesional, EscalaBaseId (long?), Resolucion, Observacion, CreadaPor (long), CreadaEn, EnviadaPor (long?), EnviadaEn, ResueltaPor, ResueltaEn, MotivoRechazo, AnuladaPor, AnuladaEn`. `EscalaSalarialLinea`: `Id, InstitucionId, EscalaId, CategoriaSalarialId, Profesional, Tipo (TipoCategoriaSalarial), MontoBaseAnterior?, MontoGlobalAnterior?, MontoBase?, MontoGlobal?, AjustadaAMano`. Columnas snake_case, enums como texto (`HasConversion<string>().HasMaxLength(20)`).

- [ ] **Step 1: Pruebas que fallan** en `EscalaEsquemaTests` (con `PostgresFixture`, conexión `gente360_app` y `app.institucion_id` fijado, como `EsquemaPlanillaTests`):
  - `Rls_aisla_escalas_entre_instituciones`: escala de B invisible con tenant A.
  - `App_no_puede_borrar_escalas_ni_lineas`: `DELETE` → error de permiso (42501).
  - `Solo_una_escala_abierta_por_institucion`: dos filas `Borrador` → violación de unicidad.
  - `Dos_aprobadas_con_la_misma_fecha_fallan`: índice único parcial `ux_escala_salarial_aprobada_fecha`.
  - `Quien_creo_o_envio_no_puede_resolver`: UPDATE a `Aprobada` con `resuelta_por = creada_por` → `check_violation`; igual con `enviada_por`.
  - `Escala_enviada_es_inmutable`: con estado `PorAprobar`, cambiar `fecha_aplicacion` o insertar/actualizar una línea → error; pasar a `Aprobada` con `resuelta_por/en` → OK; una `Aprobada`, `Rechazada` o `Anulada` no admite ningún UPDATE.
  - `Aumentos_negativos_fallan`: `valor_aumento_profesional = -1` → `check_violation`.
- [ ] **Step 2: Correr y ver que fallan** (`--filter "FullyQualifiedName~EscalaEsquemaTests"`) → FAIL (tablas inexistentes).
- [ ] **Step 3: Implementar** entidades, configuración y migración. SQL manual en el `Up` (inline `migrationBuilder.Sql`):
  - FKs: `escala_id` → `escala_salarial (id, institucion_id)`; `categoria_salarial_id` → `public.categoria_salarial (id, institucion_id)`; `escala_base_id` → `escala_salarial`; `creada_por/enviada_por/resuelta_por/anulada_por` → `public.usuario(id)`.
  - Únicos: `(institucion_id, numero)`; `(escala_id, categoria_salarial_id)`; parcial `ux_escala_salarial_abierta (institucion_id) WHERE estado IN ('Borrador','PorAprobar')`; parcial `ux_escala_salarial_aprobada_fecha (institucion_id, fecha_aplicacion) WHERE estado = 'Aprobada'`.
  - CHECKs: `ck_escala_salarial_dos_personas (resuelta_por IS NULL OR (resuelta_por <> creada_por AND resuelta_por IS DISTINCT FROM enviada_por))`; `ck_escala_salarial_aumentos (coalesce(valor_aumento_profesional,0) >= 0 AND coalesce(valor_aumento_no_profesional,0) >= 0)`; `ck_escala_salarial_envio (estado = 'Borrador' OR fecha_aplicacion IS NOT NULL)`.
  - Función `planilla.proteger_escala()` (BEFORE UPDATE en `escala_salarial`): si `OLD.estado = 'Borrador'` permite todo; si `OLD.estado = 'PorAprobar'` solo permite pasar a `Aprobada`/`Rechazada`/`Anulada` cambiando únicamente `estado`, `resuelta_por`, `resuelta_en`, `motivo_rechazo`, `anulada_por`, `anulada_en` (comparar `to_jsonb(NEW) - [esas columnas]` con `to_jsonb(OLD) - [...]`); cualquier otro estado → `RAISE ... USING ERRCODE = 'check_violation'`.
  - Función `planilla.proteger_linea_escala()` (BEFORE INSERT OR UPDATE en `escala_salarial_linea`): la escala dueña debe estar en `Borrador`; si no, `check_violation`.
  - Bloque RLS/GRANT sin DELETE para las dos tablas.
  - Agregar ambas tablas a `TablasSinSembrar`.
- [ ] **Step 4: Correr y ver que pasan** `EscalaEsquemaTests` y `NoFugaTests` → PASS. Verificar `dotnet ef migrations has-pending-model-changes` para ambos contextos → sin cambios.
- [ ] **Step 5: Commit** `feat(planillas): esquema de la escala salarial con doble control e inmutabilidad (Inc32EscalaSalarial)`.

### Task 3: Armado de escalas

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Planillas/Escala/ArmadorEscalaSalarial.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/ArmadoEscalaTests.cs` (nuevo; unitarias del cálculo + integración contra BD)

**Interfaces:**
- Consumes: entidades de Task 2; `CategoriaSalarial.Profesional` de Task 1.
- Produces:
  - `public sealed record ArmadoEscala(DateOnly? FechaAplicacion, bool AplicaSalarioGlobal, TipoAumento? TipoProfesional, decimal? ValorProfesional, TipoAumento? TipoNoProfesional, decimal? ValorNoProfesional, string? Resolucion, string? Observacion);`
  - `public static decimal ArmadorEscalaSalarial.AplicarAumento(decimal anterior, TipoAumento? tipo, decimal? valor)`
  - `public Task<EscalaSalarial> ArmarAsync(long inst, ArmadoEscala datos, long actor, CancellationToken ct)` — crea encabezado (`Numero` = máximo + 1, `Estado = Borrador`, `EscalaBaseId` = última aprobada por `fecha_aplicacion`) y líneas. Lanza `ReglaEscalaException(codigo, mensaje)` (crear en el mismo archivo) con `escala_abierta` si ya hay una abierta, `aumento_cero_con_global` si `AplicaSalarioGlobal` y algún valor de aumento es 0 o nulo (salvo escala inicial).
  - `public Task ActualizarEncabezadoAsync(EscalaSalarial escala, ArmadoEscala datos, CancellationToken ct)` — en `Borrador`, cambia el encabezado y recalcula las líneas **no** ajustadas a mano (y agrega/quita categorías según la nueva fecha, regla 8).
- Registrado scoped en `Program.cs`.

- [ ] **Step 1: Pruebas que fallan:**
  - `Porcentaje_redondea_a_dos_decimales`: `AplicarAumento(333333.33m, Porcentaje, 2.5m) == 341666.66m` (333333.33 × 1.025 = 341666.66325 → 341666.66); `AplicarAumento(1000.01m, Porcentaje, 0.05m) == 1000.51m` (1000.510005 → 1000.51) y `AplicarAumento(10.00m, Porcentaje, 0.05m) == 10.01m` (10.005 → 10.01, mitad hacia arriba).
  - `Monto_suma_fijo`: `AplicarAumento(500000m, Monto, 15000m) == 515000m`; `AplicarAumento(500000m, null, null) == 500000m`.
  - `Escala_inicial_copia_montos_del_catalogo`: sin escalas aprobadas, 3 categorías activas (una `Global` con `MontoGlobal`) → escala 1 en `Borrador`, `EscalaBaseId == null`, líneas con `MontoBase == SalarioBase`, `MontoGlobal` solo en la `Global`, anteriores iguales al catálogo.
  - `Escala_con_aumento_distingue_profesional`: escala 1 aprobada (insertada directamente) con categoría P (profesional, 1.000.000) y N (no profesional, 500.000); armar con 2% profesional y 10.000 monto no profesional → P = 1.020.000, N = 510.000; `Numero == 2`; `EscalaBaseId` = escala 1; anteriores = montos de la escala 1 (no del catálogo).
  - `Categoria_vencida_antes_de_la_fecha_no_entra`: categoría con `VigenteHasta` < `FechaAplicacion` → sin línea; `Activo = false` → sin línea.
  - `No_se_arma_con_otra_abierta`: segunda llamada → `ReglaEscalaException` con `escala_abierta`.
  - `Global_con_aumento_cero_se_rechaza`: escala no inicial, `AplicaSalarioGlobal = true`, `ValorProfesional = 0` → `aumento_cero_con_global`.
  - `Cambiar_fecha_recalcula_sin_pisar_ajustes`: línea ajustada a mano conserva su monto tras `ActualizarEncabezadoAsync` con otro porcentaje; las demás se recalculan.
- [ ] **Step 2: Correr y ver que fallan** (`--filter "FullyQualifiedName~ArmadoEscalaTests"`).
- [ ] **Step 3: Implementar.** Categorías que entran: `Activo && (VigenteHasta == null || VigenteHasta >= FechaAplicacion)` (si la fecha es nula en borrador, usar `HoyCR`). La línea copia `Profesional` y `Tipo` de la categoría; anteriores = línea de la escala base para esa categoría o, si no hay (escala inicial o categoría nueva), los montos del catálogo. `MontoGlobal` solo para `Tipo == Global`. Un bloqueo asesor por institución (`pg_advisory_xact_lock`) alrededor del armado, como en `ComponentePersona`.
- [ ] **Step 4: Correr y ver que pasan.**
- [ ] **Step 5: Commit** `feat(planillas): armado de escalas salariales desde la ultima aprobada con aumento profesional y no profesional`.

### Task 4: Lectura de la escala y copia al catálogo

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Planillas/Escala/EscalaSalarialAprobada.cs` (implementa `IEscalaSalarial` y `IEscalasAprobadas`)
- Create: `backend/src/Gente360.Infraestructura/Planillas/Escala/CopiadorEscalaCatalogo.cs`
- Delete: `backend/src/Gente360.Infraestructura/Planillas/EscalaSalarialSinAprobar.cs` y `SinEscalasAprobadas` de Task 1
- Modify: `backend/src/Gente360.Api/Program.cs:138` (registrar `EscalaSalarialAprobada` para ambas interfaces y `CopiadorEscalaCatalogo`)
- Modify: `backend/src/Gente360.Api/Notificaciones/NotificacionesWorker.cs` (`EjecutarDiarioAsync`, nuevo paso antes de `procesador`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/EscalaVigenteTests.cs` (nuevo)

**Interfaces:**
- Consumes: entidades de Task 2.
- Produces:
  - `EscalaSalarialAprobada.MontoAprobadoAsync(inst, categoriaId, fecha, ct)`: línea de la escala `Aprobada` con mayor `FechaAplicacion <= fecha`; devuelve `new MontoEscala(linea.Tipo == Global ? linea.MontoGlobal!.Value : linea.MontoBase!.Value, linea.Tipo, escala.FechaAplicacion!.Value)` o null si no hay escala o la categoría no tiene línea en ella.
  - `public Task<int> CopiadorEscalaCatalogo.CopiarVigenteAsync(long inst, DateOnly hoy, CancellationToken ct)`: toma la escala vigente a `hoy` (misma regla); para cada línea cuyo `MontoBase`/`MontoGlobal` difiera de la categoría, actualiza `salario_base`, `monto_global` y `resolucion_escala = "Escala " + numero`, y registra bitácora `categoria_salarial_monto_por_escala` con `{ categoriaId, codigo, escalaId, numero }`. Devuelve cuántas categorías cambió. Sin escala vigente → 0 y no toca nada.
  - Paso del worker `CopiarEscalaCatalogoAsync(IServiceScope scope, long inst, DateOnly hoy, CancellationToken ct)`, solo con el módulo planillas activo (`ModulosInstitucion.Activo(..., ModulosInstitucion.Planillas)`), resuelto con `GetService` y try/catch propio como los otros pasos.

- [ ] **Step 1: Pruebas que fallan:**
  - `Sin_escala_aprobada_devuelve_null`.
  - `Devuelve_la_ultima_aprobada_con_fecha_alcanzada`: escalas aprobadas 1 (2027-01-01, 500.000) y 2 (2027-07-01, 520.000) → a 2027-03-15 = 500.000; a 2027-07-01 = 520.000; a 2026-12-31 = null.
  - `Ignora_borradores_rechazadas_y_anuladas`.
  - `Categoria_global_devuelve_monto_global` con `Tipo == Global` tomado de la línea aunque el catálogo hoy diga otra cosa.
  - `Copia_al_catalogo_solo_lo_que_cambia`: escala aprobada vigente → `CopiarVigenteAsync` devuelve n cambiadas, catálogo con montos y `resolucion_escala == "Escala 2"`; segunda llamada devuelve 0 y no agrega bitácora.
  - `Escala_futura_no_toca_el_catalogo_hasta_su_fecha`: aprobada con fecha mañana → `CopiarVigenteAsync(hoy)` = 0; con `hoy + 1` = n.
  - `Worker_copia_la_escala_al_llegar_la_fecha`: `EjecutarDiarioAsync(hoy, ...)` con planillas activo actualiza el catálogo; con el módulo inactivo no.
  - `Hay_alguna_aprobada` (`IEscalasAprobadas`) true/false.
  - En `DatosFaltantesTests`: ninguna prueba cambia (siguen usando el falso `EscalaFija`).
- [ ] **Step 2: Correr y ver que fallan** (`--filter "FullyQualifiedName~EscalaVigenteTests"`).
- [ ] **Step 3: Implementar** y reemplazar registros en `Program.cs`. Las pruebas de Task 1 que usaban un `IEscalasAprobadas` falso siguen igual.
- [ ] **Step 4: Correr y ver que pasan** `EscalaVigenteTests`, `DatosFaltantesTests`, `ClasificacionEndpointsTests`, `ImportadorRelacionPuestosTests`, `GeneradorVocabularioTests`.
- [ ] **Step 5: Commit** `feat(planillas): la escala aprobada alimenta el monto vigente y se copia al catalogo al llegar su fecha`.

### Task 5: API de escalas, aprobación y notificación

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasEscalasEndpoints.cs` (`MapPlanillasEscalas(this RouteGroupBuilder planillas)`), registrado en `PlanillasEndpoints.cs` junto a `g.MapPlanillasConceptos()`
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (tipo `planilla_escala_por_aprobar`)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs` (`MapaAccionTipos` y el `switch` de título/cuerpo/ruta)
- Test: `backend/tests/Gente360.Pruebas/Planillas/EscalasApiTests.cs` (nuevo; patrón `ConceptosTests`: `DatosTenant`, `UsuarioPlanilla`, `Cliente`); `backend/tests/Gente360.Pruebas/Unidad/CatalogoTiposNotificacionTests.cs` (InlineData nuevo); `backend/tests/Gente360.Pruebas/Integracion/GeneradorEventosTests.cs`

**Interfaces:**
- Consumes: `ArmadorEscalaSalarial` (Task 3), `CopiadorEscalaCatalogo` (Task 4), `IVerificadorStepUp.VerificarAsync(http, actor, inst, "escala_salarial", escalaId, ct)` con `ActorHelper.CargarAsync(http, ct)`.
- Produces (bajo `/planillas`):
  - Ver (`planilla.configurar` **o** `planilla.revisar`): `GET /escalas` → `[{ id, numero, estado, fechaAplicacion, aplicaSalarioGlobal, lineas, creadaPor, enviadaPor }]`; `GET /escalas/{id}` → encabezado + `lineas: [{ id, categoriaSalarialId, codigo, profesional, tipo, montoBaseAnterior, montoGlobalAnterior, montoBase, montoGlobal, ajustadaAMano }]`; `GET /escalas/vigente?fecha=yyyy-MM-dd` → `[{ categoriaSalarialId, codigo, monto, tipo, escalaNumero }]`.
  - `planilla.configurar`: `POST /escalas` (body = `ArmadoEscala`) → 201; `PUT /escalas/{id}` (encabezado); `PUT /escalas/{id}/lineas/{lineaId}` (body `{ montoBase, montoGlobal }`, marca `ajustadaAMano`); `POST /escalas/{id}/enviar`; `POST /escalas/{id}/anular`.
  - `planilla.revisar` + step-up: `POST /escalas/{id}/aprobar`; `POST /escalas/{id}/rechazar` (body `{ motivo }`, obligatorio).
  - Bitácora (literales): `escala_salarial_creada`, `escala_salarial_editada`, `escala_salarial_linea_ajustada`, `escala_salarial_enviada`, `escala_salarial_aprobada`, `escala_salarial_rechazada`, `escala_salarial_anulada`, JSON `{ escalaId, numero }` (+ `categoriaId` en la línea).
  - Notificación: `new("planilla_escala_por_aprobar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla","revisar")], Ninguno)` (mismos canales que `planilla_insumo_por_revisar`); `MapaAccionTipos["escala_salarial_enviada"] = ["planilla_escala_por_aprobar"]`; título `"Escala lista para aprobaci\u00f3n"`, cuerpo `"La escala n\u00famero {numero} est\u00e1 lista para aprobar."` (tomar `numero` del JSON de la bitácora; si el `switch` no admite datos de la fila, leer cómo lo hace el tipo más parecido y seguirlo), ruta `"/planillas/escalas"`. **Excluir a quien envió:** si `GeneradorEventos` ya excluye al actor de la bitácora, nada que hacer; si no, excluirlo solo para este tipo.

- [ ] **Step 1: Pruebas que fallan** en `EscalasApiTests` (clientes `arma` con `ver,configurar`, `revisa` con `ver,revisar`, `ambos` con `ver,configurar,revisar`, `solo_ver` con `ver`; cabeceras `X-StepUp-Metodo: clave` y `X-StepUp-Codigo` como en `StepUpGateTests`):
  - `Ciclo_completo_arma_envia_y_otra_persona_aprueba`: POST → 201 `Borrador`; enviar → `PorAprobar`; aprobar con step-up → `Aprobada`; `GET /escalas/vigente?fecha=` devuelve los montos; bitácora con las 3 acciones.
  - `Aprobar_sin_step_up_responde_400_step_up_requerido`.
  - `Quien_armo_no_aprueba`: `ambos` arma y envía, luego intenta aprobar → 403 `codigo == "misma_persona"`; otro usuario `ambos` que solo envió también → 403.
  - `Solo_ver_no_ve_escalas` → 403; `revisa` no puede armar → 403; `arma` no puede aprobar → 403.
  - `Enviar_con_linea_sin_monto_responde_linea_sin_monto`: escala inicial con una categoría sin `SalarioBase` → 409 `codigo == "linea_sin_monto"` y el mensaje nombra el código de la categoría; y una `Global` sin `MontoGlobal` igual.
  - `Fecha_no_posterior_se_rechaza_al_enviar_y_al_aprobar`: con escala aprobada al 2027-01-01, enviar otra con 2027-01-01 → 409 `fecha_no_posterior`; caso al aprobar: insertar por BD una aprobada posterior mientras la otra estaba `PorAprobar` → aprobar responde 409 `fecha_no_posterior`.
  - `Enviada_no_se_edita`: PUT de encabezado o línea con `PorAprobar` → 409 `escala_inmutable`.
  - `Anular_y_rechazar`: anular desde `Borrador` o `PorAprobar` (incluso quien armó) → `Anulada`; rechazar sin motivo → 400; con motivo → `Rechazada`; tras eso se puede armar otra (ya no hay abierta).
  - `Aprobar_con_fecha_alcanzada_copia_al_catalogo`: fecha de aplicación = hoy → tras aprobar, `categoria_salarial.salario_base` = monto de la línea; con fecha futura no cambia.
  - `Aumento_negativo_es_validacion` → 400 ValidationProblem.
  - `Aislamiento`: `GET /escalas/{id}` de otra institución → 404.
  En `CatalogoTiposNotificacionTests`: `planilla_escala_por_aprobar` a `planilla.revisar`. En `GeneradorEventosTests`: `escala_salarial_enviada` genera el aviso para titulares de `planilla.revisar` y **no** para quien envió.
- [ ] **Step 2: Correr y ver que fallan** (`--filter "FullyQualifiedName~EscalasApiTests|FullyQualifiedName~CatalogoTiposNotificacionTests|FullyQualifiedName~GeneradorEventosTests"`).
- [ ] **Step 3: Implementar** siguiendo `PlanillasConceptosEndpoints`: transacción + `SELECT ... FOR UPDATE` de la escala al enviar/aprobar/rechazar/anular; revisar misma persona antes y después del bloqueo; al aprobar, revalidar `fecha_no_posterior` dentro de la transacción y capturar `PostgresErrorCodes.UniqueViolation`/`CheckViolation` → 409; tras el commit, bitácora y luego `CopiadorEscalaCatalogo.CopiarVigenteAsync(inst, reloj.HoyCR(), ct)` (sus fallos se registran en log, no revierten la aprobación; el worker reintenta al día siguiente). `ReglaEscalaException` → 409 `{ codigo, mensaje }`.
- [ ] **Step 4: Correr y ver que pasan** (mismo filtro + `GeneradorVocabularioTests`).
- [ ] **Step 5: Commit** `feat(planillas): API de escalas salariales con aprobacion de otra persona, step-up y aviso de escala lista para aprobar`.

### Task 6: Pantallas

**Files:**
- Modify: `frontend/src/app/core/api/planillas.api.ts` (tipos `EscalaResumen`, `EscalaDetalle`, `LineaEscala`, `ArmadoEscala`; métodos `escalas()`, `escala(id)`, `armarEscala(d)`, `editarEscala(id, d)`, `ajustarLinea(id, lineaId, d)`, `enviarEscala(id)`, `anularEscala(id)`, `aprobarEscala(id)` y `rechazarEscala(id, motivo)` — estos dos con `this.stepUp.post`)
- Create: `frontend/src/app/features/planillas/escalas.ts/.html/.spec.ts` (`EscalasComponent`, selector `g360-planillas-escalas`: lista + formulario de armado)
- Create: `frontend/src/app/features/planillas/escala-detalle.ts/.html/.spec.ts` (`EscalaDetalleComponent`: dos tablas, profesionales y no profesionales; líneas editables en borrador; botones según permiso y estado)
- Modify: `frontend/src/app/app.routes.ts:160-175` (`planillas/escalas` y `planillas/escalas/:id`, con `moduloGuard('planillas')`; acceso para `planilla.configurar` o `planilla.revisar` — si `permisoGuard` no acepta varios permisos, agregar esa variante y su prueba)
- Modify: `frontend/src/app/shared/layout/shell.ts:93` (entrada "Escala salarial", ruta `/planillas/escalas`, visible con configurar o revisar) y `shell.spec.ts`
- Modify: el componente del catálogo de categorías salariales (buscar `categorias-salariales` en `frontend/src/app`): check "Profesional"; montos de solo lectura cuando la respuesta 409 `monto_por_escala` lo indique, con texto "Los montos los fija la escala salarial aprobada."

**Interfaces:**
- Consumes: API de Task 5 y `CategoriaDto.profesional` de Task 1.

- [ ] **Step 1: Pruebas que fallan** (Vitest, con `planillas.testing.ts`):
  - `escalas.spec.ts`: lista muestra número, estado y fecha; botón "Armar escala" solo con `planilla.configurar`; al armar envía `aplicaSalarioGlobal`, tipos y valores; con salario global marcado y un valor en 0 muestra el error antes de enviar; aviso "Ninguna categor\u00eda est\u00e1 marcada como profesional" cuando los aumentos difieren y no hay profesionales.
  - `escala-detalle.spec.ts`: separa líneas profesionales y no profesionales; en `Borrador` las líneas son editables y marcan "ajustada"; Enviar/Anular solo con configurar; Aprobar/Rechazar solo con revisar, no si la escala es propia (`esPropia(creadaPor | enviadaPor)`), y aprobar llama a `stepUp.post`; rechazar pide motivo; muestra el mensaje de `linea_sin_monto` con las categorías.
  - `shell.spec.ts`: la entrada "Escala salarial" aparece con configurar o revisar y no con solo `planilla.ver`.
  - Catálogo de categorías: check profesional se envía y se muestra.
- [ ] **Step 2: Correr y ver que fallan** (`cd frontend && npx ng test --watch=false`).
- [ ] **Step 3: Implementar** siguiendo `conceptos.ts` (signals `items`, `cargando`, `error`, `exito`, `resolviendo`; `mensajePlanillas(e)`; `Autorizacion.tienePermiso`). Montos con el formato de colones que ya usan las pantallas de planillas.
- [ ] **Step 4: Correr y ver que pasan** + `npx ng build` sin errores ni presupuestos excedidos.
- [ ] **Step 5: Commit** `feat(planillas): pantallas de escala salarial y marca profesional en categorias`.

### Task 7: Despliegue y verificación final

**Files:**
- Create: `docs/despliegue-inc32.md` (orden: primero `Inc32CategoriaProfesional` del contexto principal, después `Inc32EscalaSalarial` de planillas; comprobaciones de RLS/política/GRANT sin DELETE en las dos tablas; sin permisos nuevos; en producción no se arma ninguna escala: la arma y aprueba el personal real; en QA se puede armar la escala inicial de demo)

- [ ] **Step 1:** Escribir el documento.
- [ ] **Step 2:** Correr las clases de pruebas tocadas por todo el incremento (`EscalaEsquemaTests|ArmadoEscalaTests|EscalaVigenteTests|EscalasApiTests|ClasificacionEndpointsTests|ImportadorRelacionPuestosTests|DatosFaltantesTests|NoFugaTests|GeneradorVocabularioTests|GeneradorEventosTests|CatalogoTiposNotificacionTests`) → todas PASS; frontend completo PASS; `ng build` OK.
- [ ] **Step 3: Commit** `docs(planillas): despliegue del Inc 32`.
