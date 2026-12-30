# Estructura Salarial Legal (Inc 34) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Guardar por puesto el valor de cada plus asignado (con vigencia e historial), calcular su monto con una regla única reutilizable por el motor, y activar la pestaña «Estructura salarial legal» del Manual de Puestos.

**Architecture:** Una tabla nueva `planilla.valor_plus_puesto` (fila por asignación, columna y vigencia) y un calculador puro en Dominio. Un servicio `IEstructuraSalarial` lee plaza/clase/categoría de `Gente360DbContext`, la base de `IEscalaSalarial` y los valores de `PlanillasDbContext`. Los montos se capturan bajo `/planillas` (permiso reservado `planilla.configurar`) y se leen bajo `/manual-puestos` con reserva: sin `planilla.ver` los campos de monto viajan en null.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql, PostgreSQL 17 con RLS, xUnit + Testcontainers (`postgres:17-alpine`), Angular 22 (standalone + signals), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-29-estructura-salarial-inc34-design.md`. Sobre él manda `docs/superpowers/specs/2026-12-28-unificacion-nomina-planillas-design.md`. Las dudas que dejó el diseño ya están resueltas: ver «Resoluciones del coordinador», al final; el diseño fue ajustado para decir lo mismo.

## Global Constraints

- Multi-institución con RLS nativo: `institucion_id` + política `aislamiento_institucion` + GRANT a `gente360_app`; `ENABLE ROW LEVEL SECURITY` sin FORCE; nunca DELETE a `gente360_app` en tablas de `planilla`. Texto de la política, igual al de las migraciones vecinas: `USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`.
- Dos DbContext; la tabla nueva va en `PlanillasDbContext` (esquema `planilla`, migraciones en `Migraciones/Planillas/`). Todo `dotnet ef` se corre desde `backend/`, compilando antes, y lleva `--context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`. El SQL de RLS/CHECK/EXCLUDE/trigger va dentro de la migración con `migrationBuilder.Sql`.
- Nombre de la migración: `Inc34ValorPlusPuesto`. Tablas y columnas en snake_case.
- Pruebas backend: xUnit + Testcontainers, patrón `class X(PostgresFixture pg) : IClassFixture<PostgresFixture>`. Correr siempre filtrado por clase y con dos hilos: `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~<Clase>" -- xUnit.MaxParallelThreads=2`. NO correr la suite completa ni dos filtros a la vez (la máquina es compartida).
- Encoding: en literales de C# y en `.ts` (strings y templates con backticks) NO van tildes ni eñe literales: usar `\uXXXX`. En `.html` externos, entidades HTML. En `.md`, `.json` y comentarios XML sí van tildes. Mensajes de commit sin tildes.
- Angular 22: `@if` / `@for`, signals, nunca `[(ngModel)]`.
- Bitácora con `IBitacoraServicio.Registrar(...)` después del commit, solo ids y códigos, nunca montos, valores ni nombres de personas; las acciones como literales completos en la llamada (sin concatenar ni interpolar).
- Toda tabla nueva con `institucion_id` se declara en `NoFugaTests.TablasSinSembrar`.
- No agregar MFA. No crear permisos nuevos. No fabricar datos de producción.
- Permisos (diseño §5.5 y §5.6): leer la pestaña = `manual-puestos.ver`; ver montos = `planilla.ver` con el módulo `planillas` activo, evaluado a mano y **sin bypass de administración**; capturar o cerrar valores = `planilla.configurar` dentro del grupo `/planillas`. En `/planillas` nunca usar `RequiereAdminInstitucion`, `RequierePermisoEscritura` ni `EsAdminInstitucion`.
- Vigencia de `valor_plus_puesto`: la misma convención que los insumos (`InsumoPropuesto`): `vigente_hasta` es **exclusivo**, rango `[vigente_desde, vigente_hasta)`. Un valor rige en la fecha F si `vigente_desde <= F` y (`vigente_hasta` nulo o `F < vigente_hasta`). Un valor con `vigente_hasta == vigente_desde` está **anulado**: rango vacío, nunca rige y no choca con el `EXCLUDE`.
- Bloqueos sobre `valor_plus_puesto`: todo escritor que cierra o crea filas (captura, retiro del plus del puesto, guardado de estructura) bloquea primero las filas abiertas afectadas en orden de `id` (`SELECT id FROM planilla.valor_plus_puesto WHERE ... AND vigente_hasta IS NULL ORDER BY id FOR UPDATE`) y después actualiza. Sin reintento ante `40P01`.
- Montos y números viajan en JSON como texto con punto decimal (convención de `PlanillasComponentesEndpoints`); los montos de salida con dos decimales (`"812500.00"`). Enums como texto.
- Redondeo: cada aporte a 2 decimales con `MidpointRounding.AwayFromZero`, y luego se suman. El porcentaje es siempre sobre el salario base.
- La base se lee solo de `IEscalaSalarial`. Nunca `categoria_salarial.salario_base` ni `plaza.monto_base`.
- Una conexión a la vez: lo de `Gente360DbContext` se lee antes de abrir la transacción en `PlanillasDbContext`.
- Frontend: pruebas con `npx ng test --no-watch --isolate` (por spec: `--include <ruta>`) y `npm run build`, desde `frontend/`. El CSS por componente tiene tope de 8 kB (`anyComponentStyle`): reutilizar las clases globales (`tbl`, `chip`, `nota`, `mp-fondo`, `mp-caja`, `mp-acc`).
- Cada commit termina con `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`. No commitear `appsettings.Development*`, `*.bak*`, `*.broken*`.

## Review Focus

1. Valor con «Rige desde» futuro cuando hoy se retira el plus del puesto o la columna: el cierre automático no debe violar `vigente_hasta >= vigente_desde` ni responder 500; el valor queda anulado (T5, `retirar_con_valor_futuro_lo_anula`).
2. Dos capturas simultáneas de la misma columna: queda un solo valor abierto y ninguna responde 500 (T5, `capturas_simultaneas_dejan_un_solo_valor_abierto`).
3. Número con formato local (`"1.250.000,50"`, `"65,5"`, `" "`): 400 `valor_invalido`; nunca se guarda un número distinto del que la persona quiso escribir (T5, `numero_con_formato_local_se_rechaza`).
4. Intercambiar el orden de dos columnas que conservan su `id`: el índice único parcial por `orden` no debe tumbar el guardado (T1, `Estructura_intercambia_el_orden_de_dos_columnas`).
5. Puesto sin categoría, plus sin columnas en su estructura y clase sin plazas: la pestaña responde 200 y muestra el estado, no un error (T4 `sin_categoria_ni_en_plaza_ni_en_clase`, T6 `plus_sin_columnas_y_clase_sin_plazas`, T7 `plus_sin_estructura_muestra_aviso`).

---

### Task 1: Estructura del plus con diff por `id` (deuda §8.2)

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasPlusesEndpoints.cs:46` (`ColumnaEntrada`) y `:215-283` (`GuardarEstructuraAsync`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/PlusesTests.cs`
- Modify: `frontend/src/app/core/api/planillas.api.ts:93` (`ColumnaEstructura`)
- Modify: `frontend/src/app/features/planillas/pluses.ts` (`ColumnaEdit`, `abrirEstructura`, `guardarEstructura`) y `pluses.html:154` (select `es-tipo-N`)
- Test: `frontend/src/app/features/planillas/pluses.spec.ts`

**Interfaces — Produces:**

```csharp
public sealed record ColumnaEntrada(long? Id, string? Nombre, string? TipoDato);
```

```ts
export interface ColumnaEstructura { id?: number; nombre: string; tipoDato: TipoDatoColumna }
```

