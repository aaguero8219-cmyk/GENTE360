# Acciones de personal de aumento por escala (Inc 38) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Al aprobarse una escala salarial, generar por cada nombramiento vigente su acción de personal (aumento o actualización de información), enviarlas a firmar y aprobarlas en lote, y al aplicarse registrar el salario reconocido (con traslado a salario global cuando corresponde), que pasa a ser la única fuente de la base para el motor.

**Architecture:** La acción vive en `public.solicitud_accion_personal` con dos clases nuevas (`AumentoEscala`, `ActualizacionInformacion`) y un estado nuevo (`PendienteEnviar`); los montos viven en `planilla.salario_reconocido` (una fila por acción). La aplicación escribe en los dos esquemas en **una sola transacción** sobre la conexión de `Gente360DbContext`, a la que se pega un `PlanillasDbContext` efímero (`TransaccionCompartida`). Una regla pura decide el resultado de cada persona; `ISalarioReconocido` lee la base a una fecha (costura del Inc 35).

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql, PostgreSQL 17 con RLS, QuestPDF, xUnit + Testcontainers (`postgres:17-alpine`), Angular 22 (standalone + signals), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-30-aumento-escala-inc38-design.md`. Restricciones heredadas: `2026-12-27-nomina-salarial-programa-design.md` §6 y `2026-12-28-unificacion-nomina-planillas-design.md` §4. Lo que el diseño dejó al constructor (§12) y lo que el código obligó a decidir va marcado «(decisión del plan)».

## Global Constraints

- Multi-institución con RLS nativo: `institucion_id` + política `aislamiento_institucion` (`USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`) + `GRANT SELECT, INSERT, UPDATE ... TO gente360_app`; `ENABLE ROW LEVEL SECURITY` sin FORCE; **nunca DELETE** a `gente360_app` en tablas de `planilla`. FK compuestas `(hijo_id, institucion_id)`.
- Dos DbContext. `planilla.*` en `PlanillasDbContext` (`Migraciones/Planillas/`), `public.*` en `Gente360DbContext` (`Migraciones/`). Todo `dotnet ef` se corre desde `backend/`, **compilando antes** (`dotnet build`; con `--no-build` sale el binario viejo), con `--context <Contexto> --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`. RLS, CHECK, índices parciales y triggers van por `migrationBuilder.Sql(...)` dentro de la migración.
- Migraciones de este incremento: `Inc38AccionEscala` (`Gente360DbContext`) e `Inc38SalarioReconocido` (`PlanillasDbContext`). Tablas y columnas en snake_case.
- Toda tabla nueva con `institucion_id` se declara en `NoFugaTests.TablasSinSembrar` (`backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs:326`).
- Una conexión a la vez: lo que se lee de `Gente360DbContext` fuera de la transacción compartida se lee **antes** de abrirla; dentro de ella todo va por la misma conexión (T1).
- Encoding: en literales de C# y en `.ts` (strings y templates) nada de tildes ni eñe literales → `\uXXXX`; en `.html` externos, entidades HTML; en `.md`, `.json` y comentarios XML-doc sí van tildes. Mensajes de commit sin tildes.
- Angular 22: `@if` / `@for`, signals, nunca `[(ngModel)]` (se usa `[ngModel]="x()" (ngModelChange)="x.set($event)"`). CSS por componente bajo 8 kB: reutilizar clases globales (`tbl`, `chip`, `badge`, `nota`, `card`, `btn`).
- Bitácora: en los endpoints de `/planillas`, `IBitacoraServicio.Registrar(accion, entidad, id, anterior, ct)` **después** del commit. En el repositorio de acciones se conserva su patrón (`Registrar` privado que agrega la fila dentro de la misma transacción y se confirma con ella; alimenta las notificaciones). En ambos: solo ids, números de escala, códigos y estados; **nunca montos**; la acción como literal completo en la llamada (sin concatenar ni interpolar).
- Sin permisos nuevos ni MFA. Fuera de `/planillas`, `planilla.ver` / `planilla.calcular` se evalúan con `PlanillaReservada.PuedeAsync` (T7): `IAutorizacion.Puede` (sin bypass de administración para recursos reservados) **y** módulo `planillas` activo. Nunca `EsAdminInstitucion` para dar acceso a montos.
- Montos: `numeric(18,2)`, redondeo `Math.Round(x, 2, MidpointRounding.AwayFromZero)` por aporte y luego se suma. En JSON de planilla viajan como texto con punto decimal y dos decimales (`"840000.00"`); enums como texto.
- Pruebas backend: xUnit + Testcontainers, `class X(PostgresFixture pg) : IClassFixture<PostgresFixture>`. Siempre filtradas por clase y con dos hilos, una tras otra: `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~<Clase>" -- xUnit.MaxParallelThreads=2`. **Nunca** la suite completa dentro de una tarea ni dos filtros a la vez.
- Pruebas frontend desde `frontend/`: `npx ng test --no-watch --isolate --include <ruta>`; el build con `npm run build`.
- Cada commit termina con `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`. No commitear `appsettings.Development*`, `*.bak*`, `*.broken*`. **Nunca merge, nunca push a `main`.**

## Review Focus

1. **Traslado que no puede cerrar un plus o el perfil en `rige_desde`** (plus o perfil que empieza ese mismo día o después, o que ya tiene fin): la BD lo rechaza (`ck_*_vigencia` exige `vigente_hasta > vigente_desde`; `proteger_aprobado` solo deja cerrar un fin nulo). La acción debe quedar `FirmadaPendienteAplicar` con motivo, **sin** dejar nada escrito en ningún esquema y sin 500 (T9, `traslado_con_plus_que_empieza_en_la_fecha_queda_pendiente_sin_escribir`).
2. **Generar dos veces a la vez** (la generación automática tras aprobar y el botón «Generar acciones» en paralelo): ninguna respuesta 500 y una sola acción por persona y escala (T7, `generar_en_paralelo_no_duplica`).
3. **Cambio de categoría con la acción pendiente** (ascenso aplicado mientras la acción espera firma): la acción se cancela sola, su fila queda anulada y `ISalarioReconocido` parte de la escala vigente al inicio en la nueva categoría (T9, `ascenso_con_accion_pendiente_la_cancela_y_anula_su_fila`).
4. **Cierre de RÚBRICA sin usuario**: la aplicación corre en el callback (sin JWT), con la institución fijada en la conexión compartida, y resuelve al último firmante por su persona; si el firmante es la persona destinataria o no tiene usuario, `FirmadaPendienteAplicar` (T10, `cierre_rubrica_aplica_en_los_dos_esquemas_sin_usuario` y `firmante_sin_usuario_queda_pendiente`).
5. **Lote mixto**: una aprobación en lote con una acción no elegible y otra cuya aplicación choca: un solo step-up, las elegibles se aprueban, las demás se informan, ninguna 500 (T9, `lote_mixto_aprueba_las_elegibles_y_reporta_las_demas`).

Anti-objetivos del §4, cada uno con su prueba: cobrar sin acción aplicada (T5 `antes_de_aplicar_devuelve_el_anterior` y T9 `caso_diez_de_punta_a_punta`); montos en índice (T8 `indice_sin_planilla_ver_no_lleva_montos`), en bitácora (T7 `bitacora_y_aviso_sin_montos`, T9 `bitacora_de_aplicacion_sin_montos`) y en notificación (T7 `bitacora_y_aviso_sin_montos`); dos acciones por persona y escala (T6 `generar_dos_veces_no_duplica`, T7 `generar_en_paralelo_no_duplica`); falla al generar que revierte la aprobación (T7 `falla_al_generar_no_revierte_la_aprobacion`); quien envía firma (T8 `remitente_en_la_cadena_no_se_envia`, T9 `quien_envio_no_aprueba`).

---

### Task 1: Transacción compartida entre los dos contextos

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Persistencia/TransaccionCompartida.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/BloqueosPlanilla.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/ReglaSalarioGlobal.cs:21-23` (delegar en `BloqueosPlanilla`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/TransaccionCompartidaTests.cs`

**Hallazgo:** hoy cada contexto abre su propia conexión (`Program.cs:69-77`, mismo `ConnectionStrings:Gente360`) y el `InstitucionConnectionInterceptor` fija `app.institucion_id` en **cada apertura** con el `IContextoInstitucion` del alcance. El callback de RÚBRICA fija la institución con `contexto.Establecer(inst)` (`RubricaCallbackEndpoints.cs:126`) y no tiene usuario. Mecanismo (decisión del plan): la transacción la abre `Gente360DbContext` (`BeginTransactionAsync` abre la conexión y el interceptor fija la institución); se construye un `PlanillasDbContext` **efímero** con `UseNpgsql(conexionAbierta, n => n.MigrationsHistoryTable(...))` y `UseTransactionAsync(tx.GetDbTransaction())`. Como la conexión ya está abierta, no se reabre ni se pierde el `app.institucion_id`; el contexto efímero no es dueño de la conexión y se dispone al terminar. Funciona igual con o sin usuario.

**Interfaces — Consumes:** `Gente360DbContext`, `PlanillasDbContext.TablaHistorial`, `PlanillasDbContext.Esquema`.

**Interfaces — Produces:**

```csharp
namespace Gente360.Infraestructura.Persistencia;
public static class TransaccionCompartida
{
    /// Contexto de planillas sobre la MISMA conexion y transaccion abiertas de general. Lanza InvalidOperationException si
    /// general no tiene transaccion abierta. El llamador lo dispone (await using); la conexion sigue siendo de general.
    public static Task<PlanillasDbContext> PlanillasAsync(Gente360DbContext general, CancellationToken ct);
}
namespace Gente360.Infraestructura.Planillas;
public static class BloqueosPlanilla
{
    /// pg_advisory_xact_lock(hashtextextended('planilla.salario_global:' || inst || ':' || persona, 0)): la MISMA llave que ReglaSalarioGlobal.
    public static Task BloquearPersonaAsync(PlanillasDbContext db, long inst, long personaId, CancellationToken ct);
}
```

- [ ] **Step 1: Pruebas que fallan** en `TransaccionCompartidaTests` (alcance de `FabricaApi(pg.CadenaApp)` con `ContextoInstitucionPeticion.Establecer(inst)` y **sin** `HttpContext`, como el callback):
  - `commit_escribe_en_los_dos_esquemas`: en una transacción de `Gente360DbContext` se agrega una fila de `Bitacora` y, por el contexto compartido, un `PlusSalarial` mínimo (mismo armado que `PlusesTests`); `CommitAsync` → por SQL con el rol de la app ambas filas existen.
  - `rollback_no_deja_nada_en_ninguno`: lo mismo con `RollbackAsync` → 0 filas en ambas tablas.
  - `la_institucion_de_la_conexion_rige_en_planillas`: `SELECT current_setting('app.institucion_id', true)` por el contexto compartido devuelve `inst`; insertar un plus con `institucion_id` de otra institución da `PostgresException` `42501`.
  - `sin_transaccion_abierta_lanza`: `PlanillasAsync` sin `BeginTransaction` → `InvalidOperationException`.
- [ ] **Step 2:** `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~TransaccionCompartidaTests" -- xUnit.MaxParallelThreads=2`; esperado: no compila.
- [ ] **Step 3:** implementar ambos tipos; `ReglaSalarioGlobal.BloquearPersonaAsync` pasa a `=> BloqueosPlanilla.BloquearPersonaAsync(db, inst, personaId, ct)`.
- [ ] **Step 4:** correr `TransaccionCompartidaTests` y luego `ComponentePersonaTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): transaccion compartida entre el contexto general y el de planillas`.

