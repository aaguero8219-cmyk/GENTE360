# Pluses Salariales (Sub-incremento #1) — Plan de Implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Catálogo por institución de **Pluses Salariales** con su **tipo** (Años/Cantidad/Puntos, 08-17) y una **tabla de estructura de plus** de columnas dinámicas (08-18), en el esquema `planilla`.

**Architecture:** Agregado nuevo en `PlanillasDbContext` (esquema `planilla`): `PlusSalarial` (padre) + `ColumnaEstructuraPlus` (hijo por FK compuesta). CRUD de mantenimiento (sin ciclo Propuesto/Aprobado) bajo el grupo `/planillas`, reutilizando el recurso `planilla` (`ver`/`configurar`). Frontend Angular 22 standalone+signals en `features/planillas`. Mismo patrón que Conceptos (Inc 28).

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL (RLS nativa), Angular 22 (signals, standalone), xUnit + Testcontainers (`postgres:17-alpine`), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-27-nomina-salarial-programa-design.md` (sección 8 = este sub-incremento).

## Global Constraints

- **RLS nativo por institución** en cada tabla: `institucion_id`, política `aislamiento_institucion` (`institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint`), GRANT a `gente360_app`. RLS/CHECK/FK/triggers van por **`migrationBuilder.Sql(...)`** dentro de la migración.
- **`PlanillasDbContext`** (esquema `planilla`, historial `planilla.__ef_migrations_planillas`): todo `dotnet ef` lleva `--context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura`. **Compilar antes** (con `--no-build` sale el binario viejo).
- **Convención de tablas por institución:** `HasAlternateKey(Id, InstitucionId)`, FK a `public.institucion`, `UseIdentityAlwaysColumn()`, snake_case, enums `HasConversion<string>().HasMaxLength(n)`; hijos por FK compuesta `(hijo_id, institucion_id) → (Id, InstitucionId)`.
- **GRANT:** `plus_salarial` → `SELECT, INSERT, UPDATE` (sin DELETE; se desactiva con `Activo`). `columna_estructura_plus` → `SELECT, INSERT, UPDATE, DELETE` (el reemplazo atómico de la estructura borra e inserta columnas). Esta es la única desviación del patrón no-DELETE de Inc 28, justificada: las columnas son configuración, no historial auditado. **Corregido después (migración `Inc29ColumnaPlusRetirada`):** se retiró el DELETE; al reemplazar la estructura, las columnas anteriores quedan con `retirada_en` y no se borran.
- **Encoding:** en `.cs` y en templates backtick `.ts`, nada de tildes/ñ directas → `\uXXXX`. `.html` externos admiten entidades HTML. `.md`/comentarios XML-doc con tildes reales. Commits sin tildes.
- **Seguridad:** endpoints dentro de `g = app.MapGroup("/planillas").RequiereModulo(Planillas).RequierePermiso(Planilla, "ver")`. Mutaciones en un sub-grupo `.RequierePermiso(RecursosReservados.Planilla, "configurar")`. Toda consulta filtra por `ctx.InstitucionId` además de la RLS.
- **Bitácora** `IBitacoraServicio.Registrar(accion, entidad, id, anteriorJson, ct)` **después** del `SaveChangesAsync`; lleva id y código, **nunca** montos.
- **Pruebas backend** con `-- xUnit.MaxParallelThreads=2`. Cada prueba usa institución y código propios (Guid).
- **`ng build`** de producción: no exceder el budget por componente (mide bundle crudo).
- **Claude nunca mergea** el PR; lo abre y mergea el usuario.

## Review Focus

- **Aislamiento RLS entre instituciones** en `plus_salarial` y `columna_estructura_plus`: lo de una institución nunca visible/editable desde otra. → Task 1 (test de sesión RLS A vs. B) y Task 2 (listado filtra por institución).
- **Plus sin columnas:** un plus recién creado no tiene estructura; GET debe devolver lista vacía, no error. → Task 3.
- **Reemplazo de estructura a lista vacía:** `PUT estructura` con `[]` borra todas las columnas (operación válida, deja el plus sin estructura). → Task 3.
- **`Codigo` inmutable tras el alta:** edición que cambia el código → rechazada (trigger de BD + API). → Task 1 (trigger) y Task 2 (API).
- **Editar el `Tipo` de un plus que ya tiene columnas:** permitido, sin cascada ni revalidación de columnas (decisión 8.2 del spec). → Task 2.

---

## File Structure

- Dominio: `backend/src/Gente360.Dominio/Planillas/Pluses/PlusSalarial.cs`, `ColumnaEstructuraPlus.cs`, `TipoPlus.cs`, `TipoDatoColumna.cs`.
- Infra: mapeo en `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs`; migración `backend/src/Gente360.Infraestructura/Migraciones/Planillas/<timestamp>_Inc29Pluses.cs`.
- API: `backend/src/Gente360.Api/Endpoints/PlanillasPlusesEndpoints.cs`; registro en `PlanillasEndpoints.cs` (`g.MapPlanillasPluses();`).
- Pruebas backend: `backend/tests/Gente360.Pruebas/Planillas/PlusesTests.cs`.
- Front: `frontend/src/app/features/planillas/pluses.ts` + `pluses.html` + `pluses.spec.ts`; métodos en `frontend/src/app/core/api/planillas.api.ts`; ruta en la tabla de rutas de planillas y opción en el menú de `planillas.ts`.

---

## Task 1: Dominio, mapeo y migración (esquema `planilla`)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/Pluses/PlusSalarial.cs`, `ColumnaEstructuraPlus.cs`, `TipoPlus.cs`, `TipoDatoColumna.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs`
- Create: migración `<timestamp>_Inc29Pluses.cs` (generada por `dotnet ef`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/PlusesTests.cs` (clase + los tests de este task)

**Interfaces:**
- Produces:
  - `enum TipoPlus { Anios, Cantidad, Puntos }`
  - `enum TipoDatoColumna { Numerico, Monetario, Texto, MontoOPorcentaje, CantidadDeMontoOPorcentaje }`
  - `class PlusSalarial { long Id; long InstitucionId; string Codigo; string Descripcion; TipoPlus Tipo; bool Activo; long CreadoPor; DateTimeOffset CreadoEn; List<ColumnaEstructuraPlus> Columnas; }`
  - `class ColumnaEstructuraPlus { long Id; long InstitucionId; long PlusId; string Nombre; TipoDatoColumna TipoDato; int Orden; }`
  - `PlanillasDbContext.Pluses` (`DbSet<PlusSalarial>`), `.ColumnasEstructuraPlus` (`DbSet<ColumnaEstructuraPlus>`)
- Consumes: patrón de Inc 28 (`Concepto`/`ConceptoVersion` en el mismo DbContext).

**Mapeo (en `OnModelCreating`, igual que Concepto):** `plus_salarial` con `HasAlternateKey(Id, InstitucionId)`, índice único `ux_plus_salarial_institucion_codigo` en `(InstitucionId, Codigo)`, `Tipo` como texto; hijo `columna_estructura_plus` con FK compuesta `(PlusId, InstitucionId) → (Id, InstitucionId)` `OnDelete(Cascade)`, índice único `ux_columna_estructura_plus_orden` en `(InstitucionId, PlusId, Orden)`, `TipoDato` como texto.

**SQL de la migración (vía `migrationBuilder.Sql`, patrón Inc28Conceptos):**
- `plus_salarial`: FK `fk_plus_salarial_institucion` a `public.institucion`; `ck_plus_salarial_codigo CHECK (codigo ~ '^[A-Z][A-Z0-9_]{1,59}$')`; `ck_plus_salarial_descripcion CHECK (btrim(descripcion) <> '')`; `ck_plus_salarial_tipo CHECK (tipo IN ('Anios','Cantidad','Puntos'))`; trigger `tr_plus_salarial_identidad` BEFORE UPDATE que rechaza cambios de `codigo`, `institucion_id`, `creado_por`, `creado_en` (función `planilla.proteger_plus_salarial()`, análoga a `proteger_concepto`).
- `columna_estructura_plus`: FK `fk_columna_estructura_plus_institucion` a `public.institucion`; `ck_columna_estructura_plus_nombre CHECK (btrim(nombre) <> '')`; `ck_columna_estructura_plus_tipo CHECK (tipo_dato IN ('Numerico','Monetario','Texto','MontoOPorcentaje','CantidadDeMontoOPorcentaje'))`; `ck_columna_estructura_plus_orden CHECK (orden >= 0)`.
- Ambas: `ENABLE ROW LEVEL SECURITY`; `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`. GRANT: `plus_salarial` → `SELECT, INSERT, UPDATE`; `columna_estructura_plus` → `SELECT, INSERT, UPDATE, DELETE` — ambos a `gente360_app`.

- [ ] **Step 1: Escribir las entidades y enums** (`PlusSalarial`, `ColumnaEstructuraPlus`, `TipoPlus`, `TipoDatoColumna`) con comentarios XML-doc, siguiendo el estilo de `Concepto.cs`.

- [ ] **Step 2: Mapear en `PlanillasDbContext.OnModelCreating`** las dos entidades (bloque igual al de `Concepto`/`ConceptoVersion`, con AK compuesta, FK compuesta hijo→padre e índices únicos descritos arriba), y agregar los dos `DbSet`.

- [ ] **Step 3: Generar la migración**
Run (desde `backend`, tras compilar): `dotnet ef migrations add Inc29Pluses --context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura --output-dir Migraciones/Planillas`
Luego **editar el `Up`** para agregar los `migrationBuilder.Sql(...)` (CHECK/FK/trigger/RLS/GRANT) descritos arriba, y el `Down` que los revierte antes de `DropTable`.

- [ ] **Step 4: Escribir los tests de esquema/RLS** en `PlusesTests.cs` (usando `ConexionApp(inst)` que hace `set_config('app.institucion_id', ...)`, como en `ConceptosTests`):
```
Task Rls_aisla_pluses_entre_instituciones()      // inserta plus en inst A; sesion de inst B no lo ve (0 filas)
Task Codigo_invalido_lo_rechaza_la_bd()          // INSERT con codigo 'minuscula' -> CheckViolation (23514)
Task Codigo_es_inmutable_tras_el_alta()          // UPDATE de codigo -> excepcion del trigger (check_violation)
Task Columna_cuelga_solo_de_un_plus_de_su_institucion()  // FK compuesta impide columna de inst A sobre plus de inst B
```

- [ ] **Step 5: Correr los tests y verificar que pasan**
Run: `dotnet test backend/tests/Gente360.Pruebas --filter FullyQualifiedName~PlusesTests -- xUnit.MaxParallelThreads=2`
Expected: PASS (migración aplica; RLS y CHECK/trigger/FK se comportan como se afirma).

- [ ] **Step 6: Commit** — `feat(nomina): esquema y RLS de pluses salariales (Inc29)`

---

## Task 2: API — lectura, alta y edición del plus (08-17)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PlanillasPlusesEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasEndpoints.cs` (agregar `g.MapPlanillasPluses();`)
- Test: `backend/tests/Gente360.Pruebas/Planillas/PlusesTests.cs`

**Interfaces:**
- Consumes: `IContextoInstitucion` (`InstitucionId`), `IContextoUsuario` (`UsuarioId`), `IBitacoraServicio`, `TimeProvider`, `PlanillasDbContext`; patrón exacto de `PlanillasConceptosEndpoints` (validación con `Results.ValidationProblem`, 409 por `PostgresErrorCodes.UniqueViolation`, `FormatoCodigo()` regex `^[A-Z][A-Z0-9_]{1,59}$`).
- Produces:
  - `record PlusDto(long Id, string Codigo, string Descripcion, string Tipo, bool Activo, IReadOnlyList<ColumnaDto> Columnas)`
  - `record ColumnaDto(long Id, string Nombre, string TipoDato, int Orden)`
  - `record AltaPlus(string? Codigo, string? Descripcion, string? Tipo)`; `record EdicionPlus(string? Descripcion, string? Tipo, bool? Activo)`
  - `static void MapPlanillasPluses(this RouteGroupBuilder planillas)`

**Rutas:**
- `GET /planillas/pluses` — lista de la institución (orden por código), cada plus con sus columnas ordenadas. (gate del grupo: `planilla.ver`)
- `GET /planillas/pluses/{id:long}` — un plus con su estructura; 404 si no es de la institución.
- `POST /planillas/pluses` — alta; `configurar`.
- `PUT /planillas/pluses/{id:long}` — edita descripción/tipo/activo (no el código); `configurar`.

**Validaciones:** `Codigo` obligatorio con `FormatoCodigo()`; `Descripcion` 1..200; `Tipo` ∈ `TipoPlus` (ausente/ inválido → 400, mensaje "El tipo debe ser Anios, Cantidad o Puntos."); código duplicado por institución → 409 (`CodigoRepetido()`). La edición ignora cualquier `codigo` del cuerpo. Bitácora `plus_creado`/`plus_editado`, entidad `plus_salarial`, con id y código.

- [ ] **Step 1: Escribir los tests** en `PlusesTests.cs` (helpers `Escenario`, `Crear`, `Plataforma`, como en `ConceptosTests`):
```
Alta_exige_tipo_valido()             // sin tipo o tipo "X" -> 400
Alta_exige_codigo_con_formato()      // "mins" o vacio -> 400
Alta_crea_plus_con_tipo()            // codigo+descripcion+tipo -> 201, GET lo devuelve con Columnas=[]
Codigo_duplicado_en_la_institucion_da_409()
Listar_solo_trae_los_de_la_institucion()   // inst A no ve pluses de inst B
Editar_cambia_descripcion_tipo_activo_pero_no_codigo()  // PUT con codigo distinto: el codigo NO cambia
Editar_tipo_con_columnas_existentes_no_las_toca()       // depende de Task 3 helpers; si no, dejar en Task 3
Requiere_configurar_para_alta_y_edicion()  // cliente solo con 'ver' -> 403
```

- [ ] **Step 2: Correr los tests y verificar que fallan** (endpoints aún no existen) — Expected: FAIL (404/compilación).

- [ ] **Step 3: Implementar `PlanillasPlusesEndpoints`** (lectura + alta + edición) y registrar `g.MapPlanillasPluses();` en `PlanillasEndpoints.MapPlanillas` junto a `MapPlanillasConceptos`. Sub-grupo `configurar` para POST/PUT.

- [ ] **Step 4: Correr los tests y verificar que pasan** — Run: `dotnet test backend/tests/Gente360.Pruebas --filter FullyQualifiedName~PlusesTests -- xUnit.MaxParallelThreads=2`. Expected: PASS.

- [ ] **Step 5: Commit** — `feat(nomina): API de alta y edicion de pluses salariales`

---

## Task 3: API — tabla de estructura de plus (08-18)

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/PlanillasPlusesEndpoints.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/PlusesTests.cs`

**Interfaces:**
- Produces:
  - `record ColumnaEntrada(string? Nombre, string? TipoDato)` y `record EstructuraEntrada(IReadOnlyList<ColumnaEntrada>? Columnas)`
  - `PUT /planillas/pluses/{id:long}/estructura` — **reemplaza** el conjunto completo de columnas en una transacción; `configurar`.
- Consumes: todo lo de Task 2.

**Comportamiento:** el `Orden` de cada columna lo asigna el servidor por su posición en la lista (0,1,2…), así nunca hay orden duplicado ni hueco. Borra las columnas actuales del plus e inserta las nuevas en una sola transacción (EF: cargar las existentes, `RemoveRange`, `AddRange`, `SaveChanges`). Lista vacía o ausente → deja el plus sin columnas. Bitácora `plus_estructura_actualizada` con id del plus, código y cantidad de columnas.

**Validaciones (08-18):**
- Alguna columna sin nombre (vacío/espacios) → 400 con un error por índice ("columna 2: el nombre es obligatorio").
- Alguna columna sin tipo de dato (ausente/ inválido) → 400 análogo.
- El mensaje de validación **enumera todas** las columnas con campos pendientes (no corta en la primera).
- Los cinco `TipoDato` son aceptados; cualquier otro valor → 400.

- [ ] **Step 1: Escribir los tests**:
```
Estructura_rechaza_columna_sin_nombre()        // 400, mensaje nombra la columna
Estructura_rechaza_columna_sin_tipo_dato()      // 400
Estructura_enumera_todos_los_pendientes()        // dos columnas malas -> ambos errores presentes
Estructura_acepta_los_cinco_tipos_de_dato()      // 200, GET las devuelve en orden
Estructura_reemplaza_el_conjunto_completo()      // guardar [A,B] luego [C] deja solo C
Estructura_vacia_borra_todas_las_columnas()      // guardar [] -> GET Columnas=[]
Estructura_aisla_por_institucion()               // PUT a un plus de otra institucion -> 404
```

- [ ] **Step 2: Correr y verificar que fallan** — Expected: FAIL (404).

- [ ] **Step 3: Implementar** `PUT /pluses/{id}/estructura` (validación que acumula errores por índice, reemplazo transaccional, orden por posición, bitácora) y ampliar `GET` para incluir las columnas ordenadas (si Task 2 ya las incluye, solo verificar).

- [ ] **Step 4: Correr y verificar que pasan** — Run: igual filtro `~PlusesTests`. Expected: PASS.

- [ ] **Step 5: Commit** — `feat(nomina): tabla de estructura de plus con columnas dinamicas`

---

## Task 4: Frontend — pantalla de Pluses Salariales + estructura

**Files:**
- Create: `frontend/src/app/features/planillas/pluses.ts`, `pluses.html`, `pluses.spec.ts`
- Modify: `frontend/src/app/core/api/planillas.api.ts` (métodos `pluses()`, `plus(id)`, `crearPlus(body)`, `editarPlus(id, body)`, `guardarEstructura(id, columnas)`)
- Modify: la tabla de rutas de planillas (donde se registra `/planillas/conceptos`) para agregar `/planillas/pluses`, y el arreglo `todas` del menú en `planillas.ts` (nueva `Opcion` con `permiso: 'planilla.configurar'`).

**Interfaces:**
- Consumes: DTOs de Task 2/3 (`PlusDto`, `ColumnaDto`). Patrón de `conceptos.ts` (standalone, `ChangeDetectionStrategy.OnPush`, signals, `Autorizacion`, `ShellService`).

**UI:** lista de pluses (código, descripción, tipo, activo); formulario de alta/edición con el seleccionable **Tipo** a la par de **Descripción** (08-17); editor de **Tabla de Estructura de Plus** que permite agregar/editar/eliminar columnas en memoria (nombre + tipo de dato por columna) y guardar todo junto (08-18), reflejando las validaciones (no guardar con columna sin nombre o sin tipo; mensaje que enumera pendientes). Signals (`x()`/`x.set()`), `@if`/`@for`, nada de `[(ngModel)]`. Textos sin tildes literales en el template backtick (`\uXXXX`).

- [ ] **Step 1: Escribir los specs** (`pluses.spec.ts`, Vitest, patrón de `conceptos.spec.ts` con `planillas.testing.ts`):
```
renderiza la lista de pluses del api
el alta exige seleccionar un tipo
el editor de estructura no deja guardar con una columna sin nombre
el editor de estructura no deja guardar con una columna sin tipo de dato
guardar envia la lista completa de columnas al api
```

- [ ] **Step 2: Correr los specs y verificar que fallan** — Run: `npm --prefix frontend run test -- pluses`. Expected: FAIL.

- [ ] **Step 3: Implementar** `planillas.api.ts` (métodos), `pluses.ts`/`pluses.html` (lista + alta/edición + editor de estructura), la ruta y la opción de menú.

- [ ] **Step 4: Correr los specs y verificar que pasan** — Run: `npm --prefix frontend run test -- pluses`. Expected: PASS.

- [ ] **Step 5: Verificar el build de producción** — Run: `npm --prefix frontend run build`. Expected: sin errores y sin exceder el budget de bundle.

- [ ] **Step 6: Commit** — `feat(nomina): pantalla de pluses salariales y estructura de plus`

---

## Self-Review (hecha al terminar el plan)

1. **Cobertura del spec (sección 8):** 08-17 (tipo del plus) → Task 1 (enum/CHECK) + Task 2 (alta/edición con tipo) + Task 4 (seleccionable). 08-18 (tabla de estructura: columnas, nombre, tipo de dato, validaciones, orden, reemplazo) → Task 1 (tabla hijo/CHECK) + Task 3 (API + validaciones) + Task 4 (editor). Invariante "% sobre salario base" → documentada, sin cálculo en #1 (correcto). Reutiliza recurso `planilla` sin grants nuevos → Task 2/3 usan `ver`/`configurar`. Código capturado único → Task 1 (CHECK/trigger) + Task 2 (formato/409).
2. **Granularidad de steps:** cada step escribe una cosa comprobable (test → fail → implementar → pass → commit). OK.
3. **Consistencia de tipos:** `TipoPlus`/`TipoDatoColumna` con los mismos nombres en entidades, CHECK SQL, DTO (`Tipo`/`TipoDato` como string) y front. `PlusDto.Columnas` presente desde Task 2 (vacío) y poblado en Task 3. OK.
4. **Review Focus:** RLS (Task 1 + Task 2), plus sin columnas (Task 3), estructura vacía (Task 3), código inmutable (Task 1 + Task 2), editar tipo con columnas (Task 2/3). Cada uno tiene test en su task.
5. **Proporción:** el plan da firmas, nombres de test y SQL puntual, sin cuerpos completos; más corto que el código que describe. OK.