Reglas (diseño §5.4 y §5.6 «Diff de estructura»):
- Con `id`: se actualizan nombre y orden. Sin `id`: se crea. Vigentes ausentes del cuerpo: `retirada_en = ahora`. El orden es la posición en el arreglo.
- `id` que no es una columna vigente de este plus (de otro plus, de otra institución o ya retirada) → `Results.BadRequest(new { codigo = "columna_no_vigente", mensaje })`. `id` repetido en el cuerpo → error de validación en `columnas[i].id`, junto con los demás del 400 acumulado.
- `tipoDato` distinto del guardado en una columna con `id` → `Results.BadRequest(new { codigo = "tipo_dato_inmutable", mensaje })`. Ambas comprobaciones van dentro de la transacción, después del `FOR UPDATE` del plus, y antes de escribir.
- Orden de escritura dentro de la transacción, para no chocar con `ux_columna_estructura_plus_orden` (único parcial, y `orden >= 0` por CHECK, así que no sirven órdenes negativos): (1) retirar las ausentes; (2) sumar 1000 al `orden` de las conservadas en una sola sentencia; (3) fijar nombre y orden final de cada conservada; (4) insertar las nuevas.
- Bitácora: se conserva el literal `"plus_estructura_actualizada"`; el detalle pasa a `{ codigo, columnas, creadas, retiradas }` (solo cuentas).
- Frontend: `ColumnaEdit` lleva `id?: number`; `abrirEstructura` lo copia y `guardarEstructura` lo envía solo si existe. El select de tipo de dato queda deshabilitado en las columnas con `id`, con el texto de ayuda «Para cambiar el tipo, quite la columna y agregue otra.» (en `.html`, con entidades).

- [ ] **Step 1: Pruebas que fallan** en `PlusesTests` (usar `Escenario`, `Crear` y `Url` existentes; ampliar el `ColumnaDto` privado si hace falta):
  - `Estructura_con_id_conserva_la_columna_y_actualiza_nombre_y_orden`: crear `A` (Numerico) y `B` (Texto); `PUT` con `[{id: B.Id, nombre: "B2", tipoDato: "Texto"}, {id: A.Id, nombre: "A", tipoDato: "Numerico"}]` → 200; `Columnas.Select(c => c.Id)` es `[B.Id, A.Id]`, nombres `["B2", "A"]`, orden `[0, 1]`; por SQL: 2 vigentes y 0 retiradas.
  - `Estructura_mezcla_conservar_crear_y_retirar`: con `A`, `B`, `C`; `PUT [{id: C.Id, ...}, {nombre: "D", tipoDato: "Monetario"}]` → vigentes: `C.Id` y un id nuevo; por SQL 2 retiradas.
  - `Estructura_intercambia_el_orden_de_dos_columnas`: `PUT [{id: B.Id}, {id: A.Id}]` y de nuevo `[{id: A.Id}, {id: B.Id}]` → 200 ambas.
  - `Estructura_cambiar_el_tipo_de_dato_con_id_da_400`: cuerpo con `codigo == "tipo_dato_inmutable"`; la columna sigue igual.
  - `Estructura_con_id_ajeno_o_retirado_da_400`: `id` de una columna de otro plus, y `id` de una columna ya retirada → `codigo == "columna_no_vigente"`; nada cambia.
  - `Estructura_con_id_repetido_da_400` (validación).
- [ ] **Step 2:** `--filter "FullyQualifiedName~PlusesTests"`; esperado: las seis nuevas fallan, las anteriores siguen verdes.
- [ ] **Step 3:** implementar en `GuardarEstructuraAsync`.
- [ ] **Step 4:** correr el filtro `PlusesTests`; esperado: todo verde (incluidas `Estructura_reemplaza_el_conjunto_completo` y `Reemplazar_la_estructura_retira_las_columnas_sin_borrarlas`, que envían sin `id`).
- [ ] **Step 5: Specs que fallan** en `pluses.spec.ts`:
  - Ajustar `guardar_envia_la_lista_completa_de_columnas_al_api`: el cuerpo esperado es `{ columnas: [{ id: 5, nombre: 'Monto por a\u00f1o', tipoDato: 'Monetario' }, { nombre: 'Tope', tipoDato: 'MontoOPorcentaje' }] }`.
  - `una_columna_guardada_no_deja_cambiar_el_tipo_de_dato`: `#es-tipo-0` está `disabled`; tras «Agregar columna», `#es-tipo-1` no.
  - `mover_una_columna_conserva_su_id`: bajar la columna 0 y guardar → el `id: 5` viaja en la posición 1.
- [ ] **Step 6:** `npx ng test --no-watch --isolate --include src/app/features/planillas/pluses.spec.ts`; rojo, implementar, verde.
- [ ] **Step 7:** commit `feat(planillas): la estructura del plus se guarda por id de columna`.

### Task 2: Tabla `planilla.valor_plus_puesto`

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Pluses/ValorPlusPuesto.cs` (entidad y enum `ModoValor`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs:204` y `:220` (clave alterna en `ColumnaEstructuraPlus` y `PlusPuesto`), DbSet y configuración nuevos
- Create: `backend/src/Gente360.Infraestructura/Migraciones/Planillas/<ts>_Inc34ValorPlusPuesto.cs`
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs:326` (agregar `"planilla.valor_plus_puesto"`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/ValorPlusPuestoEsquemaTests.cs`

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Pluses;
public enum ModoValor { Monto, Porcentaje }
public class ValorPlusPuesto { long Id; long InstitucionId; long PlusPuestoId; long ColumnaId;
    ModoValor? Modo; decimal? ValorNumero; string? ValorTexto;
    DateOnly VigenteDesde; DateOnly? VigenteHasta;           // VigenteHasta EXCLUSIVO; igual a VigenteDesde = anulado
    long RegistradoPor; DateTimeOffset RegistradoEn; long? CerradoPor; DateTimeOffset? CerradoEn; }
// PlanillasDbContext
public DbSet<ValorPlusPuesto> ValoresPlusPuesto => Set<ValorPlusPuesto>();
```

Esquema (diseño §7.1):
- EF: `e.HasAlternateKey(x => new { x.Id, x.InstitucionId })` en `ColumnaEstructuraPlus` y `PlusPuesto` (la misma migración crea `AK_columna_estructura_plus_id_institucion_id` y `AK_plus_puesto_id_institucion_id`). `ValorPlusPuesto`: tabla `valor_plus_puesto`, `id` identity always, `modo` `varchar(12)` con `HasConversion<string>()`, `valor_numero numeric(18,4)`, `valor_texto varchar(200)`; FK compuestas `fk_valor_plus_puesto_asignacion` (`plus_puesto_id, institucion_id`) y `fk_valor_plus_puesto_columna` (`columna_id, institucion_id`), ambas `Restrict`; índice `ix_valor_plus_puesto_asignacion` en `(institucion_id, plus_puesto_id)`.
- SQL en la migración:
  - `fk_valor_plus_puesto_institucion` → `public.institucion (id)`.
  - `ck_valor_plus_puesto_un_valor`: `(valor_numero IS NULL) <> (valor_texto IS NULL)`.
  - `ck_valor_plus_puesto_texto`: `valor_texto IS NULL OR (btrim(valor_texto) <> '' AND char_length(valor_texto) <= 200)`.
  - `ck_valor_plus_puesto_modo`: `modo IS NULL OR (modo IN ('Monto', 'Porcentaje') AND valor_numero IS NOT NULL)`.
  - `ck_valor_plus_puesto_porcentaje`: `modo IS DISTINCT FROM 'Porcentaje' OR (valor_numero > 0 AND valor_numero <= 100)`.
  - `ck_valor_plus_puesto_vigencia`: `vigente_hasta IS NULL OR vigente_hasta >= vigente_desde`.
  - `ck_valor_plus_puesto_cierre`: `vigente_hasta`, `cerrado_por` y `cerrado_en` son los tres nulos o los tres no nulos.
  - `ex_valor_plus_puesto_sin_solape EXCLUDE USING gist (institucion_id WITH =, plus_puesto_id WITH =, columna_id WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&)` (un rango vacío, el del valor anulado, no se traslapa con nada).
  - Función `planilla.proteger_valor_plus_puesto()` + trigger `tr_valor_plus_puesto_inmutable BEFORE UPDATE`: rechaza con `USING ERRCODE = 'check_violation'` todo cambio que no sea pasar `vigente_hasta`, `cerrado_por` y `cerrado_en` de nulo a valor.
  - `ENABLE ROW LEVEL SECURITY`, política `aislamiento_institucion`, `GRANT SELECT, INSERT, UPDATE ... TO gente360_app`.
  - `Down`: borra tabla, función y las dos claves alternas.
- La coherencia valor↔`TipoDato` y «la columna es del plus de la asignación» no van en la BD: las valida el servicio (T5).

- [ ] **Step 1: Pruebas que fallan** en `ValorPlusPuestoEsquemaTests` (SQL directo con el rol de la app; helpers `ConexionApp`, `InsertarPlus` y `NuevaPlaza` copiados de `ResolucionesTests`; uno nuevo `Sembrar` que inserta plus, columna y `plus_puesto` y devuelve sus ids):
  - `dos_valores_traslapados_los_rechaza_la_bd` → `SqlState == "23P01"` y `ConstraintName == "ex_valor_plus_puesto_sin_solape"` (caso 3 del diseño); un valor con `vigente_hasta = 2027-02-01` y otro con `vigente_desde = 2027-02-01` se aceptan (fin exclusivo).
  - `un_valor_anulado_no_choca_con_otro`: fila con `vigente_desde = vigente_hasta = 2027-03-01` (cerrada) y otra abierta desde `2027-01-01` en la misma columna → ambas entran.
  - `exactamente_un_valor_y_modo_coherente` → `23514` con número y texto a la vez, con ninguno, y con `modo` junto a texto.
  - `porcentaje_solo_entre_cero_y_cien` → `0` y `100.0001` dan `23514`; `100` y `0.0001` entran.
  - `vigente_hasta_anterior_al_inicio_se_rechaza` → `23514`.
  - `una_fila_solo_admite_cerrarse` → cambiar `valor_numero` o `vigente_desde` da `23514`; cerrar (los tres campos) funciona una vez; volver a cambiar `vigente_hasta` da `23514`.
  - `rls_aisla_lectura_y_rechaza_escritura_cruzada` → la institución B cuenta 0 filas de A; insertar desde B con `institucion_id` de A da `42501` (caso 9).
  - `no_cuelga_de_asignacion_ni_columna_de_otra_institucion` → `23503`.
  - `la_app_no_puede_borrar` → `DELETE` da `42501`.
- [ ] **Step 2:** `--filter "FullyQualifiedName~ValorPlusPuestoEsquemaTests"`; esperado: no compila.
- [ ] **Step 3:** entidad y configuración; `dotnet build`; `dotnet ef migrations add Inc34ValorPlusPuesto --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`; completar el SQL; agregar la tabla a `TablasSinSembrar`.
- [ ] **Step 4:** correr `ValorPlusPuestoEsquemaTests` y luego `NoFugaTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): tabla de valores de plus por puesto con vigencia`.

### Task 3: `CalculadorPlusPuesto` (puro)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Pluses/CalculadorPlusPuesto.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/CalculadorPlusPuestoTests.cs`