### Task 2: Monto global en las categorías compuestas (escala, §6.3)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/ILineasEscala.cs`
- Modify: `backend/src/Gente360.Infraestructura/Planillas/Escala/EscalaSalarialAprobada.cs` (implementa `ILineasEscala`)
- Modify: `backend/src/Gente360.Infraestructura/Planillas/Escala/ArmadorEscalaSalarial.cs:70`, `:115`, `:134`, `:187-188`
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasEscalasEndpoints.cs:169-186` (`AjustarLineaAsync`), `:201-232` (`EnviarAsync`), `:249-299` (`ResolverAsync`), `:344-363` (`Validar`)
- Modify: `backend/src/Gente360.Api/Program.cs:141` (registro de `ILineasEscala`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/ArmadoEscalaTests.cs`, `backend/tests/Gente360.Pruebas/Planillas/EscalasApiTests.cs`

**Hallazgo:** la BD no restringe `monto_global` por tipo (Inc 32 solo tiene `ck_escala_salarial_linea_tipo`), ni el catálogo (`ClasificacionEndpoints.cs:240` lo admite en ambos tipos; la carrera ya lo usa en `ControlSalarioGlobal.cs:34`). Lo que lo fuerza a nulo es el armador (`:70`, `:115`, `:134`, `:187`) y el ajuste de línea (`:171`, `:186`). Nada que relajar en migraciones.

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Escala;
public sealed record LineaEscalaMontos(long EscalaId, int EscalaNumero, DateOnly FechaAplicacion, bool AplicaSalarioGlobal,
    TipoCategoriaSalarial Tipo, decimal? MontoBase, decimal? MontoGlobal);
