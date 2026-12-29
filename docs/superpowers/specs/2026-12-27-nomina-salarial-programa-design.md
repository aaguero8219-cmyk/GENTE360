# Programa Nómina Salarial — Diseño

**Fecha:** 2026-12-27
**Autor:** UTI / Gente 360 (InnovaSoft.cr)
**Fuente de requerimientos:** RQ 08 v7 — "Mejoras en el módulo de Recursos Humanos IFAM" (ago-2026) y la matriz `RQ08-v7 Matriz Gente360.xlsx`.

> Este documento diseña un **programa** (una visión repartida en varios sub-incrementos secuenciados). Cada sub-incremento se ejecuta por su cuenta: su propio plan (superpowers:writing-plans), su propia rama/PR y su propia aprobación. Este doc fija la visión completa y **detalla a profundidad solo el sub-incremento #1 (Pluses Salariales)**. Los sub-incrementos #2 a #6 se detallan al momento de arrancar cada uno.

---

> **Actualización del 28 de diciembre de 2026.** El usuario aprobó un solo motor de cálculo y un solo pago, ambos en
> planillas. Los sub-incrementos #5 y #6 pasan a planillas y la escala (#4) se construye antes que la estructura salarial
> (#3). Manda `2026-12-28-unificacion-nomina-planillas-design.md` cuando este documento diga otra cosa.

## 1. Intención y el porqué

IFAM necesita que Gente 360 cubra la **nómina salarial** del sector público costarricense: la composición del salario (base + pluses), su estructura legal por puesto, la escala salarial, el motor que aplica aumentos y reconocimientos, y el pago de la planilla. Hoy Gente 360 tiene los **cimientos** (Inc 28: parámetros legales, conceptos de planilla versionados, configuración por institución) y el **Manual de Puestos Etapa 1** (Inc 26: clase de puesto, grados académicos, aprobación). Falta todo lo salarial que se monta encima.

El porqué de fondo: hoy el cálculo y la composición salarial del IFAM viven fuera del expediente (hojas, sistemas sueltos). Llevarlo a Gente 360 da trazabilidad (quién cambió qué salario y con qué norma), aislamiento por institución (multi-tenant real) y un único origen de verdad para el salario de cada persona.

## 2. Qué ya está construido (no se rediseña)

- **Inc 26 — Manual de Puestos Etapa 1** (PR #12, merge `55000f9`, en `main`): parámetros + aprobador del manual (08-01), catálogo de grados académicos con tipo Profesional/No profesional (08-02), pestaña **Estructura de la clase del puesto** con versionado "Nueva Versión" (08-03/08-04), historial inmutable + PDF (08-08), y **aprobación** aprobar/rechazar/devolver con firma por clave o RUBRICA + notificaciones (08-09). Declaró como Etapa 2 (no-goals): 08-05 organizacional, 08-06 salarial legal, 08-07 específicos, 08-10 sync por acción.
- **Inc 28 — Planillas cimientos** (PR #14/#15, en `main`): segundo `DbContext` (`PlanillasDbContext`, esquema `planilla`), parámetros nacionales e institucionales con ciclo Propuesto→Aprobado/Rechazado, **Conceptos de planilla versionados** (`Concepto`/`ConceptoVersion` con efectos cotiza/renta/aguinaldo/salario escolar/salario global, tipo de cálculo, vigencia y aprobación por otra persona), configuración de planilla por institución, activación del módulo, plataforma de usuarios y custodia de accesos.

## 3. Objetivos del programa

Entregar, en sub-incrementos secuenciados, el resto del lado salarial del RQ 08 v7:

| # | Sub-incremento | Historias RQ 08 | Depende de |
|---|---|---|---|
| **1** | **Pluses Salariales** — catálogo de pluses con tipo (Años/Cantidad/Puntos) + tabla de estructura de plus (columnas dinámicas) | 08-17, 08-18 | Inc 28 (esquema `planilla`) |
| **2** | **Manual de Puestos Etapa 2** — pestaña Estructura organizacional, Manual de puestos específicos, sincronización al aprobar una acción | 08-05, 08-07, 08-10 | Inc 26 |
| **3** | **Estructura Salarial legal** — pestaña del manual con base salarial + pluses legales por puesto (con montos) | 08-06 | #1, #2 |
| **4** | **Escala Salarial** — módulo de escala con historial, notificación y aprobación | 08-12, 08-13, 08-14, 08-15 | #1 |
| **5** | **Motor de cálculo** — acciones masivas de aumento, tope de salario global, retroactivo, salario global vs. compuesto | 08-16, 08-26 | #3, #4 |
| **6** | **Pago de planilla + vista en expediente** — pago de la planilla y vista de composición salarial en el expediente (salario mínimo inembargable) | 08-23, 08-11 | #5 |

**Orden aprobado por el usuario:** 1 → 2 → 3 → 4 → 5 → 6. Cada uno deja software funcional y revisable por sí solo.

## 4. No-objetivos (del programa)

- **MFA / segundo factor (D1):** diferido en trabajo previo; no se toca.
- **Facturación / tributación / pensión:** fuera de Gente 360.
- **Fabricar configuración de negocio o grants en prod CRINNOVASOFT:** todo dato real (personas, salarios, aprobadores, programas) lo carga el cliente; aquí solo código, migraciones y datos demo en QA.
- **Rediseñar lo ya construido** (Inc 26, Inc 28): se reutiliza y se extiende.

## 5. Anti-objetivos (qué sería un fracaso aunque "funcione")

- Que un plus o su estructura de una institución sea visible o editable desde otra (fuga de aislamiento RLS).
- Que la bitácora registre montos salariales u otros datos sensibles.
- Acentos literales en strings de C# o en templates `.ts` (corrompen el build / la vista).
- Un catálogo de pluses que no respete la regla "el % del plus se calcula sobre el salario base" (se arrastra como invariante hasta el motor, #5).

## 6. Restricciones (Global Constraints — aplican a todos los sub-incrementos)

Copiadas del estado real del repo; vinculan a cada tarea de cada plan.

- **Multi-tenant RLS nativo:** toda tabla por institución lleva `institucion_id`, política `aislamiento_institucion`, GRANT a `gente360_app` (sin BYPASSRLS). La RLS, los CHECK/EXCLUDE, los triggers y el GRANT van por **SQL dentro de la migración** (`migrationBuilder.Sql(...)`), no los modela EF.
- **Dos DbContext:** el esquema `planilla` vive en `PlanillasDbContext` (historial `planilla.__ef_migrations_planillas`); el esquema `public` en `Gente360DbContext`. **Todo `dotnet ef` lleva `--context PlanillasDbContext` y `--project`/`--startup-project` = `Gente360.Infraestructura`** (OJO: compilar antes; con `--no-build` sale el binario viejo sin las migraciones nuevas).
- **Convención de tablas por institución** (patrón Inc 28): `HasAlternateKey(Id, InstitucionId)`, FK a `public.institucion`, índice único por `(institucion_id, ...)`, `UseIdentityAlwaysColumn()`, columnas snake_case, enums `HasConversion<string>().HasMaxLength(n)`. Los hijos cuelgan por **FK compuesta** `(hijo_id, institucion_id) → (Id, InstitucionId)` del padre, para que un hijo nunca apunte a un padre de otra institución.
- **EF Core migrations** (NO `EnsureCreated`).
- **Encoding:** en literales C# y en templates backtick de `.ts`, nada de tildes ni ñ directas → `\uXXXX`. En `.html` externos se admiten entidades HTML. En `.md`, `.json` y comentarios XML-doc van tildes reales. Mensajes de commit sin tildes.
- **Seguridad de endpoints:** se montan dentro del grupo `/planillas` (autenticación → módulo activo → `planilla.ver`). Mutaciones exigen `planilla.configurar`; aprobaciones `planilla.revisar` (patrón "Puede": permiso explícito + confirmación de custodia, sin bypass admin). Toda consulta filtra por la institución de la sesión además de la RLS.
- **Bitácora** vía `IBitacoraServicio.Registrar(accion, entidad, id, anterior, ct)` **después** del commit; lleva ids/códigos/números, **nunca** montos salariales, cuentas ni datos judiciales.
- **Pruebas:** xUnit + Testcontainers `postgres:17-alpine`, `MaxPoolSize=1`/`NoResetOnClose`; la suite backend corre con `-- xUnit.MaxParallelThreads=2` (el paralelismo por defecto cuelga esta máquina con timeouts de ~100s). Front con Vitest.
- **Presupuesto de `ng build`** (producción) mide el tamaño **crudo** del bundle (no gzip); no exceder el budget por componente.
- **Claude nunca mergea** PRs de GENTE360: los abre y mergea el usuario por navegador.

## 7. Enfoques considerados

### 7a. Estructura del programa

- **Un solo incremento gigante (todo el lado salarial).** Descartado: inmenso, imposible de revisar de una, y bloquea entregas intermedias útiles.
- **Un incremento por historia (33 PRs).** Descartado: demasiada ceremonia; historias muy acopladas (p. ej. 08-05/08-07/08-10 son una sola pestaña + su sync).
- **Programa en 6 sub-incrementos por capacidad de negocio** (elegido). Cada uno es una capacidad coherente que deja software funcional, se revisa por sí solo y respeta las dependencias técnicas (pluses → estructura salarial → motor → pago). Es el orden que el usuario aprobó.

### 7b. Modelado de "Plus Salarial" (sub-incremento #1)

- **Un Plus como especialización de `Concepto` (Inc 28).** Descartado: `Concepto`/`ConceptoVersion` es el concepto *de planilla* (efectos cotiza/renta, tipo de cálculo, ciclo de aprobación por otra persona). Un plus salarial es **configuración de RRHH** (catálogo de mantenimiento con su estructura de columnas) que *más adelante* alimentará la estructura salarial y el motor. Forzarlo dentro de `ConceptoVersion` mezcla dos ciclos de vida y dos pantallas distintas (Planilla>Conceptos vs. Planilla>Mantenimiento>Pluses).
- **Plus como agregado nuevo en el esquema `planilla`** (elegido): `PlusSalarial` (padre) + `ColumnaEstructuraPlus` (hijo, estructura dinámica), ambos por institución, con la convención de tablas de Inc 28. Simple CRUD de mantenimiento (sin ciclo Propuesto/Aprobado, porque el RQ lo describe como "mantenimiento" y no pide aprobación), reutilizando el recurso `planilla` existente. El vínculo plus→salario→cálculo llega en los sub-incrementos #3 y #5.

## 8. Diseño detallado — Sub-incremento #1: Pluses Salariales (08-17, 08-18)

### 8.1. Alcance

Ruta funcional: **Planilla > Mantenimiento > Pluses Salariales** (y su sub-pantalla **Tabla de Estructura de Plus**). Catálogo por institución de pluses salariales, cada uno con:

- **Descripción** (nombre del plus).
- **Tipo** (08-17): seleccionable obligatorio **Años / Cantidad / Puntos**.
- **Tabla de Estructura de Plus** (08-18): una o varias **columnas** ordenadas, cada una con **Nombre** (texto) y **Tipo de dato**.

### 8.2. Modelo de dominio (esquema `planilla`)

**`PlusSalarial`** (tabla `planilla.plus_salarial`, por institución):
- `Id` (long, identity), `InstitucionId` (long), `Codigo` (string, único por institución — ver decisión 8.7), `Descripcion` (string), `Tipo` (`TipoPlus`), `Activo` (bool), `CreadoPor` (long), `CreadoEn` (DateTimeOffset).
- `Columnas` : `List<ColumnaEstructuraPlus>`.

**`TipoPlus`** (enum): `Anios`, `Cantidad`, `Puntos`. (Nombre `Anios` sin ñ en C#; etiqueta "Años" se arma en el front con `\u00f1`→ `A\u00f1os`.)

**`ColumnaEstructuraPlus`** (tabla `planilla.columna_estructura_plus`, hijo por FK compuesta `(plus_id, institucion_id)`):
- `Id` (long, identity), `InstitucionId` (long), `PlusId` (long), `Nombre` (string), `TipoDato` (`TipoDatoColumna`), `Orden` (int).

**`TipoDatoColumna`** (enum): `Numerico`, `Monetario`, `Texto`, `MontoOPorcentaje`, `CantidadDeMontoOPorcentaje`. Este conjunto de **cinco** es la lista cerrada y autoritativa de 08-18 (copiada verbatim del RQ: "Campo numérico / Campo monetario / Campo de texto / Monto o porcentaje / Cantidad de monto o porcentaje"); no hay más. Los dos últimos son los "homologados" con la configuración del plus.

**Alcance de la "homologación" en #1 (decisión — ver 8.7):** en el **catálogo** (#1) las cinco opciones de `TipoDato` son una **lista blanca libre**: cualquiera es seleccionable para cualquier `Tipo` de plus. **No** hay restricción `Tipo` ↔ `TipoDato`, y editar el `Tipo` de un plus **no** dispara revalidación en cascada de sus columnas (nada depende todavía del valor). La "homologación" del RQ —que `MontoOPorcentaje` y `CantidadDeMontoOPorcentaje` deriven su valor de la config del plus— ocurre al **renderizar la estructura por colaborador**, que es el sub-incremento **#3 (Estructura Salarial)**; su regla exacta se diseña con el usuario al llegar a #3. Esto es aditivo: si #3 necesita acotar combinaciones, se agregan ahí sin rehacer #1.

**Invariante que se arrastra:** el porcentaje de un plus se calcula **sobre el salario base** del colaborador (08-18, observación). En #1 no hay cálculo todavía; se documenta como regla de dominio y se respeta al diseñar #3/#5.

**Nota para el sub-incremento #3 (identidad de las columnas):** el `PUT .../estructura` retira todas las columnas del plus (`retirada_en`, sin borrarlas) e inserta las nuevas, por lo que el `Id` de cada columna cambia en cada guardado. Antes de que el sub-incremento #3 almacene valores por colaborador referenciados por columna, este PUT debe pasar a un diff por `id` (campo `id` opcional en cada entrada de columna: las que lo traen se actualizan, las que no lo traen se crean y las ausentes se retiran). De lo contrario, los valores por colaborador quedarían ligados a columnas ya retiradas.

### 8.3. Esquema / migración

Migración `Inc29Pluses` en `PlanillasDbContext`. Por **SQL dentro de la migración**: RLS `aislamiento_institucion` + GRANT `gente360_app` en ambas tablas, FK a `public.institucion`, FK compuesta hijo→padre, índice único `(institucion_id, codigo)` en el plus e índice único `(institucion_id, plus_id, orden)` en la columna. `UseIdentityAlwaysColumn`, enums como texto.

### 8.4. API (bajo el grupo `/planillas`)

- `GET /planillas/pluses` — lista los pluses de la institución (con su conteo de columnas). Gate del grupo: `planilla.ver`.
- `GET /planillas/pluses/{id:long}` — un plus con su estructura (columnas ordenadas).
- `POST /planillas/pluses` — alta (**código + descripción + tipo**). Exige `planilla.configurar`.
- `PUT /planillas/pluses/{id:long}` — edita descripción/tipo/activo. `planilla.configurar`.
- `PUT /planillas/pluses/{id:long}/estructura` — **reemplaza de forma atómica** el conjunto completo de columnas (el front agrega/edita/elimina en memoria y guarda todo junto; el endpoint valida y sustituye en una transacción). `planilla.configurar`.

DTOs con tipos anulables para distinguir "ausente" de un valor; en `.../estructura`, una `columnas` ausente o nula es 400 (clave `columnas`) y solo una lista vacía explícita (`[]`) deja el plus sin estructura; `Tipo` y cada `TipoDato` ausente/ inválido → 400. Bitácora después del commit con `plus_salarial` / `columna_estructura_plus`, el id y el código (nunca montos).

### 8.5. Validaciones (08-18)

- No se guarda la estructura si **alguna columna no tiene nombre**.
- No se guarda si **alguna columna no tiene tipo de dato**.
- Mensaje de validación que **enumera los campos pendientes** antes de guardar.
- `Tipo` del plus obligatorio (08-17).
- `Codigo` obligatorio, en MAYÚSCULAS, con la **misma regla de formato que los Conceptos** (`^[A-Z][A-Z0-9_]{1,59}$`), **único por institución** (alta/edición con código duplicado → 409). La `Descripcion` **no** necesita ser única (el código es la llave).
- Orden de columnas estable y preservado en la lectura.
- `columnas` es obligatoria en el PUT de estructura: ausente o nula → 400 (clave `columnas`); `[]` explícito la vacía.
- La estructura admite como máximo **50 columnas**; más de 50 → 400 (clave `columnas`).

### 8.6. Frontend (Angular 22, standalone + signals)

- Feature nuevo bajo `features/planillas/pluses` (o el lugar que siga el patrón del módulo planillas ya existente): lista de pluses, alta/edición con el seleccionable **Tipo** a la par de **Descripción**, y el editor de **Tabla de Estructura de Plus** (agregar/editar/eliminar columnas en memoria, con nombre y tipo de dato por columna, y guardar todo junto).
- Signals (`x()` / `x.set()`), `@if`/`@for`, nada de `[(ngModel)]`. Alias `@features/*`, `@core/...`, `@shared/*`. Token JWT `ifam_grh_token`.
- Mensajes/labels sin tildes literales en backticks (`\uXXXX`); los `.html` externos pueden usar entidades.

### 8.7. Decisiones tomadas (mis llamadas, revisables)

- **Catálogo simple, sin ciclo Propuesto/Aprobado.** El RQ describe 08-17/08-18 como "mantenimiento" y no pide aprobación por otra persona (a diferencia de Conceptos/Parámetros). → CRUD directo con `planilla.configurar`.
- **Reutiliza el recurso `planilla`** (`ver`/`configurar`), sin recurso nuevo → **no requiere grants nuevos en prod** (evita fabricar configuración de negocio).
- **`Codigo` capturado por el usuario, único por institución** (confirmado con el usuario 2026-12-27), con la regla de formato de los Conceptos (`^[A-Z][A-Z0-9_]{1,59}$`). Da una llave estable y legible para que #3/#5 referencien el plus. La `Descripcion` no se exige única.
- **La estructura se guarda completa** (reemplazo atómico), no columna por columna: calza con "agregar/editar/eliminar antes de guardar" del RQ y evita estados intermedios inválidos.

## 9. Qué queda al criterio del constructor

- Nombres exactos de archivos/carpetas del front dentro del patrón del módulo planillas ya existente.
- Forma exacta de los DTO y los mensajes de error (respetando las validaciones de 8.5 y el encoding).
- Textos de las etiquetas (siguiendo el tono institucional y el encoding).
- Semilla demo en QA (no en prod).

---

## 10. Revisión de constructor (builder-check) — resuelto

Un ingeniero revisó el doc para planificar el #1 y levantó tres dudas; quedaron así:

1. **Relación `Tipo` del plus ↔ `TipoDato` de las columnas / los dos tipos "homologados".** Decisión (mi llamada): en #1 las cinco opciones de `TipoDato` son lista blanca libre, sin restricción `Tipo`↔`TipoDato` ni cascada al editar el `Tipo`; la homologación/derivación de `MontoOPorcentaje` y `CantidadDeMontoOPorcentaje` se diseña en #3 (Estructura Salarial por colaborador), con el usuario. Aditivo y reversible. (Ver 8.2.)
2. **`Codigo` capturado o generado.** Resuelto **con el usuario** (2026-12-27): **capturado por el usuario**, MAYÚSCULAS, único por institución, con la regla de formato de los Conceptos; la `Descripcion` no se exige única. (Ver 8.5, 8.7.)
3. **El conjunto de cinco `TipoDato` es la lista cerrada.** Confirmado: es la lista verbatim de 08-18, no hay más. (Ver 8.2.)

**Nada queda pendiente del usuario para ejecutar el #1.**