**Interfaces — Consumes:** `ModoValor` (T2), `TipoPlus`, `TipoDatoColumna`, `Gente360.Dominio.Planillas.Insumos.EsquemaSalarial` (`Compuesto`, `Global`).

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Pluses;
public enum EstadoPlusPuesto { Calculado, SinValores, SinEscala, SegunPersona, SegunCarrera, NoAplicaSalarioGlobal, SoloInformativo }
/// Valor vigente de una columna vigente. Numero es null solo en columnas Texto.
public sealed record ValorColumna(TipoDatoColumna TipoDato, ModoValor? Modo, decimal? Numero);
public sealed record ResultadoPlusPuesto(EstadoPlusPuesto Estado, decimal? MontoFijo, decimal? MontoPorUnidad);
public static class CalculadorPlusPuesto
{
    public static ResultadoPlusPuesto Calcular(TipoPlus tipo, IReadOnlyList<ValorColumna> valores, decimal? salarioBase, EsquemaSalarial? esquema);
    /// Monto para una persona: MontoFijo + MontoPorUnidad × cantidad, a 2 decimales. Null si el estado no es Calculado ni SegunPersona.
    public static decimal? Calcular(TipoPlus tipo, IReadOnlyList<ValorColumna> valores, decimal? salarioBase, EsquemaSalarial? esquema, decimal cantidad);
}
```

Regla (diseño §5.2 y §5.6); el orden de las comprobaciones es parte del contrato:
1. `esquema == Global` → `NoAplicaSalarioGlobal`, sin montos (también para `Puntos`).
2. `tipo == Puntos` → `SegunCarrera`, sin montos.
3. `valores` vacío → `SinValores`.
4. Alguna columna en modo `Porcentaje` (`MontoOPorcentaje` o `CantidadDeMontoOPorcentaje`) y `salarioBase` null → `SinEscala`, sin ningún monto parcial.
5. Aporte fijo = suma de `Monetario` y `MontoOPorcentaje`; por unidad = suma de `CantidadDeMontoOPorcentaje`. Cada aporte es el número (modo `Monto` o `Monetario`) o `base × porcentaje / 100`, redondeado a 2 decimales `AwayFromZero` antes de sumar.
6. Hay columnas de aporte fijo → `Calculado` con `MontoFijo` y, si hay por unidad, `MontoPorUnidad`. Solo por unidad → `SegunPersona` con `MontoPorUnidad`. Solo `Numerico`/`Texto` → `SoloInformativo`, con `MontoFijo` y `MontoPorUnidad` nulos (no suma al total).

- [ ] **Step 1: Pruebas que fallan** (un `[Fact]` cada una, con estos valores):
  - `porcentaje_sobre_la_base`: base `1_250_000m`, `MontoOPorcentaje` en `Porcentaje` `65m`, `Compuesto` → `(Calculado, 812_500.00m, null)` (caso 1).
  - `porcentaje_sin_base_es_SinEscala`: lo mismo con base `null` → `(SinEscala, null, null)` (caso 1).
  - `sin_base_no_hay_monto_parcial`: `Monetario 50_000m` + `MontoOPorcentaje Porcentaje 10m`, base `null` → `(SinEscala, null, null)`.
  - `solo_por_unidad_es_SegunPersona`: `CantidadDeMontoOPorcentaje Monto 18_000m` → `(SegunPersona, null, 18_000m)`; con `cantidad: 7m` → `126_000m` (caso 2).
  - `mixto_es_Calculado_con_los_dos_montos`: `Monetario 25_000m` + `CantidadDeMontoOPorcentaje Porcentaje 1.5m`, base `1_000_000m` → `(Calculado, 25_000m, 15_000m)`; con `cantidad: 3m` → `70_000m`.
  - `cada_aporte_se_redondea_antes_de_sumar`: base `100m`, dos columnas `MontoOPorcentaje Porcentaje 0.125m` → `MontoFijo == 0.26m` (0.13 + 0.13; con redondeo bancario o sumando antes daría 0.24 o 0.25).
  - `numerico_y_texto_no_aportan`: `Monetario 10_000m` + `Numerico 99m` + `Texto` → `(Calculado, 10_000m, null)`.
  - `solo_informativas_es_SoloInformativo`: `Numerico 99m` + `Texto` → `(SoloInformativo, null, null)`.
  - `sin_valores`: lista vacía → `(SinValores, null, null)`.
  - `puntos_es_SegunCarrera` (con valores en la lista) y `global_es_NoAplicaSalarioGlobal` (con `Anios` y con `Puntos`): sin montos (caso 8).
  - `monto_para_la_persona_es_null_si_no_se_puede_calcular`: `SinEscala`, `SinValores`, `SegunCarrera`, `NoAplicaSalarioGlobal` y `SoloInformativo` con `cantidad: 1m` → `null`.
- [ ] **Step 2:** `--filter "FullyQualifiedName~CalculadorPlusPuestoTests"`; esperado: no compila.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr el filtro; esperado: verde.
- [ ] **Step 5:** commit `feat(planillas): calculador puro del monto de un plus en el puesto`.

### Task 4: Servicio `IEstructuraSalarial` (lectura, costura del Inc 35)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Pluses/IEstructuraSalarial.cs`
- Create: `backend/src/Gente360.Infraestructura/Planillas/EstructuraSalarial.cs`
- Modify: `backend/src/Gente360.Api/Program.cs:138` (registrar junto a `IEscalaSalarial`: `AddScoped<IEstructuraSalarial, EstructuraSalarial>()`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/EstructuraSalarialTests.cs`

**Interfaces — Consumes:** `CalculadorPlusPuesto`, `ResultadoPlusPuesto`, `ValorColumna` (T3); `ValoresPlusPuesto` (T2); `IEscalaSalarial.MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct)`.

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.Planillas.Pluses;
public enum EstadoBase { Disponible, SinCategoria, SinEscala }
/// Esquema: el de la escala; sin escala, el del Tipo de la categoría; null solo sin categoría. Monto solo si Estado == Disponible.
public sealed record BasePuesto(EstadoBase Estado, long? CategoriaSalarialId, EsquemaSalarial? Esquema, decimal? Monto);
public sealed record ValorVigente(long Id, ModoValor? Modo, decimal? Numero, string? Texto, DateOnly VigenteDesde, DateOnly? VigenteHasta);
public sealed record ColumnaDelPlus(long ColumnaId, string Nombre, TipoDatoColumna TipoDato, int Orden, ValorVigente? Valor);
public sealed record PlusDelPuesto(long PlusPuestoId, long PlusId, string Codigo, string Nombre, TipoPlus Tipo,
    DateOnly AsignadoDesde, IReadOnlyList<ColumnaDelPlus> Columnas, ResultadoPlusPuesto Resultado);
/// TotalFijo: base + MontoFijo de todo plus Calculado; con esquema Global es el monto global; null si no hay base.
public sealed record EstructuraPuesto(long PlazaId, BasePuesto Base, IReadOnlyList<PlusDelPuesto> Pluses, decimal? TotalFijo);
public interface IEstructuraSalarial
{
    Task<ResultadoPlusPuesto?> PlusDelPuestoAsync(long inst, long plazaId, long plusId, DateOnly fecha, CancellationToken ct); // null = el plus no está asignado al puesto en esa fecha
    Task<EstructuraPuesto> PuestoAsync(long inst, long plazaId, DateOnly fecha, CancellationToken ct);
    /// Varias plazas en bloque (sin N+1); PuestoAsync delega aquí. Una plaza que no existe sale SinCategoria y sin pluses.
    Task<IReadOnlyDictionary<long, EstructuraPuesto>> PuestosAsync(long inst, IReadOnlyCollection<long> plazaIds, DateOnly fecha, CancellationToken ct);
}
```