public interface ILineasEscala
{
    /// Linea (no retirada) de la escala Aprobada vigente a la fecha (misma regla que MontoAprobadoAsync); null si no hay.
    Task<LineaEscalaMontos?> VigenteAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct);
    /// Linea de una escala Aprobada concreta; null si la escala no esta Aprobada o no tiene la categoria.
    Task<LineaEscalaMontos?> DeEscalaAsync(long inst, long escalaId, long categoriaSalarialId, CancellationToken ct);
    /// Menor fecha de aplicacion entre las escalas Aprobadas (A1 de la regla 7.1); null si no hay.
    Task<DateOnly?> PrimeraAplicacionAsync(long inst, CancellationToken ct);
}
```

Reglas:
- Armador: `MontoGlobalAnterior = lb?.MontoGlobal ?? c.MontoGlobal` para **ambos** tipos; `Recalcular` aplica el aumento a `MontoGlobalAnterior` siempre que no sea nulo; al reactivar una línea ya no se borra `MontoGlobalAnterior`. `MontoAprobadoAsync` no cambia (sigue la base para `BaseMasPluses`).
- `AjustarLineaAsync`: en `BaseMasPluses` el monto global es opcional (nulo → nulo; si viene, `> 0`, si no `errores["montoGlobal"]`); en `Global` sigue obligatorio.
- `Validar` recibe `IReadOnlySet<long> categoriasConPersonas` (leído **antes** de la transacción con `IFuenteInsumos.NombramientosVigentesAsync(inst, escala.FechaAplicacion)`) y, si `escala.AplicaSalarioGlobal`, responde `409 { codigo = "categorias_sin_monto_global", mensaje = "Faltan montos globales en las categor\u00edas: X, Y. ..." }` por cada línea `BaseMasPluses` sin `MontoGlobal` cuya categoría tenga personas. Se aplica en `EnviarAsync` y en `ResolverAsync` al aprobar.

- [ ] **Step 1: Pruebas que fallan.**
  - `ArmadoEscalaTests.monto_global_de_una_categoria_compuesta_recibe_el_aumento`: categoría `BaseMasPluses` con `SalarioBase 800000` y `MontoGlobal 1000000`; escala inicial aprobada; escala 2 con 5 % → línea `MontoBaseAnterior 800000`, `MontoGlobalAnterior 1000000`, `MontoBase 840000`, `MontoGlobal 1050000`; sin monto global en el catálogo → `MontoGlobal == null`.
  - `ArmadoEscalaTests.reactivar_una_linea_compuesta_conserva_su_global_anterior`.
  - `EscalasApiTests.ajustar_linea_compuesta_admite_global_opcional`: `{ montoBase: 840000, montoGlobal: null }` → 200 y `montoGlobal == null`; `montoGlobal: 0` → 400 con `errors.montoGlobal`; `1100000` → 200 y `1100000`.
  - `EscalasApiTests.enviar_con_salario_global_exige_global_en_categorias_con_personas`: escala con `aplicaSalarioGlobal`, categoría compuesta con una persona nombrada en la fecha y sin global → 409 `categorias_sin_monto_global` con el código de la categoría en `mensaje`; otra compuesta sin personas y sin global no bloquea; tras ajustar el global → 200.
  - `EscalasApiTests.aprobar_repite_la_validacion_del_global`: se nombra a la persona después de enviar → aprobar da 409 `categorias_sin_monto_global` y la escala sigue `PorAprobar`.
  - `EscalasApiTests.lineas_escala_devuelve_los_dos_montos`: `ILineasEscala.VigenteAsync` → `(MontoBase 840000, MontoGlobal 1050000, EscalaNumero 2)`; `IEscalaSalarial.MontoAprobadoAsync` → `840000`.
- [ ] **Step 2:** correr, uno tras otro, `ArmadoEscalaTests` y `EscalasApiTests`; esperado: fallan las nuevas.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr `ArmadoEscalaTests`, `EscalasApiTests`, `EscalaVigenteTests` y `EscalaPuntaAPuntaTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): monto global en las categorias de salario compuesto`.

### Task 3: Modelo — clases, estado, `escala_numero` y `planilla.salario_reconocido`

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/Enums.cs` (clases, estado, extensión)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/SolicitudAccionPersonal.cs` (`EscalaNumero`)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ReglasMovimiento.cs:6-9`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (`ConfigurarAccionesPersonal`, `escala_numero`)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Inc38AccionEscala.cs` (`Gente360DbContext`)
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/SalarioReconocido.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs:39` (DbSet y configuración)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/Planillas/<ts>_Inc38SalarioReconocido.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs:55-57` (`GET /tipos-accion` excluye las salariales) y `:77-78` (POST rechaza)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs:326` (agregar `"planilla.salario_reconocido"`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/SalarioReconocidoEsquemaTests.cs`, `backend/tests/Gente360.Pruebas/Unidad/AccionesPersonal/ReglasMovimientoTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/AccionesPersonalSolicitudTests.cs`

**Interfaces — Produces:**

```csharp
// Enums.cs (se agregan al final: se guardan como texto y el orden no importa)
public enum ClaseMovimiento { Traslado, Ascenso, Reasignacion, CambioJornada, CambioCondicion, Prorroga, AumentoEscala, ActualizacionInformacion }
public enum EstadoSolicitudAccion { Solicitada, EnAprobacion, Aprobada, Rechazada, Cancelada, EnFirma, FirmadaPendienteAplicar, PendienteEnviar }
public static class ClaseMovimientoExtensiones { public static bool EsSalarial(this ClaseMovimiento c); } // AumentoEscala o ActualizacionInformacion
// SolicitudAccionPersonal
public int? EscalaNumero { get; set; }   // columna escala_numero, CHECK (escala_numero IS NULL OR escala_numero > 0)

namespace Gente360.Dominio.Planillas.Escala;
public enum ResultadoAumento { Aumento, AumentoConTraslado, SinCambio, Congelado }
public class SalarioReconocido
{
    long Id; long InstitucionId; long AccionId; long PersonaId; long CategoriaSalarialId; long NombramientoId; long EscalaId;
    ResultadoAumento Resultado; EsquemaSalarial EsquemaAnterior; EsquemaSalarial EsquemaNuevo;
    decimal MontoAnterior; decimal MontoNuevo; decimal? CompuestoAnterior; decimal? CompuestoProyectado; decimal? MontoGlobalCategoria;
    DateOnly RigeDesde; long GeneradoPor; DateTimeOffset GeneradoEn;          // generado_*: auditoria (decision del plan)
    DateTimeOffset? AplicadoEn; long? AplicadoPor;                            // aplicado_por nulo = sistema (callback RUBRICA)
    DateTimeOffset? AnuladoEn;
}
// PlanillasDbContext
public DbSet<SalarioReconocido> SalariosReconocidos => Set<SalarioReconocido>();
```

Esquema `planilla.salario_reconocido` (diseño §6.2): `id` identity always; enums `varchar(20)` con `HasConversion<string>()`; montos `numeric(18,2)`; `HasAlternateKey(Id, InstitucionId)`. SQL en la migración:
- FK `fk_salario_reconocido_institucion` → `public.institucion (id)`; `fk_salario_reconocido_accion (accion_id, institucion_id)` → `public.solicitud_accion_personal (id, institucion_id)`; `fk_salario_reconocido_persona (persona_id, institucion_id)` → `public.persona`; `fk_salario_reconocido_categoria (categoria_salarial_id, institucion_id)` → `public.categoria_salarial`; `fk_salario_reconocido_escala (escala_id, institucion_id)` → `planilla.escala_salarial`. `nombramiento_id` sin FK (solo referencia, diseño §6.2).
- `ux_salario_reconocido_accion` único en `(accion_id)`; `ux_salario_reconocido_escala_persona` único en `(institucion_id, escala_id, persona_id, categoria_salarial_id) WHERE anulado_en IS NULL`; `ix_salario_reconocido_persona` en `(institucion_id, persona_id, categoria_salarial_id, rige_desde)`.
- `ck_salario_reconocido_resultado` (los cuatro valores); `ck_salario_reconocido_esquemas` (`Compuesto`/`Global` en ambas); `ck_salario_reconocido_traslado`: `(resultado = 'AumentoConTraslado') = (esquema_anterior <> esquema_nuevo)` y `resultado <> 'AumentoConTraslado' OR (esquema_anterior = 'Compuesto' AND esquema_nuevo = 'Global')`; `ck_salario_reconocido_montos`: `monto_anterior > 0 AND monto_nuevo > 0 AND CASE WHEN resultado IN ('Aumento','AumentoConTraslado') THEN monto_nuevo > monto_anterior ELSE monto_nuevo = monto_anterior END`; `ck_salario_reconocido_explicacion`: `resultado NOT IN ('AumentoConTraslado','Congelado') OR (compuesto_anterior IS NOT NULL AND compuesto_proyectado IS NOT NULL AND monto_global_categoria IS NOT NULL)`; `ck_salario_reconocido_cierre`: `aplicado_en IS NULL OR anulado_en IS NULL` y `aplicado_por IS NULL OR aplicado_en IS NOT NULL`.
- `planilla.proteger_salario_reconocido()` + `tr_salario_reconocido_proteger BEFORE UPDATE`: solo admite, sobre una fila con `aplicado_en` y `anulado_en` nulos, (a) poner `aplicado_en` (y opcionalmente `aplicado_por`) o (b) poner `anulado_en`, sin cambiar ninguna otra columna (`to_jsonb(NEW) - '{aplicado_en,aplicado_por}' = to_jsonb(OLD) - '{aplicado_en,aplicado_por}'`, ídem con `anulado_en`); todo lo demás `RAISE ... USING ERRCODE = 'check_violation'`.
- `ENABLE ROW LEVEL SECURITY`, política `aislamiento_institucion`, `GRANT SELECT, INSERT, UPDATE`. `Down` borra tabla y función.

No se crean a mano (diseño §6.1): `ReglasMovimiento.Validar` evalúa la clase **antes** que el vigente: `clase.EsSalarial()` → `(false, "Las acciones de aumento por escala y de actualizaci\u00f3n de informaci\u00f3n se generan desde la escala salarial; no se crean a mano.")`. El `POST /acciones-personal` responde `409 { error = <ese mensaje> }` en cuanto ve `tipo.Clase.EsSalarial()` (antes de leer el vigente). `GET /acciones-personal/tipos-accion` no lista esos tipos. La configuración de tipos (`AccionesPersonalConfigEndpoints.cs:150`) ya acepta cualquier valor del enum: no cambia.

- [ ] **Step 1: Pruebas que fallan.**
  - `ReglasMovimientoTests.clases_salariales_no_se_validan_como_movimiento`: con y sin vigente, para las dos clases → `Ok == false` y el mensaje de arriba.
  - `AccionesPersonalSolicitudTests.Proponer_a_mano_una_clase_de_escala_da_409_y_no_se_lista`: tipo `AumentoEscala` activo con cadena → `POST` 409 con ese `error`; 0 solicitudes; `GET /tipos-accion` no lo trae.
  - `SalarioReconocidoEsquemaTests` (SQL directo con el rol de la app; helper `Sembrar` que crea persona, categoría, escala aprobada y una solicitud):
    - `acepta_los_cuatro_resultados_coherentes` (filas del §10: `Aumento 800000→840000 Compuesto→Compuesto`; `AumentoConTraslado 800000→1050000 Compuesto→Global` con `1020000/1060000/1050000`; `Congelado 800000→800000` con `1100000/1140000/1050000`; `Aumento 1000000→1050000 Global→Global`).
    - `rechaza_incoherencias`: `Congelado` con monto distinto, `Aumento` con monto igual, traslado `Global→Global`, `Aumento` con esquemas distintos, `Congelado` sin explicación → `23514`.
    - `una_sola_viva_por_escala_persona_categoria`: segunda fila → `23505` (`ux_salario_reconocido_escala_persona`); anulando la primera, la segunda entra.
    - `aplicada_no_se_edita`: aplicar funciona una vez; cambiar `monto_nuevo`, volver a aplicar o anular una aplicada → `23514`; anular una no aplicada funciona.
    - `rls_aisla_y_rechaza_escritura_cruzada` (B cuenta 0; insertar con `institucion_id` de A → `42501`); `no_cuelga_de_accion_de_otra_institucion` → `23503`; `la_app_no_puede_borrar` → `42501`.
- [ ] **Step 2:** correr `ReglasMovimientoTests`, `AccionesPersonalSolicitudTests` y `SalarioReconocidoEsquemaTests`; esperado: fallan o no compilan.
- [ ] **Step 3:** enums, entidad y configuración; desde `backend/`: `dotnet build`; `dotnet ef migrations add Inc38AccionEscala --context Gente360DbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`; `dotnet build`; `dotnet ef migrations add Inc38SalarioReconocido --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`; completar el SQL; agregar la tabla a `TablasSinSembrar`; endpoints.
- [ ] **Step 4:** correr las tres clases y luego `NoFugaTests` y `AccionesPersonalConfigTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(acciones-personal): clases de escala, estado pendiente de enviar y tabla de salario reconocido`.

### Task 4: Regla pura del resultado de cada persona (§7.2, casos del §10)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/ReglaAumentoEscala.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/ReglaAumentoEscalaTests.cs`

**Interfaces — Consumes:** `ResultadoAumento` (T3), `EsquemaSalarial`, `ClaseMovimiento` (T3).

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Escala;
/// MontoAnterior: salario reconocido en A-1 (base si Compuesto, global si Global). BaseNueva/GlobalNuevo: linea de la escala E.
/// PlusesAnterior/PlusesProyectado: componentes (porcentuales sobre la base anterior / nueva) + carrera; solo se exigen si se evalua el traslado.
public sealed record EntradaAumento(EsquemaSalarial Esquema, decimal MontoAnterior, decimal? BaseNueva, decimal? GlobalNuevo,
    bool EscalaAplicaGlobal, decimal? PlusesAnterior, decimal? PlusesProyectado);
public sealed record DecisionAumento(ResultadoAumento Resultado, ClaseMovimiento Clase, EsquemaSalarial EsquemaNuevo, decimal MontoNuevo,
    decimal? CompuestoAnterior, decimal? CompuestoProyectado, decimal? MontoGlobalCategoria);
public static class ReglaAumentoEscala
{
    /// True si hay que calcular el compuesto: Compuesto, la escala aplica global y la categoria tiene GlobalNuevo.
    public static bool EvaluaTraslado(EsquemaSalarial esquema, bool escalaAplicaGlobal, decimal? globalNuevo);
    /// Lanza ArgumentException si falta el monto que la rama necesita (el generador lo filtra antes).
    public static DecisionAumento Decidir(EntradaAumento e);
}
```

Regla (orden contractual): (1) `Global` → nuevo = `GlobalNuevo`; (2) `Compuesto` sin traslado → nuevo = `BaseNueva`; en ambas, nuevo `>` anterior → `Aumento`, si no `SinCambio` con nuevo = anterior (un monto menor no baja el salario; decisión del plan, no ocurre con aumentos no negativos salvo ajuste manual); (3) con traslado, `G = GlobalNuevo`, `compAnt = MontoAnterior + PlusesAnterior`, `compProy = BaseNueva + PlusesProyectado`: `compAnt > G` → `Congelado` (nuevo = anterior, Compuesto); `compProy < G` → `Aumento` (nuevo = `BaseNueva`); si no → `AumentoConTraslado` (Global, nuevo = `G`). `Aumento`/`AumentoConTraslado` → `ClaseMovimiento.AumentoEscala`; `SinCambio`/`Congelado` → `ActualizacionInformacion`. Montos a 2 decimales `AwayFromZero`. Las tres columnas de explicación solo se llenan en la rama (3).

- [ ] **Step 1: Pruebas que fallan** (base anterior `800000m`, `BaseNueva 840000m`, `GlobalNuevo 1050000m`, `EscalaAplicaGlobal = true`):
  - `caso_10_compuesto_con_pluses_100000_aumenta`: pluses `100000m`/`100000m` → `(Aumento, AumentoEscala, Compuesto, 840000m, 900000m, 940000m, 1050000m)`.
  - `caso_10_compuesto_con_pluses_220000_se_traslada`: `220000m` → `(AumentoConTraslado, AumentoEscala, Global, 1050000m, 1020000m, 1060000m, 1050000m)`.
  - `caso_10_compuesto_con_pluses_300000_se_congela`: `300000m` → `(Congelado, ActualizacionInformacion, Compuesto, 800000m, 1100000m, 1140000m, 1050000m)`.
  - `caso_10_global_aumenta`: `Global`, anterior `1000000m` → `(Aumento, AumentoEscala, Global, 1050000m, null, null, null)`.
  - `compuesto_igual_al_global_se_traslada`: pluses `250000m` (anterior 1 050 000 = G) → `AumentoConTraslado` (decisión 6 del diseño).
  - `proyectado_justo_bajo_el_global_aumenta`: pluses `209999.99m` → `Aumento`.
  - `porcentual_recalculado_cambia_el_proyectado`: `PlusesAnterior 200000m`, `PlusesProyectado 210000m` → proyectado `1050000m` → traslado.
  - `sin_salario_global_en_la_escala_usa_la_base`: `EscalaAplicaGlobal = false`, pluses `300000m` → `Aumento 840000m`, explicación nula.
  - `misma_base_es_SinCambio` y `global_igual_es_SinCambio`; `base_menor_no_baja_el_salario` → `SinCambio`, nuevo = anterior.
  - `redondeo_mitad_lejos_de_cero`: `BaseNueva 840000.005m` → `840000.01m`.
  - `EvaluaTraslado`: `(Compuesto, true, 1m)` true; `(Global, true, 1m)`, `(Compuesto, false, 1m)`, `(Compuesto, true, null)` false.
- [ ] **Step 2:** `--filter "FullyQualifiedName~ReglaAumentoEscalaTests"`; esperado: no compila.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr el filtro; esperado: verde.
- [ ] **Step 5:** commit `feat(planillas): regla del resultado de la accion de aumento por escala`.

### Task 5: `ISalarioReconocido` y la permanencia en la categoría (§7.1, §9)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/PermanenciaCategoria.cs`
- Create: `backend/src/Gente360.Dominio/Planillas/Escala/ISalarioReconocido.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/Escala/SalarioReconocidoLector.cs`
- Modify: `backend/src/Gente360.Api/Program.cs:145` (`AddScoped<ISalarioReconocido, SalarioReconocidoLector>()`)
- Test: `backend/tests/Gente360.Pruebas/Unidad/PermanenciaCategoriaTests.cs`, `backend/tests/Gente360.Pruebas/Planillas/SalarioReconocidoLectorTests.cs`
- Create: `backend/tests/Gente360.Pruebas/Planillas/SemillaAumentoEscala.cs` (montaje compartido de T5–T10)

**Interfaces — Consumes:** `ILineasEscala` (T2), `SalariosReconocidos` (T3), `PerfilesPago`, `Nombramientos`, `Plazas`.

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Escala;
public sealed record TramoNombramiento(long Id, DateOnly Desde, DateOnly? Hasta, long? CategoriaSalarialId);
public static class PermanenciaCategoria
{
    /// Inicio de la cadena de nombramientos consecutivos (Hasta del anterior == Desde del siguiente; Hasta es exclusivo) de la
    /// persona en la MISMA categoria que el nombramiento dado. Null si el nombramiento no esta en la lista o no tiene categoria.
    /// Si hay dos candidatos contiguos, gana el de mayor Id. Un dia de hueco corta la cadena (reingreso).
    public static DateOnly? Inicio(IReadOnlyList<TramoNombramiento> deLaPersona, long nombramientoId);
}
public enum OrigenSalarioReconocido { Accion, EscalaDePartida }
public sealed record SalarioBase(decimal Monto, EsquemaSalarial Esquema, OrigenSalarioReconocido Origen, long EscalaId, int EscalaNumero,
    DateOnly RigeDesde, long CategoriaSalarialId);
public interface ISalarioReconocido
{
    /// Base del nombramiento a la fecha (regla 7.1). Null: nombramiento inexistente, sin plaza o categoria, fecha anterior al inicio
    /// de la permanencia, o sin escala aprobada con esa categoria a la fecha de partida.
    Task<SalarioBase?> BaseAsync(long institucionId, long nombramientoId, DateOnly fecha, CancellationToken ct);
}
```

Algoritmo de `BaseAsync` (todo filtrado por institución además de la RLS; primero lo de `Gente360DbContext`, después lo de planillas):
1. Categoría del nombramiento = `plaza.CategoriaSalarialId` (la misma fuente que `FuenteInsumosGente360.cs:45`; decisión del plan, sin caer a la clase de puesto). Se leen todos los nombramientos de la persona con la categoría de su plaza y se calcula `inicio = PermanenciaCategoria.Inicio(...)`. `fecha < inicio` → null.
2. Regla 1: fila de `salario_reconocido` de esa persona y categoría con `aplicado_en` no nulo, `anulado_en` nulo, `inicio <= rige_desde <= fecha`, la de mayor `rige_desde` (y luego mayor `id`) → `(MontoNuevo, EsquemaNuevo, Accion, ...)`. El piso `rige_desde >= inicio` es decisión del plan: quien vuelve a una categoría parte de nuevo (§7.1, último párrafo).
3. Regla 2: `A1 = ILineasEscala.PrimeraAplicacionAsync`; `X = max(inicio, A1)`; línea `VigenteAsync(categoria, X)`. Esquema = perfil de pago aprobado que rige en `fecha` (`RigeEn`); sin perfil, el del tipo de la línea (`Global` → `Global`). Monto: `Global` → `MontoGlobal`; `Compuesto` → `MontoBase`; nulo → null.

`SemillaAumentoEscala` (helper de prueba, `SemillaInsumos` como base): institución con `planillas`; categoría `C` (`BaseMasPluses`, no profesional) con plaza por persona; escala 1 inicial aprobada en `A1 = 2027-01-01` con base `800000` y global `1000000`; escala 2 aprobada en `A2 = 2027-07-01` con 5 % y `aplica_salario_global` (base `840000`, global `1050000`) — por SQL con el rol de la app, respetando `Borrador → PorAprobar → Aprobada` con tres usuarios distintos; las cuatro personas del §10 (perfiles `Compuesto` ×3 y `Global` aprobados desde `A1`; componentes aprobados con `monto` fijo `100000`, `200000 + 20000`, `300000`; el plus de `200000` con concepto `PermiteSalarioGlobal = false`, el de `20000` con `true`); tipos de acción activos de las dos clases con una cadena de dos pasos (personas `Jefa` y `Rh`, con usuario y cédula); usuarios `Calc` (`planilla.ver`, `planilla.calcular`), `Ver` (`planilla.ver`) y `Admin` (administrador sin `planilla.*`).

- [ ] **Step 1: Pruebas que fallan.**
  - `PermanenciaCategoriaTests`: traslado contiguo en la misma categoría conserva el inicio; cambio de categoría reinicia; un día de hueco reinicia; prórroga contigua conserva; nombramiento sin categoría → null; id ausente → null.
  - `SalarioReconocidoLectorTests` (montaje `SemillaAumentoEscala`, servicio resuelto del alcance con `ContextoInstitucionPeticion.Establecer`):
    - `personal_actual_parte_de_la_escala_inicial`: persona 1 en `A2` → `(800000m, Compuesto, EscalaDePartida, escala 1)`; persona 4 → `(1000000m, Global, ...)`.
    - `antes_de_aplicar_devuelve_el_anterior`: con una fila de `salario_reconocido` **no aplicada** de la escala 2 (`840000`) → en `A2+10` sigue `800000m` (anti-objetivo 1).
    - `aplicada_rige_desde_su_fecha`: la misma fila aplicada: en `A2−1` `800000m`, en `A2` `840000m` con `Origen == Accion`; anulada no cuenta.
    - `traslado_en_la_misma_categoria_no_cambia_el_reconocido`: nombramiento nuevo contiguo en otra plaza de `C` desde `A2+30` → en `A2+40` sigue `840000m`.
    - `cambio_de_categoria_parte_de_la_escala_vigente_a_su_inicio`: nombramiento contiguo en categoría `D` desde `A2+30` → `MontoBase` de `D` en la escala 2.
    - `ingreso_despues_de_la_fecha_de_aplicacion_cobra_la_escala_de_su_dia`: persona nombrada en `A2+10` → `840000m`, sin acción (§10, último caso); en `A2+9` → null.
    - `sin_plaza_o_sin_categoria_es_null` y `otra_institucion_no_ve_nada`.
- [ ] **Step 2:** correr `PermanenciaCategoriaTests` y `SalarioReconocidoLectorTests`; esperado: no compila.
- [ ] **Step 3:** implementar y registrar.
- [ ] **Step 4:** correr ambos filtros; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): salario reconocido a una fecha, costura del motor`.

### Task 6: Generador de acciones de una escala (servicio)

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Planillas/AumentoEscala/GeneradorAccionesEscala.cs` (interfaz, tipos y clase)
- Create: `backend/src/Gente360.Infraestructura/Planillas/AumentoEscala/CompuestoPersona.cs`
- Modify: `backend/src/Gente360.Api/Program.cs:145` (`AddScoped<IGeneradorAccionesEscala, GeneradorAccionesEscala>()`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/GeneradorAccionesEscalaTests.cs`

**Interfaces — Consumes:** `IFuenteInsumos.NombramientosVigentesAsync`, `ISalarioReconocido.BaseAsync` (T5), `ILineasEscala.DeEscalaAsync` (T2), `ReglaAumentoEscala` (T4), `IEstructuraSalarial.PuestosAsync` y `CalculadorPlusPuesto.Calcular(tipo, valores, base, esquema, cantidad)` (Inc 34), `IReglasCarrera.ValorPuntoVigenteAsync(fecha, ct)`, `TransaccionCompartida.PlanillasAsync` (T1), `PermanenciaCategoria` (T5).

**Interfaces — Produces:**

```csharp
namespace Gente360.Infraestructura.Planillas.AumentoEscala;
public enum MotivoNoGenerada { SinTipoAccion, SinPerfilPago, SinPlaza, SinCategoria, CategoriaFueraDeEscala, EsquemaNoCalza,
    AccionAnteriorPendiente, CompuestoIncalculable }
public static class MotivosNoGenerada { public static string Codigo(MotivoNoGenerada m); public static string Mensaje(MotivoNoGenerada m); }
// codigos: sin_tipo_accion, sin_perfil_pago, sin_plaza, sin_categoria, categoria_fuera_de_escala, esquema_no_calza,
//          accion_anterior_pendiente, compuesto_incalculable (mensajes sin montos)
public sealed record EvaluacionNombramiento(long PersonaId, string Persona, long NombramientoId, long? CategoriaSalarialId,
    DecisionAumento? Decision, MotivoNoGenerada? Motivo, decimal? MontoAnterior, EsquemaSalarial? EsquemaAnterior);
public sealed record ResultadoGeneracion(int Generadas, int YaExistian, IReadOnlyList<EvaluacionNombramiento> NoGeneradas);
public sealed class EscalaNoGenerableException(string codigo, string mensaje) : Exception(mensaje) { public string Codigo { get; } = codigo; }
public interface IGeneradorAccionesEscala
{
    /// Evalua (sin escribir) los nombramientos vigentes en A que aun no tienen fila viva para la escala.
    Task<IReadOnlyList<EvaluacionNombramiento>> EvaluarAsync(long inst, long escalaId, CancellationToken ct);
    /// Crea las que faltan. Lanza EscalaNoGenerableException("escala_no_aprobada" | "escala_inicial").
    Task<ResultadoGeneracion> GenerarAsync(long inst, long escalaId, long actorUsuarioId, CancellationToken ct);
    /// Nombramientos vigentes en A, con permanencia anterior a A, sin fila viva para la escala (reporte de datos faltantes).
    Task<IReadOnlyList<(long PersonaId, long NombramientoId)>> SinAccionAsync(long inst, long escalaId, CancellationToken ct);
}
internal sealed class CompuestoPersona   // (decision del plan) suma de pluses para el traslado
{
    /// (PlusesAnterior, PlusesProyectado) en A; null si algun componente no se puede calcular.
    Task<(decimal Anterior, decimal Proyectado)?> PlusesAsync(long inst, long personaId, long plazaId, DateOnly a,
        decimal baseAnterior, decimal baseNueva, CancellationToken ct);
}
```

Evaluación de cada nombramiento vigente en `A` (escala `E` Aprobada con `EscalaBaseId` no nulo):
1. Se omite (sin motivo) si `PermanenciaCategoria.Inicio >= A`: entró en o después de `A` y ya cobra `E` (§7.1).
2. Motivos, en este orden: sin tipo activo de la clase que tocaría (`SinTipoAccion`; con varios activos de una clase se usa el de menor `Id`, decisión del plan); sin plaza; sin categoría; sin línea de la categoría en `E` (`CategoriaFueraDeEscala`); sin perfil aprobado que rija en `A` (`SinPerfilPago`); esquema que no calza (`EsquemaNoCalza`: categoría `Global` con persona `Compuesto`, o categoría `BaseMasPluses` con persona `Global` y línea sin `MontoGlobal`); fila viva no aplicada de **otra** escala de la persona (`AccionAnteriorPendiente`, decisión 5 del diseño).
3. `anterior = ISalarioReconocido.BaseAsync(nombramiento, A−1)`; si `EvaluaTraslado`, `CompuestoPersona.PlusesAsync`; null → `CompuestoIncalculable` (decisión del plan: sin compuesto confiable no se decide un traslado; solo puede ocurrir en escalas con salario global).
4. `ReglaAumentoEscala.Decidir`.

`CompuestoPersona` (diseño §7.2 y §12 «carrera»): componentes de `componente_persona` aprobados que rigen en `A` (`RigeEn(A)`), sin los de plus tipo `Puntos`; cada uno: `Monto` fijo si no es nulo; si no, `CalculadorPlusPuesto.Calcular(plus.Tipo, valores, base, EsquemaSalarial.Compuesto, componente.Cantidad)` con los valores de las columnas del plus en la plaza (`IEstructuraSalarial.PuestosAsync(inst, [plazaId], A)`, columnas con `Valor` no nulo → `ValorColumna`), una vez con la base anterior y otra con la nueva; un null → incalculable. Carrera vigente en `A`: novedades de `planilla.novedad_planilla` con `Origen == Carrera`, `Estado == Recibida`, `FechaRige <= A` de la persona; se agrupan por `reconocimientoId` de `DetalleJson` y se toma la de mayor `(FechaRige, Version, Id)`; si su `tipo` es `Baja` aporta 0; si no, `puntos × proporcion × valorPunto(A)` (`IReglasCarrera.ValorPuntoVigenteAsync(A)`; si hay carrera y no hay valor del punto → incalculable). Cada aporte redondeado y luego sumado.

Escritura de `GenerarAsync`: lecturas de `Gente360DbContext` primero; luego, **una transacción por acción** (decisión del plan: tamaño de lote 1, repetible) sobre `Gente360DbContext` con `TransaccionCompartida`: alta de `SolicitudAccionPersonal` (`Estado = PendienteEnviar`, `NivelActual = 0`, sin pasos de cadena, `EscalaNumero = E.Numero`, `FechaEfectiva = A`, puesto/clase/especialidad/unidad/jornada/condición/`VigenciaHastaDestino`/`PlazaIdDestino` copiados del nombramiento, `Justificacion = "Escala salarial n\u00famero {N}"`, `SolicitadoPor = actorUsuarioId` como proponente provisional — decisión del plan: el remitente lo reemplaza al enviar, T8) y de su `SalarioReconocido` (`GeneradoPor/En`, `RigeDesde = A`); commit. Un `23505` de `ux_salario_reconocido_escala_persona` → rollback y cuenta en `YaExistian`. Sin bitácora por acción (la pone el endpoint, T7).

- [ ] **Step 1: Pruebas que fallan** en `GeneradorAccionesEscalaTests` (montaje `SemillaAumentoEscala`; servicio del alcance):
  - `genera_las_cuatro_del_caso_10`: `GenerarAsync(escala 2)` → `Generadas == 4`; por SQL: 4 solicitudes `PendienteEnviar` con `escala_numero = 2`, 0 filas de `aprobacion_accion`, y filas con `(resultado, monto_anterior, monto_nuevo, esquema_nuevo)` = `(Aumento, 800000, 840000, Compuesto)`, `(AumentoConTraslado, 800000, 1050000, Global)`, `(Congelado, 800000, 800000, Compuesto)`, `(Aumento, 1000000, 1050000, Global)`; las clases de tipo son `AumentoEscala`, `AumentoEscala`, `ActualizacionInformacion`, `AumentoEscala`.
  - `generar_dos_veces_no_duplica`: segunda llamada → `Generadas == 0`, `YaExistian == 0`, siguen 4.
  - `la_escala_inicial_no_genera`: `GenerarAsync(escala 1)` → `EscalaNoGenerableException` con `Codigo == "escala_inicial"`; una escala `PorAprobar` → `"escala_no_aprobada"`.
  - `motivos_sin_montos`: persona sin perfil → `SinPerfilPago`; nombramiento sin plaza → `SinPlaza`; categoría fuera de `E` → `CategoriaFueraDeEscala`; persona `Global` en compuesta sin global → `EsquemaNoCalza`; sin tipo `ActualizacionInformacion` activo → la persona congelada sale `SinTipoAccion` y las otras sí se generan; ningún `Mensaje` contiene dígitos de monto.
  - `accion_anterior_pendiente_bloquea_la_nueva`: con la fila de la escala 2 sin aplicar, una escala 3 aprobada → esa persona `AccionAnteriorPendiente`.
  - `porcentual_y_carrera_entran_al_compuesto`: persona compuesta con un plus de porcentaje `10` en la plaza (reconocido sin monto, cantidad 1) y carrera de `17` puntos a `2273` (`38641`) → `CompuestoAnterior == 800000 + 80000 + 38641`, `CompuestoProyectado == 840000 + 84000 + 38641`.
  - `ingreso_en_la_fecha_de_aplicacion_se_omite` y `SinAccionAsync_lista_solo_a_quien_falta`.
  - `otra_institucion_no_genera_ni_ve` (B con su escala no ve ni toca las de A).
- [ ] **Step 2:** `--filter "FullyQualifiedName~GeneradorAccionesEscalaTests"`; esperado: no compila.
- [ ] **Step 3:** implementar y registrar.
- [ ] **Step 4:** correr el filtro; esperado: verde.
- [ ] **Step 5:** commit `feat(planillas): generador de acciones de personal de una escala aprobada`.

### Task 7: Endpoints de la escala, generación automática, aviso y datos faltantes

**Files:**
- Create: `backend/src/Gente360.Api/Seguridad/PlanillaReservada.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/ManualPuestosEstructuraSalarialEndpoints.cs:95-103` (`VeMontosAsync` delega en `PlanillaReservada`)
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasEscalasEndpoints.cs:44-61` (rutas), `:234-299` (generar tras aprobar)
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs:91` y `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs:86`, `:293`
- Modify: `backend/src/Gente360.Infraestructura/Planillas/ReporteDatosFaltantes.cs:21` (parámetro opcional `IGeneradorAccionesEscala? aumentos = null`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/AccionesEscalaApiTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/GeneradorEventosTests.cs`, `backend/tests/Gente360.Pruebas/Unidad/CatalogoTiposNotificacionTests.cs`, `backend/tests/Gente360.Pruebas/Planillas/DatosFaltantesTests.cs`

**Interfaces — Produces:**

```csharp
namespace Gente360.Api.Seguridad;
public static class PlanillaReservada
{
    /// Actor con institucion, IAutorizacion.Puede(actor, "planilla", accion) (sin bypass) y modulo planillas activo.
    public static Task<bool> PuedeAsync(HttpContext http, string accion, CancellationToken ct);
}
// PlanillasEscalasEndpoints (JSON camelCase; montos como texto "0.00")
public sealed record AvanceAccionesDto(int Generadas, int PendientesEnviar, int EnFirma, int PendientesAplicar, int Aplicadas, int Anuladas);
public sealed record AccionEscalaDto(long AccionId, long PersonaId, string Persona, long NombramientoId, string Clase, string Resultado,
    string EstadoAccion, string EsquemaAnterior, string EsquemaNuevo, string MontoAnterior, string MontoNuevo, string? CompuestoAnterior,
    string? CompuestoProyectado, string? MontoGlobalCategoria, DateOnly RigeDesde, DateTimeOffset? AplicadoEn, DateTimeOffset? AnuladoEn, string? Motivo);
public sealed record NoGeneradaDto(long PersonaId, string Persona, long NombramientoId, string Motivo, string Mensaje);
public sealed record AccionesEscalaDto(long EscalaId, int Numero, bool Generable, AvanceAccionesDto Avance,
    IReadOnlyList<AccionEscalaDto> Acciones, IReadOnlyList<NoGeneradaDto> NoGeneradas);
public sealed record GeneracionDto(int Generadas, int YaExistian, int NoGeneradas);
```

Rutas (dentro de `/planillas`, que ya exige autenticación, módulo y `planilla.ver`):
- `GET /planillas/escalas/{id:long}/acciones` en `planillas` directo (no en el grupo `ver` de configurar/revisar) → `AccionesEscalaDto`; 404 si no existe. `EnFirma` cuenta `Solicitada + EnAprobacion + EnFirma`; `Motivo` = `MotivoRechazo` de la acción; `Generable = Aprobada && EscalaBaseId != null`; `NoGeneradas` = `EvaluarAsync` con motivo.
- `POST /planillas/escalas/{id:long}/acciones/generar` en un grupo `RequierePermiso(RecursosReservados.Planilla, "calcular")` → 200 `GeneracionDto`; 404; `EscalaNoGenerableException` → `409 { codigo, mensaje }`. Tras el resultado, si `Generadas > 0`: `bitacora.Registrar("escala_acciones_generadas", "escala_salarial", id, JSON { escalaId, numero, cantidad }, ct)`.
- Generación automática (diseño §7.3): en `ResolverAsync`, después del commit, de la bitácora y del copiador, si se aprobó y `EscalaBaseId != null`: `GenerarAsync(inst, id, actor.Id)` con la misma bitácora; cualquier excepción (salvo cancelación) se registra con `LogError` y la respuesta sigue 200.
- Aviso: catálogo `new("acciones_pendientes_enviar_firmar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "calcular")], SoloCorreo)`; mapa `["escala_acciones_generadas"] = ["acciones_pendientes_enviar_firmar"]`; plantilla título `"Acciones de personal pendientes de enviar a firmar"`, cuerpo `$"Se generaron {cantidad} acciones de personal de la escala n\u00famero {numero}; est\u00e1n pendientes de enviar a firmar."`, ruta `"/acciones-personal/seguimiento"` (helper `CantidadAcciones(json)` junto a `NumeroEscala`).
- Datos faltantes (§7.3): con la escala aprobada vigente a la fecha no inicial, cada `SinAccionAsync` → `DatoFaltante("sin_accion_de_escala", SeveridadDato.Alerta, personaId, nombre, "La persona no tiene acci\u00f3n de personal de la escala n\u00famero N.", nombramientoId)` (Alerta: se calcula con el reconocido anterior; decisión del plan).

- [ ] **Step 1: Pruebas que fallan.**
  - `AccionesEscalaApiTests` (montaje `SemillaAumentoEscala`; la escala 2 se aprueba por HTTP con step-up como en `EscalaPuntaAPuntaTests`):
    - `aprobar_genera_y_la_pestana_muestra_avance_y_montos`: tras aprobar, `GET .../acciones` con `Ver` → `avance.generadas == 4`, `pendientesEnviar == 4`, la fila de la persona 2 con `resultado == "AumentoConTraslado"`, `montoNuevo == "1050000.00"`, `compuestoAnterior == "1020000.00"`.
    - `falla_al_generar_no_revierte_la_aprobacion`: `ConfigureTestServices` registra un `IGeneradorAccionesEscala` que lanza → aprobar 200, escala `Aprobada`, 0 acciones; luego, con el real, `POST .../generar` → `generadas == 4`.
    - `generar_en_paralelo_no_duplica`: 6 `POST .../generar` con `Task.WhenAll` → todas 200, `sum(generadas) == 4`, 4 filas vivas (Review Focus 2).
    - `generar_exige_planilla_calcular`: `Ver` → 403; `Admin` → 403; escala inicial → 409 `escala_inicial`.
    - `no_generadas_con_motivo`: persona sin perfil → `noGeneradas[0].motivo == "sin_perfil_pago"`.
    - `bitacora_y_aviso_sin_montos`: una sola fila `escala_acciones_generadas` con `cantidad == 4`; ninguna bitácora del incremento contiene `"840000"`, `"1050000"` ni `"800000"`; tras `GenerarEventosAsync`, `Calc` recibe una notificación `acciones_pendientes_enviar_firmar` con cuerpo `"Se generaron 4 acciones de personal de la escala n\u00famero 2; est\u00e1n pendientes de enviar a firmar."` y `Ver` no la recibe.
    - `otra_institucion_404`.
  - `CatalogoTiposNotificacionTests.Acciones_pendientes_van_a_quien_calcula_planilla`.
  - `DatosFaltantesTests.persona_sin_accion_de_la_escala_vigente_es_alerta`: escala 2 aprobada sin generar, fecha `A2+5` → un `sin_accion_de_escala` por persona; tras generar, ninguno.
- [ ] **Step 2:** correr, uno tras otro, `AccionesEscalaApiTests`, `CatalogoTiposNotificacionTests`, `GeneradorEventosTests` y `DatosFaltantesTests`; esperado: fallan las nuevas.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr los mismos cuatro filtros y además `EscalasApiTests` y `EstructuraSalarialApiTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): acciones de la escala, generacion tras aprobar y aviso de pendientes`.

### Task 8: Enviar a firmar (por clave), índice y detalle

**Files:**
- Create: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/CadenaEnvio.cs`
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ISolicitudAccionPersonalRepositorio.cs` (`ItemBandejaAccion` + métodos nuevos)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs:90-116` (bandeja con clase), `:295-312` (cancelar), métodos nuevos
- Modify: `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs:30-42` (DTO), `:118-138` (índice), `:140-171` (detalle), `:173-186` (cancelar), ruta `POST /enviar`
- Test: `backend/tests/Gente360.Pruebas/Unidad/AccionesPersonal/CadenaEnvioTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/AccionesEscalaEnvioTests.cs`

**Interfaces — Consumes:** `PlanillaReservada.PuedeAsync` (T7), `IDelegacionRepositorio.VigentesDeDeleganteAsync(inst, deleganteId, fecha, ct)` (Inc 21), `SalariosReconocidos` (T3).

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Expediente.AccionesPersonal;
public sealed record PasoEnvio(int Orden, long AprobadorPersonaId);
public enum ConflictoEnvio { Ninguno, SinPasos, RemitenteEnCadena, DestinatarioEnCadena }
public static class CadenaEnvio
{
    /// Sustituye por su suplente (si lo hay y no es remitente ni destinatario) a todo aprobador que sea el remitente o la persona
    /// destinataria; si alguno queda sin sustituto, devuelve el conflicto (remitente primero). Deduplica (orden, aprobador).
    public static (IReadOnlyList<PasoEnvio> Pasos, ConflictoEnvio Conflicto) Resolver(IReadOnlyList<PasoEnvio> pasosTipo,
        long? remitentePersonaId, long destinatarioPersonaId, IReadOnlyDictionary<long, long> suplentes);
}
public record ItemBandejaAccion(..., DateTimeOffset FechaCreacion, ClaseMovimiento Clase);   // se agrega Clase al final
// ISolicitudAccionPersonalRepositorio
Task<IReadOnlyList<PasoEnvio>> PasosDelTipoAsync(long inst, long tipoAccionId, CancellationToken ct = default);
/// PendienteEnviar -> EnAprobacion (solicitudFirmaId nulo) o EnFirma; snapshot de pasos; SolicitadoPor = usuarioId; false si ya no esta PendienteEnviar.
Task<bool> EnviarAsync(long inst, long id, IReadOnlyList<PasoEnvio> pasos, long usuarioId, long? solicitudFirmaId, CancellationToken ct = default);
// AccionesPersonalEndpoints
public sealed record IdsAcciones(IReadOnlyList<long>? Ids);
public sealed record EnvioOk(long Id, string Estado);
public sealed record EnvioFallido(long Id, string Codigo, string Mensaje);
public sealed record ResultadoEnvio(IReadOnlyList<EnvioOk> Enviadas, IReadOnlyList<EnvioFallido> NoEnviadas);
public sealed record SalarioAccionDto(int EscalaNumero, string Resultado, string EsquemaAnterior, string EsquemaNuevo, string MontoAnterior,
    string MontoNuevo, DateOnly RigeDesde, DateTimeOffset? AplicadoEn);
// SolicitudDto suma al final: string? ClaseMovimiento = null, int? EscalaNumero = null
// DetalleFirmaDto suma al final: SalarioAccionDto? Salario = null
```

Reglas:
- `POST /acciones-personal/enviar` cuerpo `{ ids }` (1 a 200, sin repetidos; si no, `ValidationProblem` en `ids`). Exige `PlanillaReservada.PuedeAsync(http, "calcular")` → si no, 403. Por cada id, en orden ascendente y cada uno en su transacción: no existe o no es de clase salarial → `no_encontrada`; no está `PendienteEnviar` → `estado_invalido`; pasos del tipo vacíos → `sin_pasos`; suplentes = delegaciones vigentes hoy (`IReloj.HoyCR()`) del remitente y de la destinataria si están en la cadena, con alcance `Todos` o `PorTramite` igual a `"accion_personal"` (decisión del plan: hoy la cadena de acciones no aplica delegaciones; solo se usan para resolver este conflicto); conflicto → `remitente_en_cadena` / `destinatario_en_cadena` con mensaje «...use otro remitente o registre una delegaci\u00f3n de aprobaci\u00f3n.»; la acción queda `PendienteEnviar` con ese mensaje en `MotivoRechazo`. Sin RÚBRICA: `EnviarAsync(..., solicitudFirmaId: null)` (bitácora `"accion_personal_propuesta"` con `{ escalaNumero, pasos }`, `MotivoRechazo = null`). Con RÚBRICA lo completa T10. 200 `ResultadoEnvio`.
- Índice `GET /acciones-personal?estado=PendienteEnviar`: con `planilla.calcular` lista todas las `PendienteEnviar` de la institución; si no, el comportamiento actual. `SolicitudDto` lleva `ClaseMovimiento` y `EscalaNumero`, **nunca montos**.
- Detalle `GET /acciones-personal/{id}`: además de proponente, admin y aprobadores, lo ve quien tiene `planilla.calcular` si la acción es salarial. `Salario` solo para clases salariales y solo si `PlanillaReservada.PuedeAsync(http, "ver")` o el actor es aprobador de la cadena.
- Cancelar: `CancelarAsync` admite `EnAprobacion` o `PendienteEnviar`; una `PendienteEnviar` la cancela quien tiene `planilla.calcular`. La anulación de la fila la agrega T9.

- [ ] **Step 1: Pruebas que fallan.**
  - `CadenaEnvioTests`: sin conflicto devuelve los pasos; remitente en paso 2 con suplente → sustituido; sin suplente → `RemitenteEnCadena`; destinataria en la cadena → `DestinatarioEnCadena`; suplente que es la destinataria → conflicto; lista vacía → `SinPasos`; sustitución que repite aprobador en el mismo orden → un solo paso.
  - `AccionesEscalaEnvioTests` (montaje `SemillaAumentoEscala` + `GenerarAsync`):
    - `enviar_pasa_a_aprobacion_con_snapshot_y_remitente`: `Calc` envía las 4 → `enviadas.Count == 4`, estado `EnAprobacion`, 2 pasos por acción, `solicitadoPor == Calc`; la bandeja de `Jefa` las trae con `clase == "AumentoEscala"` o `"ActualizacionInformacion"`.
    - `remitente_en_la_cadena_no_se_envia`: remitente cuya persona es `Rh` → `noEnviadas` con `codigo == "remitente_en_cadena"`; siguen `PendienteEnviar` con el motivo; con una delegación vigente `Rh → Suplente` (`Todos`) → se envía y el paso 2 es `Suplente`.
    - `destinatario_en_cadena_no_se_envia`: la persona 1 es `Jefa` → `destinatario_en_cadena`.
    - `enviar_exige_planilla_calcular`: `Ver` y `Admin` → 403; id de otra institución → `no_encontrada`; reenviar → `estado_invalido`; 201 ids → 400.
    - `indice_sin_planilla_ver_no_lleva_montos`: `Admin` lista → la acción aparece con `escalaNumero == 2` y el texto de la respuesta no contiene `"840000"` ni `"1050000"`; su detalle trae `salario == null`; con `Ver` (y siendo proponente o aprobador) el detalle trae `salario.montoNuevo == "840000.00"`.
    - `pendientes_de_enviar_las_ve_quien_calcula`: `?estado=PendienteEnviar` con `Calc` → 4; con un usuario sin `planilla.calcular` → solo las suyas (0).
    - `cancelar_una_pendiente_de_enviar`: `Calc` cancela → 204 y `Cancelada`.
- [ ] **Step 2:** correr `CadenaEnvioTests` y `AccionesEscalaEnvioTests`; esperado: no compilan.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr esos dos y luego `AccionesPersonalSolicitudTests`, `AccionesPersonalAprobacionTests` y `EquipoPendientesTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(acciones-personal): enviar a firmar en lote las acciones de escala`.

### Task 9: Aplicación atómica, traslado a global y aprobación en lote

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Planillas/AumentoEscala/AplicacionSalarioReconocido.cs`
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ISolicitudAccionPersonalRepositorio.cs:6-8` (resultados nuevos)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs:16` (dependencia opcional), `:123-164` (`AprobarAsync`), `:166-191`, `:295-312`, `:377-403`, `:438-455` (anular), `:207-290` (`AplicarAsync`), `:463-491` (`IntentarAplicarAsync`), `:517-529` (`MotivoConflicto`)
- Modify: `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs:411-425` (`Elegibilidad`), `:427-454` (`Finalizar`), ruta `POST /aprobar-lote`
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorEventos.cs:36` (`["accion_personal_salario_aplicado"] = ["accion_personal_resuelta"]`)
- Modify: `backend/src/Gente360.Api/Program.cs:204` (`AddScoped<IAplicacionSalarioReconocido, AplicacionSalarioReconocido>()`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/AccionesEscalaAplicacionTests.cs`

**Interfaces — Consumes:** `TransaccionCompartida` y `BloqueosPlanilla` (T1), `SalariosReconocidos` (T3), `ISalarioReconocido` (T5, en pruebas), `EnviarAsync` (T8), `IVerificadorStepUp.VerificarAsync(http, actor, inst, entidad, entidadId, ct)`, `ConceptoVersion.VigenteEn`.

**Interfaces — Produces:**

```csharp
// ResultadoResolucionAccion suma al final:
//   SalarioReconocidoNoEncontradoAlAplicar, CategoriaCambiadaAlAplicar, TrasladoGlobalConflictoAlAplicar, MismaPersonaAlAplicar
namespace Gente360.Infraestructura.Planillas.AumentoEscala;
public interface IAplicacionSalarioReconocido
{
    /// Requiere transaccion abierta en general. No crea nombramiento. Bitacora accion_personal_salario_aplicado (ids, sin montos).
    Task<ResultadoResolucionAccion> AplicarAsync(Gente360DbContext general, long inst, SolicitudAccionPersonal sol, long? usuarioId, CancellationToken ct);
    /// Anula (anulado_en) la fila viva no aplicada de la accion; no hace nada si no hay.
    Task AnularAsync(Gente360DbContext general, long inst, long accionId, CancellationToken ct);
    /// Tras aplicar un movimiento: cancela las acciones salariales vivas no aplicadas (salvo EnFirma) de la persona en otra categoria y anula sus filas.
    Task CancelarPorCambioCategoriaAsync(Gente360DbContext general, long inst, long personaId, long? categoriaNueva, long? usuarioId, CancellationToken ct);
}
// SolicitudAccionPersonalRepositorio(Gente360DbContext db, IRevisionPorMovimiento? revisionCarrera = null, IAplicacionSalarioReconocido? salarial = null)
// AccionesPersonalEndpoints
public sealed record LoteItem(long Id, string Codigo, string? Estado);   // Codigo: aprobada | no_encontrada | clase_no_admitida | no_es_aprobador | estado_invalido | misma_persona
public sealed record ResultadoLote(IReadOnlyList<LoteItem> Resultados);
```

`AplicarAsync` (salarial), pasos y orden de bloqueos (diseño §12): (1) `planillas = TransaccionCompartida.PlanillasAsync(general)`; (2) `BloqueosPlanilla.BloquearPersonaAsync`; (3) fila por `accion_id` `FOR UPDATE` (no hay o anulada → `SalarioReconocidoNoEncontradoAlAplicar`; ya aplicada → `EstadoInvalido`); (4) el nombramiento más reciente de la persona con `VigenciaDesde <= max(rige_desde, hoyCR)`: ninguno → `SinVigenteAlAplicar`; categoría de su plaza distinta de la de la fila → `CategoriaCambiadaAlAplicar`; (5) solo `AumentoConTraslado`: `propuesto_por = sol.SolicitadoPor`; `resuelto_por` = usuario del último firmante (paso de mayor `(Orden, AprobadorPersonaId)`: su `ResueltoPor` si existe —clave—; si no, el usuario activo de menor id cuya `PersonaId` es la de ese paso —RÚBRICA—); nulo, igual al proponente o cuya persona es la destinataria → `MismaPersonaAlAplicar`. Luego `SELECT ... FROM planilla.componente_persona WHERE ... estado = 'Aprobado' AND (vigente_hasta IS NULL OR vigente_hasta > rige) ORDER BY id FOR UPDATE` y el perfil aprobado que rige en `rige_desde` `FOR UPDATE`. Se cierran (`vigente_hasta = rige_desde`) los componentes cuyo concepto, en la versión aprobada vigente en `rige_desde`, tiene `PermiteSalarioGlobal = false` o cuyo plus no tiene concepto (diseño §11 bis 2; los compatibles siguen) y el perfil `Compuesto`; si alguno de ellos empieza en o después de `rige_desde` o ya tiene fin, o el perfil no es `Compuesto` → `TrasladoGlobalConflictoAlAplicar` sin escribir. Después se inserta `PerfilPago { Esquema = Global, VigenteDesde = rige_desde, Estado = Aprobado, PropuestoPor, ResueltoPor, PropuestoEn = ResueltoEn = ahora, Respaldo = "Acci\u00f3n de personal AP-{id}" }`. (6) `UPDATE ... SET aplicado_en, aplicado_por WHERE accion_id = ... AND aplicado_en IS NULL AND anulado_en IS NULL`. (7) `SaveChangesAsync`; `PostgresException` `23514` de `ck_*_dos_personas` o del trigger `impedir_resolver_propio` → `MismaPersonaAlAplicar`; otro `23514`/`23P01` → `TrasladoGlobalConflictoAlAplicar`. (8) bitácora `"accion_personal_salario_aplicado"` con `{ salarioReconocidoId, escalaId, resultado, componentesCerrados, perfilId }`.

Cambios en el repositorio:
- `AplicarAsync` (privado) lee la clase del tipo: salarial → delega en `salarial.AplicarAsync` (sin nombramiento ni `NombramientoResultanteId` ni revisión de carrera); si no, el camino actual y, tras guardar el nombramiento nuevo, `salarial?.CancelarPorCambioCategoriaAsync(db, inst, sol.PersonaId, plaza.CategoriaSalarialId, usuarioId, ct)`.
- `AprobarAsync`, último nivel, clase salarial: marca el paso `Aprobado`, deja la acción `FirmadaPendienteAplicar` y hace commit; luego `IntentarAplicarAsync(inst, id, usuarioId, null, FirmadaPendienteAplicar)`; si no se resuelve, `MarcarPendienteAplicarAsync`. Devuelve `Resuelta` (la aprobación quedó; el detalle dice si se aplicó). Así, si algo choca, la acción queda `FirmadaPendienteAplicar` y se reintenta con «Aplicar» (§7.4).
- `IntentarAplicarAsync`: `CategoriaCambiadaAlAplicar` → en transacción limpia la acción pasa a `Cancelada` con `MotivoRechazo = "La persona cambi\u00f3 de categor\u00eda salarial; la acci\u00f3n se anul\u00f3."` y su fila se anula (bitácora `"accion_personal_cancelada"`).
- `RechazarAsync`, `RechazarEnFirmaAsync`, `CerrarFirmaNoCompletadaAsync`, `CancelarAsync`: en la misma transacción, `salarial?.AnularAsync(db, inst, id, ct)`.
- `MotivoConflicto` y `Finalizar` con textos para los cuatro resultados nuevos.

Lote `POST /acciones-personal/aprobar-lote` cuerpo `{ ids }` (1 a 50, sin repetidos): un solo `stepUp.VerificarAsync(http, actor, inst, "accion_personal_lote", ids.Min(), ct)`; luego, por id ascendente: no existe → `no_encontrada`; clase no salarial → `clase_no_admitida`; el actor no es aprobador **del nivel actual** (sin bypass de administración en el lote) → `no_es_aprobador`; no `EnAprobacion` → `estado_invalido`; proponente o persona destinataria → `misma_persona`; si no, `AprobarAsync` → `aprobada` con el estado resultante. `Elegibilidad` (aprobar uno) agrega para clases salariales: actor cuya persona es la destinataria → 409.

- [ ] **Step 1: Pruebas que fallan** en `AccionesEscalaAplicacionTests` (montaje `SemillaAumentoEscala` + generar + enviar por `Calc`):
  - `caso_diez_de_punta_a_punta`: antes de aprobar, `ISalarioReconocido.BaseAsync(.., A2)` = `800000`, `800000`, `800000`, `1000000`; `Jefa` y `Rh` aprueban cada una (`POST /{id}/aprobar` con step-up) → las 4 `Aprobada`; después: persona 1 `(840000, Compuesto)` y sus componentes siguen abiertos; persona 2 `(1050000, Global)`, perfil `Compuesto` con `vigente_hasta == A2`, perfil `Global` aprobado desde `A2` con `propuesto_por == Calc` y `resuelto_por == RhUsuario`, el componente de `200000` con `vigente_hasta == A2` y el de `20000` abierto; persona 3 `(800000, Compuesto)`; persona 4 `(1050000, Global)`; ninguna acción tiene `nombramiento_resultante_id` y no hay nombramientos nuevos.
  - `quien_envio_no_aprueba`: `Calc` con persona en la cadena de un tipo distinto intenta aprobar → 409 (separación de deberes) y por lote → `misma_persona`.
  - `traslado_con_plus_que_empieza_en_la_fecha_queda_pendiente_sin_escribir`: componente incompatible aprobado desde `A2` → tras el último paso la acción queda `FirmadaPendienteAplicar` con motivo; la fila sigue sin `aplicado_en`; perfiles y componentes sin cambios; ninguna respuesta 500; corregido (se cierra el componente fuera) `POST /{id}/aplicar` → `Aprobada` (Review Focus 1).
  - `rechazar_anula_la_fila_y_se_puede_regenerar`: rechazo de la persona 1 → fila con `anulado_en`; `GenerarAsync` vuelve a crearle una; `BaseAsync` sigue `800000`.
  - `ascenso_con_accion_pendiente_la_cancela_y_anula_su_fila`: con la acción de la persona 1 `EnAprobacion`, se aplica un ascenso (acción `Ascenso` normal) a una plaza de categoría `D` → la de escala queda `Cancelada` con el motivo y su fila anulada; `BaseAsync` del nombramiento nuevo = base de `D` en la escala 2 (Review Focus 3). Un traslado en la misma categoría no la cancela y al aprobarse se aplica.
  - `lote_mixto_aprueba_las_elegibles_y_reporta_las_demas`: `Jefa` aprueba por lote `[p1, p2, accionAscensoNoSalarial, idDeOtraInstitucion]` con un step-up → `aprobada`, `aprobada`, `clase_no_admitida`, `no_encontrada`; sin cabeceras de step-up → 400 `step_up_requerido` y nada cambia; ninguna 500 (Review Focus 5).
  - `lote_no_admite_al_que_no_es_aprobador_del_nivel`: `Rh` en el nivel 1 → `no_es_aprobador`.
  - `bitacora_de_aplicacion_sin_montos`: filas `accion_personal_salario_aplicado`; ninguna contiene `"1050000"` ni `"840000"`.
  - `otra_institucion_no_aplica_ni_ve`.
- [ ] **Step 2:** `--filter "FullyQualifiedName~AccionesEscalaAplicacionTests"`; esperado: fallan.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr `AccionesEscalaAplicacionTests`, luego `AccionesPersonalAprobacionTests`, `AccionCierreTests`, `AccionPlazaTests`, `SustitucionTests` y `ComponentePersonaTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(acciones-personal): aplicar el salario reconocido y el traslado a global en una transaccion`.

### Task 10: RÚBRICA — resolución salarial en PDF y archivo confidencial

**Files:**
- Modify: `backend/src/Gente360.Dominio/Firma/EnumsFirma.cs:4` (`TipoFirma.ResolucionAccionSalarial`)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/IGeneradorResolucionAccionPdf.cs` (datos y método nuevos)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/GeneradorResolucionAccionPdf.cs` (dos plantillas)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/CierreResolucionAccion.cs` (clase `CierreResolucionAccionSalarial` en el mismo archivo)
- Modify: `backend/src/Gente360.Infraestructura/Firma/TiposDocumentalesFirma.cs:15-36` y `backend/src/Gente360.Infraestructura/Firma/AlmacenDocumentoFirmado.cs:29`
- Modify: `backend/src/Gente360.Api/Program.cs:223` (registro del cierre nuevo)
- Modify: `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs` (rama RÚBRICA del `POST /enviar`)
- Modify: `backend/src/Gente360.Dominio/Expediente/AccionesPersonal/ISolicitudAccionPersonalRepositorio.cs` (`FirmantesAsync`)
- Test: `backend/tests/Gente360.Pruebas/Unidad/GeneradorResolucionAccionTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/AccionesEscalaFirmaTests.cs`

**Interfaces — Produces:**

```csharp
public enum TipoFirma { ConstanciaOficial, ResolucionAccion, ManualPuesto, ResolucionCarrera, ResolucionAccionSalarial }
public sealed record DatosResolucionSalarial(string InstitucionNombre, string NumeroAccion, string PersonaNombreCompleto, string? Puesto,
    string? Clase, string? Unidad, ClaseMovimiento ClaseMovimiento, string ResultadoTexto, int EscalaNumero, DateOnly RigeDesde,
    string EsquemaAnterior, string EsquemaNuevo, decimal MontoAnterior, decimal MontoNuevo, string? Justificacion,
    IReadOnlyList<FirmanteResolucion> Firmantes);
// IGeneradorResolucionAccionPdf
byte[] GenerarSalarial(DatosResolucionSalarial datos);   // AumentoEscala -> plantilla de aumento; ActualizacionInformacion -> de actualizacion
// ISolicitudAccionPersonalRepositorio
Task<IReadOnlyList<FirmanteCadena>> FirmantesAsync(long inst, IReadOnlyList<PasoEnvio> pasos, CancellationToken ct = default);
public sealed class CierreResolucionAccionSalarial(ISolicitudAccionPersonalRepositorio repo) : ICierreFirma  // Tipo = ResolucionAccionSalarial; delega como CierreResolucionAccion
```

Reglas:
- Envío con `Rubrica:Habilitado`, por acción, sin persistir nada hasta tener el paquete: pasos resueltos (T8) → `FirmantesAsync` (sin cédula → `sin_cedula`) → `PrepararFirmaAsync` para los nombres → montos de su fila de `salario_reconocido` → `GenerarSalarial` → `IClienteRubrica.CrearPaqueteAsync` (`ErrorRubricaException` → `rubrica_error`, la acción sigue `PendienteEnviar`) → `firmas.CrearEnviadaAsync` con `Tipo = ResolucionAccionSalarial`, `EntidadTipo = "accion_personal"` → `EnviarAsync(..., solicitudFirmaId)` (bitácora `"accion_personal_en_firma"`, que avisa a la cadena); si devuelve false, `MarcarCanceladaAsync` del paquete y `estado_invalido`. Con RÚBRICA cada acción es un documento y se firma allá (§7.4): no hay aprobación en lote.
- Archivo: `TiposDocumentalesFirma.Codigo(ResolucionAccionSalarial) = "resolucion-accion-salarial-firmada"` («Resoluci\u00f3n salarial de acci\u00f3n de personal firmada»); `AlmacenDocumentoFirmado` guarda con `NivelConfidencialidad.Confidencial` cuando el tipo es `ResolucionAccionSalarial` (la compuerta de confidencialidad del Inc 18 hace el resto). Por clave no se genera PDF, como hoy en toda acción (decisión del plan; ver reporte).
- Cierre: `CerrarFirmaCompletadaAsync` ya aplica por `IntentarAplicarAsync` → rama salarial (T9), sin usuario (`usuarioId` nulo, `aplicado_por` nulo).

- [ ] **Step 1: Pruebas que fallan.**
  - `GeneradorResolucionAccionTests.Generar_salarial_aumento_y_actualizacion_devuelven_pdf`: las dos clases → `%PDF` y más de 1024 bytes.
  - `AccionesEscalaFirmaTests` (fábrica con `ClienteRubricaFalsoAccion` como en `AccionFirmaFlujoTests`, montaje `SemillaAumentoEscala`):
    - `enviar_con_rubrica_crea_un_paquete_por_accion_y_queda_en_firma`: 4 paquetes, 4 `SolicitudFirma` con `tipo == ResolucionAccionSalarial`, estado `EnFirma`.
    - `rubrica_caida_deja_pendiente_de_enviar`: el falso lanza `ErrorRubricaException(502)` → `rubrica_error`, siguen `PendienteEnviar`, 0 `SolicitudFirma`.
    - `cierre_rubrica_aplica_en_los_dos_esquemas_sin_usuario`: se resuelve `ICierreFirma` del alcance (sin `HttpContext`, con `ContextoInstitucionPeticion.Establecer`) y se cierra la de la persona 2 → `Aprobada`, `resolucion_documento_id` ligado, fila aplicada con `aplicado_por` nulo, perfil `Global` con `resuelto_por` = usuario de `Rh`; el `Documento` archivado es `confidencial` (Review Focus 4).
    - `firmante_sin_usuario_queda_pendiente`: `Rh` sin usuario → `FirmadaPendienteAplicar` con el motivo de `MismaPersonaAlAplicar`; nada escrito en `planilla`.
- [ ] **Step 2:** correr `GeneradorResolucionAccionTests` y `AccionesEscalaFirmaTests`; esperado: fallan.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr esos dos y luego `AccionFirmaFlujoTests`, `AccionCierreTests` y `ConstanciaOficialFlujoTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(acciones-personal): resolucion salarial firmada en RUBRICA y archivada como confidencial`.

### Task 11: Frontend — escala, índice de acciones y bandeja

**Files:**
- Modify: `frontend/src/app/core/api/planillas.api.ts:148-170` (tipos) y `:295-306` (métodos)
- Modify: `frontend/src/app/core/api/acciones-personal.api.ts:5-49` (tipos) y `:71-80` (métodos)
- Modify: `frontend/src/app/features/planillas/escala-detalle.ts:113`, `:145` y `escala-detalle.html:17`, `:76-81` (global en compuestas; pestañas)
- Create: `frontend/src/app/features/planillas/escala-acciones.ts`, `escala-acciones.html`, `escala-acciones.spec.ts`
- Modify: `frontend/src/app/features/planillas/escala-detalle.spec.ts`
- Modify: `frontend/src/app/features/acciones-personal/seguimiento.ts`, `seguimiento.html`, `bandeja.ts`, `bandeja.html`, `proponer.ts` (sin cambios de lista: el backend ya filtra)
- Test: `frontend/src/app/features/acciones-personal/flujo-acciones.spec.ts`, `configuracion-tipos-accion.spec.ts`

**Interfaces — Consumes:** los DTO de T7, T8 y T9 en camelCase.

**Interfaces — Produces:**

```ts
// acciones-personal.api.ts
export type ClaseMovimiento = 'Traslado' | 'Ascenso' | 'Reasignacion' | 'CambioJornada' | 'CambioCondicion' | 'Prorroga' | 'AumentoEscala' | 'ActualizacionInformacion';
export type EstadoSolicitudAccion = ... | 'PendienteEnviar';
export const CLASES_SALARIALES: ClaseMovimiento[] = ['AumentoEscala', 'ActualizacionInformacion'];
// CLASES_MOVIMIENTO suma { valor: 'AumentoEscala', texto: 'Aumento por escala' } y { valor: 'ActualizacionInformacion', texto: 'Actualizaci\u00f3n de informaci\u00f3n' }
export interface SalarioAccion { escalaNumero: number; resultado: string; esquemaAnterior: string; esquemaNuevo: string; montoAnterior: string; montoNuevo: string; rigeDesde: string; aplicadoEn: string | null }
// SolicitudAccion suma claseMovimiento?: ClaseMovimiento | null; escalaNumero?: number | null.  DetalleAccion suma salario?: SalarioAccion | null.  ItemBandejaAccion suma clase: ClaseMovimiento
export interface ResultadoEnvio { enviadas: { id: number; estado: string }[]; noEnviadas: { id: number; codigo: string; mensaje: string }[] }
export interface ResultadoLote { resultados: { id: number; codigo: string; estado: string | null }[] }
enviar(ids: number[]): Promise<ResultadoEnvio>            // POST /acciones-personal/enviar { ids }
aprobarLote(ids: number[]): Promise<ResultadoLote>        // stepUp.post /acciones-personal/aprobar-lote { ids }
// planillas.api.ts
export interface AccionesEscala { escalaId: number; numero: number; generable: boolean; avance: { generadas: number; pendientesEnviar: number; enFirma: number; pendientesAplicar: number; aplicadas: number; anuladas: number }; acciones: AccionEscala[]; noGeneradas: { personaId: number; persona: string; nombramientoId: number; motivo: string; mensaje: string }[] }
export interface AccionEscala { accionId: number; personaId: number; persona: string; nombramientoId: number; clase: string; resultado: string; estadoAccion: string; esquemaAnterior: string; esquemaNuevo: string; montoAnterior: string; montoNuevo: string; compuestoAnterior: string | null; compuestoProyectado: string | null; montoGlobalCategoria: string | null; rigeDesde: string; aplicadoEn: string | null; anuladoEn: string | null; motivo: string | null }
accionesEscala(id: number): Promise<AccionesEscala>                 // GET /planillas/escalas/{id}/acciones
generarAccionesEscala(id: number): Promise<{ generadas: number; yaExistian: number; noGeneradas: number }>  // POST .../acciones/generar
```

Pantallas:
- Detalle de la escala: el campo «Global nuevo» es editable en toda línea de borrador y `ajustarLinea` envía `montoGlobal` para ambos tipos (vacío → `null`). Pestañas (`role="tablist"`) «Categorías» y, solo con estado `Aprobada`, «Acciones de personal», que monta `<g360-escala-acciones [escalaId]="e.id" />`.
- `EscalaAccionesComponent` (`g360-escala-acciones`, `input.required<number>()`): carga `accionesEscala`; muestra el avance (seis cifras), la tabla por persona (persona, clase, resultado, estado, esquema anterior → nuevo, monto anterior → nuevo con `colones` de `escala-detalle.ts`, motivo) y la de no generadas (persona, mensaje). Botón «Generar acciones» solo si `generable` y `auth.tienePermiso('planilla.calcular')`; al terminar recarga y muestra «Se generaron N acciones.». Textos de resultado: `Aumento` «Aumento», `AumentoConTraslado` «Aumento con traslado a salario global», `SinCambio` «Sin cambio», `Congelado` «Congelado (compuesto mayor que el global)».
- Seguimiento (índice): con `planilla.calcular`, filtro «Pendientes de enviar» (`listar('PendienteEnviar')`), casilla por fila `PendienteEnviar` y botón «Enviar a firmar» (`enviar(ids)`); muestra cuántas se enviaron y el `mensaje` de cada no enviada; columna «Escala» (`escalaNumero` o raya). El detalle muestra el bloque «Salario» solo si `salario` llega (anterior, nuevo, esquema, rige desde); nunca montos en la tabla.
- Bandeja: casilla solo en filas de `CLASES_SALARIALES`; «Aprobar seleccionadas» llama `aprobarLote` (una confirmación de clave) y lista los códigos no aprobados.

- [ ] **Step 1: Specs que fallan.**
  - `escala-detalle.spec.ts`: `en_borrador_el_global_de_una_compuesta_es_editable_y_se_envia` (cuerpo `{ montoBase: 840000, montoGlobal: 1050000 }`; vacío → `montoGlobal: null`); `la_pestana_de_acciones_solo_en_aprobada`.
  - `escala-acciones.spec.ts`: `muestra_avance_lista_y_no_generadas` (respuesta con la persona 2 `AumentoConTraslado`, `"1050000.00"` → aparece «Aumento con traslado a salario global»); `generar_exige_planilla_calcular_y_recarga` (`POST .../acciones/generar` y luego `GET`); `error_de_carga_se_muestra`.
  - `flujo-acciones.spec.ts`: `Seguimiento_pendientes_de_enviar_y_enviar_a_firmar` (con `planilla.calcular`: `GET ?estado=PendienteEnviar`, marcar dos, `POST /acciones-personal/enviar` con `{ ids: [11, 12] }`, muestra el `mensaje` de una no enviada); `Seguimiento_sin_planilla_calcular_no_ofrece_el_filtro`; `Seguimiento_muestra_la_columna_escala_y_el_bloque_salario_solo_si_llega`; `Bandeja_aprueba_en_lote_solo_clases_salariales` (casillas solo en las dos filas salariales; `POST /acciones-personal/aprobar-lote` con `{ ids: [21, 22] }` vía step-up).
  - `configuracion-tipos-accion.spec.ts`: `ofrece_las_dos_clases_de_escala`.
- [ ] **Step 2:** `npx ng test --no-watch --isolate --include "src/app/features/planillas/escala-*.spec.ts"` y `npx ng test --no-watch --isolate --include "src/app/features/acciones-personal/**/*.spec.ts"`; esperado: fallan las nuevas.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** los mismos dos comandos; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): pestana de acciones de la escala, envio a firmar y aprobacion en lote`.

### Task 12: Cierre

**Files:** ninguno nuevo; solo correcciones si algo de abajo falla.

- [ ] **Step 1: Modelo sin cambios pendientes.** Desde `backend/`, tras `dotnet build`: `dotnet ef migrations has-pending-model-changes --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura` y lo mismo con `--context Gente360DbContext`. Esperado en ambos: «No changes have been made to the model since the last migration.»
- [ ] **Step 2: Pruebas backend filtradas, una tras otra** (cada una con `-- xUnit.MaxParallelThreads=2`): `TransaccionCompartidaTests`, `ArmadoEscalaTests`, `EscalasApiTests`, `EscalaPuntaAPuntaTests`, `ReglasMovimientoTests`, `SalarioReconocidoEsquemaTests`, `ReglaAumentoEscalaTests`, `PermanenciaCategoriaTests`, `SalarioReconocidoLectorTests`, `GeneradorAccionesEscalaTests`, `AccionesEscalaApiTests`, `CadenaEnvioTests`, `AccionesEscalaEnvioTests`, `AccionesEscalaAplicacionTests`, `AccionesEscalaFirmaTests`, `GeneradorResolucionAccionTests`, `AccionesPersonalSolicitudTests`, `AccionesPersonalAprobacionTests`, `AccionesPersonalConfigTests`, `AccionFirmaFlujoTests`, `AccionCierreTests`, `AccionPlazaTests`, `ComponentePersonaTests`, `DatosFaltantesTests`, `GeneradorEventosTests`, `CatalogoTiposNotificacionTests`, `NoFugaTests`, `EstructuraSalarialTests`. Esperado: verdes.
- [ ] **Step 3: Encoding.** En los `.cs` y `.ts` tocados (`git diff --name-only feat/estructura-salarial-inc34...`), buscar `[áéíóúñÁÉÍÓÚÑ¿¡]` fuera de comentarios. Esperado: ninguna en literales.
- [ ] **Step 4: Frontend completo.** Desde `frontend/`: `npx ng test --no-watch --isolate` y `npm run build`. Esperado: verdes y sin error de presupuesto.
- [ ] **Step 5:** si hubo correcciones, commit `chore(planillas): cierre del Inc 38`. No hacer push ni abrir PR: lo decide el coordinador. Recordar al coordinador avisar a la sesión del Inc 35 (diseño §9): la base sale de `ISalarioReconocido.BaseAsync`, no de `IEscalaSalarial`.

---

## Mapa diseño → tareas

| Diseño | Tarea |
| --- | --- |
| §2.1, §7.2, §10 (tabla) | T4 (regla), T6 (generación), T9 (de punta a punta) |
| §2.2, §7.3 aviso, §7.4 envío | T7, T8, T10 |
| §2.3, §7.1, §9 | T5 |
| §2.4, §7.4 aplicación, §11 bis 2 | T1, T9 |
| §2.5, §8 pestaña | T7, T11 |
| §6.1 | T3 |
| §6.2 | T3 |
| §6.3 | T2, T11 |
| §7.3 repetible, inicial, motivos, `sin_accion_de_escala`, sigue a la persona | T6, T7, T9 |
| §7.4 rechazo/cancelación anula | T8, T9 |
| §8 rutas y permisos | T7, T8, T9 |
| §8 PDF confidencial | T10 |
| §4 anti-objetivos | ver «Review Focus» |