Reglas:
- Categoría: `plaza.CategoriaSalarialId`; si es nula, `ClasePuesto.CategoriaSalarialId` de `plaza.ClaseDePuestoId`; si ninguna, `EstadoBase.SinCategoria`. Con categoría y escala null → `SinEscala`, `Esquema` = el `Tipo` de `CategoriaSalarial` y `Monto` null. Mapeo: `BaseMasPluses` → `Compuesto`, `Global` → `Global`.
- Al calculador se le pasa `Base.Esquema`: el de `MontoEscala.Tipo` si hay escala y, si no, el del `Tipo` de la categoría. Un puesto de categoría Global marca sus pluses `NoAplicaSalarioGlobal` haya o no escala; sin escala solo falta el monto (`TotalFijo` null).
- «En la fecha F» usa la fecha de Costa Rica (UTC−6, como `RelojCR`) de las marcas de tiempo: la asignación cuenta si `fechaCR(asignado_en) <= F` y (`retirado_en` nulo o `fechaCR(retirado_en) > F`); si hay más de una, la de mayor `id`. La columna cuenta si `retirada_en` es nulo o `fechaCR(retirada_en) > F`. El valor cuenta según la regla de vigencia de Global Constraints (un valor anulado nunca cuenta).
- `Columnas` va en el orden de la estructura; una columna sin valor vigente lleva `Valor = null` y no entra a la lista que recibe el calculador.
- Lecturas en bloque: plazas, clases y categorías de `Gente360DbContext`; luego la escala (una llamada por categoría distinta); luego asignaciones, pluses, columnas y valores de `PlanillasDbContext`. Todas filtran por `inst` además de la RLS.

- [ ] **Step 1: Pruebas que fallan** en `EstructuraSalarialTests`. Montaje como `DatosFaltantesTests.ConServicio` (`FabricaApi` + `WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<IEscalaSalarial>(_ => escala)))` + `ContextoInstitucionPeticion.Establecer(inst)`); un doble `EscalaPorCategoria(Dictionary<long, MontoEscala>)`; categoría, clase y plaza por `DatosTenant.Admin()`; plus, columna, asignación y valores por SQL con el rol de la app. `Hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6))`.
  - `porcentaje_65_sobre_base_1250000_da_812500_y_sin_escala_es_SinEscala`: con la escala doble `PlusDelPuestoAsync` → `(Calculado, 812_500.00m, null)`; con el registro real (`EscalaSalarialSinAprobar`) → `(SinEscala, null, null)` y `PuestoAsync(...).Base.Estado == EstadoBase.SinEscala` (caso 1).
  - `la_categoria_de_la_plaza_manda_sobre_la_de_la_clase`: clase con categoría X (base `900_000m`), plaza con categoría Y (base `1_250_000m`) → `Base.Monto == 1_250_000m`; quitando la de la plaza → `900_000m`.
  - `sin_categoria_ni_en_plaza_ni_en_clase`: `Base == (SinCategoria, null, null, null)`, `TotalFijo == null`, y un plus `Monetario 40_000m` sale `Calculado` con `40_000m` (Review Focus 5).
  - `total_fijo_suma_base_y_fijos`: base `1_000_000m`, plus A `Monetario 40_000m`, plus B `MontoOPorcentaje Porcentaje 10m`, plus C solo por unidad `18_000m` → `TotalFijo == 1_140_000m`.
  - `escala_global_marca_los_pluses_y_el_total_es_el_monto_global`: `MontoEscala(2_100_000m, Global, ...)` → todos `NoAplicaSalarioGlobal`, `TotalFijo == 2_100_000m`, `Base.Esquema == Global`.
  - `plus_de_puntos_se_lee_SegunCarrera` (caso 8).
  - `columna_retirada_y_plus_retirado_dejan_de_contar`: con `retirada_en = now()` la columna no aparece ni suma; con `retirado_en = now()` el plus no se lista y `PlusDelPuestoAsync` devuelve `null`.
  - `la_fecha_elige_el_valor_que_rige`: valor 1 con `vigente_desde = Hoy−20` y `vigente_hasta = Hoy` (`30_000m`), valor 2 desde `Hoy` (`35_000m`), valor futuro en otra columna desde `Hoy+5` → en `Hoy−1` da `30_000m`, en `Hoy` `35_000m` (el fin es exclusivo), y el futuro no suma hasta `Hoy+5`.
  - `un_valor_anulado_nunca_cuenta`: única fila con `vigente_desde = vigente_hasta = Hoy` → en `Hoy` el plus sale `SinValores`.
  - `categoria_global_sin_escala_marca_NoAplicaSalarioGlobal`: categoría de `Tipo` Global y el registro real de la escala → `Base == (SinEscala, catId, Global, null)`, todos los pluses `NoAplicaSalarioGlobal`, `TotalFijo == null`.
  - `plus_solo_informativo_no_suma_al_total`: base `1_000_000m`, plus A `Monetario 40_000m`, plus B con solo `Numerico 99m` → B `(SoloInformativo, null, null)` y `TotalFijo == 1_040_000m`.
  - `plaza_inexistente_o_de_otra_institucion_no_trae_nada`: con el alcance de la institución B, la plaza de A sale `SinCategoria` y sin pluses (caso 9).
- [ ] **Step 2:** `--filter "FullyQualifiedName~EstructuraSalarialTests"`; esperado: no compila.
- [ ] **Step 3:** implementar interfaz, servicio y registro.
- [ ] **Step 4:** correr el filtro; esperado: verde.
- [ ] **Step 5:** commit `feat(planillas): servicio de estructura salarial del puesto`.

### Task 5: Captura y cierre de valores, y cierres automáticos

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasValoresPuestoEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasEndpoints.cs:52` (agregar `g.MapPlanillasValoresPuesto();`)
- Modify: `backend/src/Gente360.Api/Endpoints/ManualPuestosResolucionesEndpoints.cs:120-128` (al quitar un plus, cerrar sus valores)
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasPlusesEndpoints.cs` (`GuardarEstructuraAsync`: cerrar los valores de las columnas retiradas)
- Test: `backend/tests/Gente360.Pruebas/Planillas/ValoresPuestoTests.cs`

**Interfaces — Consumes:** `ValoresPlusPuesto`, `ModoValor` (T2); `IEstructuraSalarial` (T4, solo en pruebas); `PlanillasComponentesEndpoints.TryDecimal2`.

**Interfaces — Produces:**

```csharp
public static class PlanillasValoresPuestoEndpoints
{
    public sealed record ValorEntrada(long? ColumnaId, string? Modo, string? Numero, string? Texto);
    public sealed record ValoresEntrada(DateOnly? VigenteDesde, IReadOnlyList<ValorEntrada>? Valores);
    public sealed record CierreEntrada(DateOnly? Hasta);   // exclusivo, como CierreComponente
    public static void MapPlanillasValoresPuesto(this RouteGroupBuilder planillas);
}
```

Rutas, las dos en `planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar")`:
- `PUT /planillas/puestos/{plazaId:long}/pluses/{plusId:long}/valores` → 204.
- `POST /planillas/puestos/{plazaId:long}/pluses/{plusId:long}/valores/{valorId:long}/cerrar` → 204.

Errores con código: `Results.BadRequest(new { codigo, mensaje, errores })` (`errores` = `Dictionary<string, string[]>` con claves `vigenteDesde` y `valores[i]`, todos los problemas juntos) y `Results.Conflict(new { codigo, mensaje })`. Si hay errores de varias clases, `codigo` es el primero de: `columna_no_vigente`, `valor_invalido`, `fecha_invalida`.

Captura (diseño §5.2, §5.3, §5.6), en una transacción de `PlanillasDbContext`:
1. Sin `UsuarioId` → 403. Forma del cuerpo (antes de la transacción): `vigenteDesde` obligatorio (`fecha_invalida`); `valores` no vacío y de a lo sumo 50; `columnaId` obligatorio y no repetido (`valor_invalido`).
2. Bloqueos, en este orden: `SELECT * FROM planilla.plus_salarial WHERE id = {plusId} AND institucion_id = {inst} FOR SHARE` (404 si no existe); luego la plaza con el mismo `SELECT ... FOR UPDATE` de `ManualPuestosResolucionesEndpoints.cs:94` (404 si no existe, no tiene clase o está eliminada).
3. `plus.Tipo == Puntos` → 400 `plus_puntos_desde_carrera`.
4. Asignación vigente (`RetiradoEn == null`) de ese plus en esa plaza; si no hay → 409 `plus_no_asignado`.
5. Cada `columnaId` debe ser una columna vigente de ese plus; si no → `columna_no_vigente`.
6. Valor según `TipoDato` (`valor_invalido`):

   | TipoDato | `modo` | `numero` | `texto` |
   | --- | --- | --- | --- |
   | `Monetario` | ausente | > 0, hasta 2 decimales | ausente |
   | `MontoOPorcentaje`, `CantidadDeMontoOPorcentaje` | `Monto` o `Porcentaje` | `Monto`: > 0, hasta 2 decimales; `Porcentaje`: > 0 y <= 100, hasta 4 decimales | ausente |
   | `Numerico` | ausente | cualquier número, hasta 4 decimales | ausente |
   | `Texto` | ausente | ausente | 1 a 200 caracteres tras `Trim()` |

   Los números se leen con `NumberStyles.AllowLeadingSign | AllowDecimalPoint` y `CultureInfo.InvariantCulture`; valor absoluto máximo `99999999999999.99`.
7. Fechas (`fecha_invalida`): `vigenteDesde` no anterior a la fecha de Costa Rica de `AsignadoEn`. Por columna, contra su fila abierta (`vigente_hasta` nulo): si el valor enviado es idéntico (modo, número y texto), no se escribe nada; si `vigenteDesde <= abierta.VigenteDesde`, error; si no, la abierta se cierra con `vigente_hasta = vigenteDesde` (el `vigente_desde` del nuevo; fin exclusivo), `cerrado_por = actor`, `cerrado_en = ahora`.
8. Escritura: primero se bloquean, en orden de `id`, las filas abiertas de las columnas enviadas (regla de bloqueos de Global Constraints; va después del plus y de la plaza, y antes de leer la fila abierta del paso 7); luego los cierres con `ExecuteUpdateAsync`, después los `Add` y `SaveChangesAsync` (si el alta fuera antes, el `EXCLUDE` la rechazaría). `PostgresException` `23P01` (traslape con un valor ya cerrado, o carrera) → 400 `fecha_invalida`.
9. Tras el commit: `bitacora.Registrar("puesto_plus_valor_registrado", "plaza", plazaId, { plazaId, plusId, valorIds })`, solo si se creó alguna fila.

Cierre: la fila debe ser de esa plaza y ese plus en la institución (404 si no). Ya cerrada → 409 `valor_cerrado`. Cuerpo `{ hasta }`, con la misma convención que el cerrar de `PlanillasComponentesEndpoints` (`CierreComponente`): `hasta` es **exclusivo**, el primer día en que el valor ya no rige. Obligatorio y `>= VigenteDesde` (400 `fecha_invalida`); puede ser futura; `hasta == VigenteDesde` anula el valor (así se cierra uno que aún no rige). Bitácora `"puesto_plus_valor_cerrado"`, entidad `"plaza"`, detalle `{ plazaId, plusId, valorId }`.

Cierres automáticos (misma transacción que ya tiene cada endpoint; primero el `SELECT id ... ORDER BY id FOR UPDATE` de las filas con `vigente_hasta` nulo, luego `ExecuteUpdateAsync` sobre ellas):
- Al quitar un plus del puesto: los valores de esa fila de `plus_puesto`, `cerrado_por` = quien retira.
- Al guardar la estructura: los valores de las columnas que quedan retiradas, `cerrado_por` = quien guarda.
- En ambos, `vigente_hasta = max(hoyCR, vigente_desde)`: el valor deja de regir hoy mismo y el que aún no regía queda anulado. Ninguno de los dos escribe bitácora propia.
- Reasignar el plus crea otra fila de `plus_puesto`: no hereda valores.

- [ ] **Step 1: Pruebas que fallan** en `ValoresPuestoTests` (HTTP con el rol de la app). Montaje: institución con `modulos = '["planillas"]'` (como `PlusesTests.Escenario`); `Cfg` = `d.UsuarioPlanilla(inst, correo, "ver", "configurar")`; `Gestor` = `d.Usuario(inst, correo, false, ("manual-puestos", "ver"), ("manual-puestos", "gestionar"))`; plus y estructura por `POST /planillas/pluses` y `PUT .../estructura`; asignación por `PUT /manual-puestos/puestos/{plaza}/resoluciones`; lectura de filas por SQL.
  - `reemplazar_cierra_el_anterior_en_el_inicio_del_nuevo`: captura con `vigenteDesde = Hoy` y otra con `Hoy+10` → primera fila con `vigente_hasta == Hoy+10` y `cerrado_por == CfgId`; segunda abierta; `IEstructuraSalarial.PlusDelPuestoAsync` da el valor viejo en `Hoy+9` y el nuevo en `Hoy+10` (caso 3).
  - `vigente_desde_igual_o_anterior_al_que_reemplaza_da_400`: `Hoy+10` y `Hoy+3` tras la anterior → `codigo == "fecha_invalida"`; siguen 2 filas.
  - `vigente_desde_anterior_a_la_asignacion_da_400_y_futura_se_acepta`: `Hoy−1` → `fecha_invalida`; `Hoy+30` → 204.
  - `captura_parcial_conserva_lo_omitido_y_lo_identico_no_crea_fila`: dos columnas capturadas; enviar solo la primera con otro número → la segunda sigue abierta y hay 3 filas; reenviar idéntico (con otra fecha) → 204 y siguen 3 filas, sin bitácora nueva.
  - `validacion_acumula_todos_los_errores`: un cuerpo con `Monetario "0"`, `MontoOPorcentaje` sin `modo`, `Porcentaje "100.0001"`, `Texto` de 201 caracteres y `Numerico` con `texto` → 400 `valor_invalido` con una entrada en `errores` por cada uno (`valores[0]` … `valores[4]`); 0 filas.
  - `numero_con_formato_local_se_rechaza`: `"1.250.000,50"`, `"65,5"` y `" "` → `valor_invalido`; 0 filas (Review Focus 3).
  - `columna_ajena_o_retirada_da_400`: `codigo == "columna_no_vigente"`.
  - `plus_no_asignado_da_409` (existe y nunca se asignó; y asignado y luego quitado); plaza o plus inexistentes → 404.
  - `plus_de_puntos_da_400`: `codigo == "plus_puntos_desde_carrera"` (caso 8).
  - `capturar_exige_planilla_configurar`: `Gestor` → 403 (caso 6); usuario con solo `planilla.ver` → 403; administrador de la institución (`d.Usuario(inst, correo, admin: true)`) → 403; con el módulo desactivado, `Cfg` → 403.
  - `cerrar_un_valor`: `{ hasta: Hoy+5 }` → 204, `vigente_hasta == Hoy+5`, y el servicio lo cuenta en `Hoy+4` y no en `Hoy+5`; `hasta` anterior a `vigente_desde` → `fecha_invalida`; cerrar de nuevo → 409 `valor_cerrado`; `valorId` de otro plus → 404.
  - `cerrar_un_valor_futuro_en_su_inicio_lo_anula`: valor con `vigenteDesde = Hoy+30`; `{ hasta: Hoy+30 }` → 204 y `vigente_hasta == vigente_desde`; una captura nueva de esa columna con `vigenteDesde = Hoy` → 204 (el anulado no estorba).
  - `retirar_el_plus_del_puesto_cierra_sus_valores_abiertos`: tras quitar por `/resoluciones`, `vigente_hasta == Hoy` y `cerrado_por == GestorId`; al reasignar, `IEstructuraSalarial.PlusDelPuestoAsync` da `SinValores` (caso 7 y §5.6 «Reasignación»).
  - `retirar_con_valor_futuro_lo_anula`: valor con `vigenteDesde = Hoy+30`; quitar el plus → 204 y `vigente_hasta == vigente_desde == Hoy+30`; lo mismo retirando la columna por `PUT .../estructura` → 200 (Review Focus 1).
  - `retiro_del_plus_y_guardado_de_estructura_simultaneos_no_se_interbloquean`: plus con 6 columnas con valor abierto, asignado a una plaza; 10 rondas en las que se lanzan a la vez (`Task.WhenAll`) el `PUT /resoluciones` que quita el plus y el `PUT .../estructura` que retira las 6 columnas (reponiendo el escenario entre rondas) → ninguna respuesta 500 y, al final de cada ronda, 0 filas abiertas.
  - `renombrar_una_columna_conserva_sus_valores_y_retirarla_deja_de_contarla`: dos `Monetario` (`10000` y `5000`) → `MontoFijo == 15_000m`; renombrar la primera con su `id` → igual id de columna, `15_000m`; guardar la estructura sin la segunda → `10_000m`, y su fila queda con `vigente_hasta == Hoy` y `cerrado_por == CfgId` (caso 4).
  - `otra_institucion_no_ve_ni_cambia_valores`: el `Cfg` de B hace `PUT` y `POST .../cerrar` sobre la plaza de A → 404; las filas de A no cambian (caso 9).
  - `la_bitacora_lleva_solo_ids`: capturar `77123.45` y cerrar → acciones `puesto_plus_valor_registrado` y `puesto_plus_valor_cerrado` con entidad `plaza`; ningún detalle contiene `"77123"`.
  - `capturas_simultaneas_dejan_un_solo_valor_abierto`: 8 `PUT` en paralelo (`Task.WhenAll`) con fechas `Hoy+1` … `Hoy+8` sobre la misma columna → todas responden 204 o 400; una sola fila abierta; ninguna 500 (Review Focus 2).
- [ ] **Step 2:** `--filter "FullyQualifiedName~ValoresPuestoTests"`; esperado: 404 en las rutas nuevas.
- [ ] **Step 3:** implementar endpoints y los dos cierres automáticos.
- [ ] **Step 4:** correr, uno tras otro, los filtros `ValoresPuestoTests`, `ResolucionesTests` y `PlusesTests`; esperado: verdes.
- [ ] **Step 5:** commit `feat(planillas): captura y cierre de valores de plus por puesto`.

### Task 6: Lectura bajo `/manual-puestos` con reserva de montos

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosEstructuraSalarialEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs:414` (agregar `app.MapManualPuestosEstructuraSalarial();`)
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/EstructuraSalarialApiTests.cs`

**Interfaces — Consumes:** `IEstructuraSalarial.PuestosAsync` / `PuestoAsync` (T4); `IEstructuraPuestos.PorClaseAsync` y `PuestoAsync` (reglas de visibilidad del Inc 30 y texto `Puesto`); `ActorHelper.CargarAsync`, `IAutorizacion.Puede`, `ModulosInstitucion.Activo`.

**Interfaces — Produces** (JSON camelCase; T7 depende de estos nombres):

```csharp
public sealed record PlusMonto(long PlusId, string Codigo, string Nombre, string? Tipo, string? Estado, string? MontoFijo, string? MontoPorUnidad);
public sealed record PuestoSalarial(long PlazaId, string Puesto, string? EstadoBase, string? Esquema, string? Base, string? TotalFijo, IReadOnlyList<PlusMonto> Pluses);
public sealed record EstructuraSalarialClase(bool VeMontos, IReadOnlyList<PuestoSalarial> Puestos);

/// VigenteHasta es EXCLUSIVO (primer día sin el valor); igual a VigenteDesde = anulado.
public sealed record ValorDto(long Id, long ColumnaId, string Columna, bool ColumnaRetirada, string? Modo, string? Numero, string? Texto,
    DateOnly VigenteDesde, DateOnly? VigenteHasta, long RegistradoPor, DateTimeOffset RegistradoEn, long? CerradoPor, DateTimeOffset? CerradoEn);
public sealed record ColumnaValor(long ColumnaId, string Nombre, string TipoDato, int Orden, ValorDto? Vigente);
public sealed record PlusDetalle(long PlusId, string Codigo, string Nombre, string? Tipo, string? Estado, string? MontoFijo, string? MontoPorUnidad,
    DateOnly? AsignadoDesde, IReadOnlyList<ColumnaValor>? Columnas, IReadOnlyList<ValorDto>? Historial);
public sealed record EstructuraSalarialPuesto(bool VeMontos, PuestoSalarial Puesto, IReadOnlyList<PlusDetalle> Pluses);

internal static Task<bool> VeMontosAsync(HttpContext http, CancellationToken ct);
```

Rutas, en `app.MapGroup("/manual-puestos").RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "ver")`:
- `GET /clases/{claseId:long}/estructura-salarial` → `EstructuraSalarialClase`; 404 si `PorClaseAsync` devuelve null. Puestos en el orden de `PorClaseAsync`.
- `GET /puestos/{plazaId:long}/estructura-salarial` → `EstructuraSalarialPuesto`; 404 si `IEstructuraPuestos.PuestoAsync` devuelve null. `Historial` = todas las filas de la asignación vigente (incluidas las de columnas retiradas, con `ColumnaRetirada = true`), por `VigenteDesde` descendente y luego `Id` descendente.
- La fecha es siempre `IReloj.HoyCR()`.

Reserva (diseño §5.5, §5.6):
- `VeMontosAsync` sigue el patrón de `ManualPuestosEstructuraEndpoints.VeMotivoAsync` (`:91`): actor con institución, `IAutorizacion.Puede(actor, RecursosReservados.Planilla, "ver")` (que para recursos reservados no tiene bypass) **y** módulo `planillas` activo en `Instituciones.ModulosJson`. No usar `EsAdminInstitucion`.
- Con `VeMontos == false` solo viajan `PlazaId`, `Puesto`, `PlusId`, `Codigo` y `Nombre`; todo lo demás (`EstadoBase`, `Esquema`, `Base`, `TotalFijo`, `Tipo`, `Estado`, montos, `AsignadoDesde`, `Columnas`, `Historial`) va en null. En ese caso no se consulta la escala ni los valores.
- Sin bitácora (son lecturas).

- [ ] **Step 1: Pruebas que fallan** en `EstructuraSalarialApiTests`. Usuario mixto (helper privado): `d.Usuario(inst, correo, false, ("manual-puestos", "ver"), ("planilla", "ver"))` más una fila `AccesoReservado` `Confirmado` por `d.Custodio(...)`, igual que `DatosTenant.UsuarioPlanilla` (`CatalogosTests.cs:99-113`). Cliente con escala doble: `new FabricaApi(pg.CadenaApp).WithWebHostBuilder(...).CreateClient()` con las cabeceras `X-Usuario` y `X-Institucion`. Valores sembrados por SQL.
  - `con_planilla_ver_trae_base_montos_y_total`: base `1_250_000`, plus con `Porcentaje 65` → `veMontos == true`, `base == "1250000.00"`, `esquema == "Compuesto"`, `estadoBase == "Disponible"`, `estado == "Calculado"`, `montoFijo == "812500.00"`, `totalFijo == "2062500.00"`.
  - `con_solo_manual_puestos_ver_no_viaja_ningun_monto`: valor `77123.45`; en las dos rutas → 200, `veMontos == false`, `codigo` y `nombre` presentes, los campos reservados en null, y el texto de la respuesta no contiene `"77123"` (caso 5).
  - `administrador_sin_planilla_ver_no_ve_montos`: `d.Usuario(inst, correo, admin: true)` → `veMontos == false`.
  - `con_el_modulo_inactivo_la_pestana_responde_y_no_muestra_montos`: usuario mixto, `modulos = '[]'` → 200 y `veMontos == false`.
  - `sin_escala_muestra_la_etiqueta_de_la_categoria_y_no_hay_total`: registro real de la escala → `estadoBase == "SinEscala"`, `base == null`, `esquema == "Compuesto"`, `totalFijo == null`; el plus de porcentaje sale `"SinEscala"` con montos en null.
  - `plus_de_puntos_se_lee_SegunCarrera` (caso 8).
  - `detalle_trae_columnas_valor_vigente_e_historial`: tras reemplazar un valor y retirar otra columna → `columnas` solo con las vigentes y su `vigente`; `historial` con 3 filas en orden descendente, una con `columnaRetirada == true`.
  - `plus_sin_columnas_y_clase_sin_plazas`: plus sin estructura → `estado == "SinValores"` y `columnas == []`; clase sin plazas → 200 con `puestos == []` (Review Focus 5).
  - `plazas_eliminadas_no_aparecen`; `clase_inexistente_404`; `plaza_inexistente_o_eliminada_404`; `otra_institucion_404`; `sin_manual_puestos_ver_403`.
- [ ] **Step 2:** `--filter "FullyQualifiedName~EstructuraSalarialApiTests"`; esperado: 404 en las rutas.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr el filtro; esperado: verde.
- [ ] **Step 5:** commit `feat(manual-puestos): lectura de la estructura salarial legal con reserva de montos`.

### Task 7: Frontend — pestaña «Estructura salarial legal» y modal de valores

**Files:**
- Modify: `frontend/src/app/features/manual-puestos/manual-puestos.service.ts` (tipos y dos métodos de lectura)
- Modify: `frontend/src/app/core/api/planillas.api.ts` (dos métodos de escritura)
- Create: `frontend/src/app/features/manual-puestos/estructura-salarial-legal.ts`, `estructura-salarial-legal.html`, `estructura-salarial-legal.spec.ts`
- Create: `frontend/src/app/features/manual-puestos/valores-plus-modal.ts`, `valores-plus-modal.spec.ts`
- Modify: `frontend/src/app/features/manual-puestos/mensaje-estructura.ts` (agregar `diaAnteriorIso`)
- Modify: `frontend/src/app/features/manual-puestos/manual-puestos-contenedor.component.ts:46-49` (rama `salarial`) y `:62` (`activa: true`), y su `.spec.ts`

**Interfaces — Consumes:** los DTO de T6 (mismos nombres en camelCase) y las rutas de T5.

**Interfaces — Produces:**

```ts
// manual-puestos.service.ts
export type EstadoPlusPuesto = 'Calculado' | 'SinValores' | 'SinEscala' | 'SegunPersona' | 'SegunCarrera' | 'NoAplicaSalarioGlobal' | 'SoloInformativo';
export interface PlusMonto { plusId: number; codigo: string; nombre: string; tipo: string | null; estado: EstadoPlusPuesto | null; montoFijo: string | null; montoPorUnidad: string | null }
export interface PuestoSalarial { plazaId: number; puesto: string; estadoBase: 'Disponible' | 'SinCategoria' | 'SinEscala' | null; esquema: 'Compuesto' | 'Global' | null; base: string | null; totalFijo: string | null; pluses: PlusMonto[] }
export interface EstructuraSalarialClase { veMontos: boolean; puestos: PuestoSalarial[] }
export interface ValorPuesto { id: number; columnaId: number; columna: string; columnaRetirada: boolean; modo: 'Monto' | 'Porcentaje' | null; numero: string | null; texto: string | null; vigenteDesde: string; vigenteHasta: string | null; registradoPor: number; registradoEn: string; cerradoPor: number | null; cerradoEn: string | null }
export interface ColumnaValor { columnaId: number; nombre: string; tipoDato: string; orden: number; vigente: ValorPuesto | null }
export interface PlusDetalle extends PlusMonto { asignadoDesde: string | null; columnas: ColumnaValor[] | null; historial: ValorPuesto[] | null }
export interface EstructuraSalarialPuesto { veMontos: boolean; puesto: PuestoSalarial; pluses: PlusDetalle[] }
estructuraSalarial(claseId: number): Promise<EstructuraSalarialClase>          // GET /manual-puestos/clases/{id}/estructura-salarial
estructuraSalarialPuesto(plazaId: number): Promise<EstructuraSalarialPuesto>   // GET /manual-puestos/puestos/{id}/estructura-salarial

// planillas.api.ts
export interface ValorPuestoEntrada { columnaId: number; modo?: 'Monto' | 'Porcentaje'; numero?: string; texto?: string }
guardarValoresPuesto(plazaId: number, plusId: number, c: { vigenteDesde: string; valores: ValorPuestoEntrada[] }): Promise<void>
/** hasta es EXCLUSIVO (primer dia sin el valor); igual al inicio = anular. Cuerpo { hasta }. */
cerrarValorPuesto(plazaId: number, plusId: number, valorId: number, hasta: string): Promise<void>
// mensaje-estructura.ts
export function diaAnteriorIso(iso: string): string   // espejo de diaSiguienteIso
```

Componentes:
- `EstructuraSalarialLegalComponent`, selector `g360-estructura-salarial-legal`, `input.required<number>()` `claseId`, plantilla externa. Mismo esqueleto que `EstructuraOrganizacionalComponent` (efecto sobre `claseId`, ficha de carga contra respuestas viejas, `mensajeEstructura`). Lista de puestos; cada uno se expande (botón con `aria-expanded`) y muestra base, esquema, tabla de pluses (plus, valor en el puesto, monto, estado) y total fijo.
- `ValoresPlusModalComponent`, selector `g360-valores-plus-modal`, entradas `plazaId`, `plusId`, `puesto`; salidas `cerrar` y `guardado`; plantilla en línea con `mp-fondo` / `mp-caja` y `g360ModalFoco`, como `ResolucionModalComponent`. Al abrir llama `estructuraSalarialPuesto`. Un campo por columna vigente según `tipoDato` (los dos «…OPorcentaje» llevan además un select Monto/Porcentaje), fecha «Rige desde» (por defecto `hoyIso()`), y la tabla del historial con un botón «Cerrar» en cada valor abierto: pide el «Último día que rige» y llama `cerrarValorPuesto` con el día siguiente (`diaSiguienteIso`), porque `hasta` es exclusivo; si el valor aún no rige, el botón dice «Anular» y envía su propio `vigenteDesde`. La columna «Rigió hasta» del historial muestra `diaAnteriorIso(vigenteHasta)`, y «Anulado» cuando `vigenteHasta === vigenteDesde`. Guardar envía **solo** las columnas cuyo valor cambió respecto del vigente; sin cambios, muestra «No hay cambios que guardar.» y no llama al API.
- Textos de estado: `Calculado` → el monto; `SinValores` → «Sin valores»; `SinEscala` → «Sin escala aprobada»; `SegunPersona` → «Seg&uacute;n la persona» más el monto por unidad; `SegunCarrera` → «Seg&uacute;n carrera profesional»; `NoAplicaSalarioGlobal` → «No aplica (salario global)»; `SoloInformativo` → «Solo informativo». Base: `SinCategoria` → «Puesto sin categor&iacute;a salarial»; `SinEscala` → «Sin escala aprobada».
- Con `veMontos == false`: la tabla muestra solo código y nombre, y el aviso exacto «Los montos requieren acceso a planillas».
- El botón «Valores» de cada plus aparece solo si `veMontos` y `auth.tienePermiso('planilla.configurar')`, y nunca en pluses `SegunCarrera`.
- Montos con el formateador que ya usa `features/planillas/cifras.ts`; si no sirve para texto con punto decimal, mostrar el texto tal cual llega.
- Contenedor: importar el componente, `activa: true` en `salarial` y la rama `@else if (pestana() === 'salarial') { <g360-estructura-salarial-legal [claseId]="+claseId()" /> }`; actualizar el comentario de la clase.

- [ ] **Step 1: Specs que fallan.** Montaje como `estructura-organizacional.spec.ts` (`jwt`, `SesionStore.entrar`, `HttpTestingController`).
  - `estructura-salarial-legal.spec.ts`:
    - `lista_los_puestos_y_al_expandir_muestra_base_pluses_y_total`: respuesta con base `"1250000.00"`, plus `Calculado` `"812500.00"`, total `"2062500.00"` → los tres textos aparecen tras expandir.
    - `muestra_el_texto_de_cada_estado`: un plus por cada uno de los siete estados (incluido `SoloInformativo`) → aparecen los siete textos de arriba.
    - `sin_veMontos_muestra_codigo_nombre_y_el_aviso`: contiene `ANUALIDAD` y «Los montos requieren acceso a planillas»; no hay botón «Valores».
    - `el_boton_valores_exige_planilla_configurar`: con permisos `['manual-puestos.ver', 'planilla.ver']` no hay botón; agregando `'planilla.configurar'` sí; nunca en el plus `SegunCarrera`.
    - `clase_sin_plazas_muestra_estado_vacio` y `error_de_carga_se_muestra`.
  - `valores-plus-modal.spec.ts`:
    - `captura_por_tipo_de_dato_y_envia_un_put`: columna 5 `MontoOPorcentaje` sin valor; elegir Porcentaje, escribir `65`, fecha `2027-01-01` → `PUT ${environment.apiBase}/planillas/puestos/1/pluses/7/valores` con cuerpo `{ vigenteDesde: '2027-01-01', valores: [{ columnaId: 5, modo: 'Porcentaje', numero: '65' }] }`; al responder emite `guardado`.
    - `solo_envia_las_columnas_que_cambiaron`: dos columnas con valor vigente, se cambia una → el cuerpo lleva una.
    - `sin_cambios_no_llama_al_api`.
    - `muestra_el_mensaje_del_400`: `flush({ codigo: 'fecha_invalida', mensaje: 'X' }, { status: 400, statusText: 'Bad Request' })` → aparece `X` y lo escrito se conserva.
    - `cerrar_un_valor_envia_post`: el campo pide «Último día que rige»; con `2027-02-28` envía `POST .../valores/31/cerrar` con `{ hasta: '2027-03-01' }` (fin exclusivo); en un valor que aún no rige el botón dice «Anular» y envía `{ hasta: <su vigenteDesde> }`.
    - `historial_muestra_rigio_hasta_el_dia_anterior_y_anulado`: fila con `vigenteDesde: '2027-01-01'`, `vigenteHasta: '2027-03-01'` → muestra `2027-02-28`; fila con `vigenteDesde == vigenteHasta` → muestra «Anulado» y no ofrece cerrar.
    - `muestra_el_historial`: dos filas, una con «Columna retirada».
    - `plus_sin_estructura_muestra_aviso`: `columnas: []` → «El plus no tiene columnas en su estructura.» y sin botón Guardar (Review Focus 5).
  - `manual-puestos-contenedor.component.spec.ts`: la prueba pasa a llamarse `Dibuja_5_pestanas_activas_y_pide_elegir_clase` y espera `tabs.filter((t) => t.disabled).length` igual a `0`.
- [ ] **Step 2:** `npx ng test --no-watch --isolate --include "src/app/features/manual-puestos/**/*.spec.ts"`; esperado: fallan las nuevas.
- [ ] **Step 3:** implementar servicio, componentes y contenedor.
- [ ] **Step 4:** correr el mismo comando; esperado: verde.
- [ ] **Step 5:** commit `feat(manual-puestos): pestana Estructura salarial legal`.

### Task 8: Cierre

**Files:** ninguno nuevo; solo correcciones si algo de abajo falla.

- [ ] **Step 1: Modelo sin cambios pendientes.** Desde `backend/`, tras `dotnet build`: `dotnet ef migrations has-pending-model-changes --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`. Esperado: «No changes have been made to the model since the last migration.» Repetir con `--context Gente360DbContext` (este incremento no debe haberlo tocado).
- [ ] **Step 2: Pruebas backend filtradas, una tras otra** (cada una con `-- xUnit.MaxParallelThreads=2`): `PlusesTests`, `ValorPlusPuestoEsquemaTests`, `CalculadorPlusPuestoTests`, `EstructuraSalarialTests`, `ValoresPuestoTests`, `EstructuraSalarialApiTests`, `ResolucionesTests`, `EstructuraTests`, `NoFugaTests`, `GeneradorVocabularioTests`, `DatosFaltantesTests`. Esperado: todas verdes.
- [ ] **Step 3: Encoding.** Buscar tildes y eñes literales en los `.cs` y `.ts` tocados (`git diff main --name-only` y una búsqueda de `[áéíóúñÁÉÍÓÚÑ¿¡]` fuera de comentarios). Esperado: ninguna en literales.
- [ ] **Step 4: Frontend completo.** Desde `frontend/`: `npx ng test --no-watch --isolate` y `npm run build`. Esperado: verdes y sin error de presupuesto (`anyComponentStyle` 8 kB).
- [ ] **Step 5:** si hubo correcciones, commit `chore(planillas): cierre del Inc 34`. No hacer push ni abrir PR: lo decide el coordinador.

---

## Resoluciones del coordinador

Resuelven las doce dudas que dejó la primera versión de este plan. El diseño (§5.1, §5.2, §5.3, §5.6, §7.1, §7.3 y caso 3 del §10) fue ajustado para decir lo mismo.

1. **Orden de incrementos.** El usuario aprobó construir ya, antes del Inc 32. Hasta entonces toda base sale `SinEscala`.
2. **Vigencia (dudas 2 y 7).** Misma convención que `InsumoPropuesto`: `vigente_hasta` exclusivo, rango `[desde, hasta)`. Reemplazar cierra el anterior con `vigente_hasta = vigente_desde` del nuevo. CHECK `vigente_hasta >= vigente_desde`. Un valor cerrado antes de regir queda anulado (`vigente_hasta = vigente_desde`, rango vacío). El cierre automático usa `max(hoyCR, vigente_desde)`. El endpoint de cerrar recibe `{ hasta }` como el de `PlanillasComponentesEndpoints`. En pantalla, «rigió hasta» es el día anterior a `vigente_hasta` y el anulado se rotula «Anulado». Pruebas: T2 `dos_valores_traslapados_los_rechaza_la_bd`, `un_valor_anulado_no_choca_con_otro`; T4 `la_fecha_elige_el_valor_que_rige`, `un_valor_anulado_nunca_cuenta`; T5 `reemplazar_cierra_el_anterior_en_el_inicio_del_nuevo`, `cerrar_un_valor`, `cerrar_un_valor_futuro_en_su_inicio_lo_anula`, `retirar_con_valor_futuro_lo_anula`; T7 `cerrar_un_valor_envia_post`, `historial_muestra_rigio_hasta_el_dia_anterior_y_anulado`.
3. **Esquema sin escala.** Sale de `MontoEscala.Tipo` si hay escala y, si no, del `Tipo` de la categoría. Categoría Global marca `NoAplicaSalarioGlobal` haya o no escala; solo falta el monto. Prueba: T4 `categoria_global_sin_escala_marca_NoAplicaSalarioGlobal`.
4. **Solo columnas informativas.** Estado nuevo `SoloInformativo`, con montos nulos; no suma al total. Pruebas: T3 `solo_informativas_es_SoloInformativo`; T4 `plus_solo_informativo_no_suma_al_total`; T7 `muestra_el_texto_de_cada_estado`.
5. **«En la fecha».** Asignación y columna se evalúan a la fecha pedida (fecha de Costa Rica), como estaba.
6. **Interbloqueo.** Captura, retiro del plus y guardado de estructura bloquean primero las filas de valores afectadas en orden de `id` y después actualizan; la captura además mantiene plus (`FOR SHARE`) y luego plaza. Sin reintento ante `40P01`. Prueba: T5 `retiro_del_plus_y_guardado_de_estructura_simultaneos_no_se_interbloquean`.
7. (Unida a la 2.)
8. **Forma del 400.** Aceptada: un `codigo` con precedencia `columna_no_vigente`, `valor_invalido`, `fecha_invalida`, más el diccionario `errores`; `valor_cerrado` es 409.
9. **`numero`** viaja como texto con punto decimal.
10. **Sin `planilla.ver`** se ocultan también tipo del plus, estado del cálculo, fecha de asignación y estructura de columnas.
11. **Botón de captura** solo con `veMontos` y `planilla.configurar`.
12. **`PuestosAsync`** en bloque en `IEstructuraSalarial`: aceptado.
13. **Selector de tipo de dato** deshabilitado en columnas ya guardadas: aceptado; el servidor igual valida `tipo_dato_inmutable`.
