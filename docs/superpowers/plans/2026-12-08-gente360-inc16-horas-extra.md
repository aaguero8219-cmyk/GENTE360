# Incremento 16 — Horas Extra: Plan de Implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un módulo de horas extra con autorización previa: la jefatura solicita extra para un funcionario (uno o varios días), el sistema calcula el costo estimado en colones, y la solicitud recorre una cadena de aprobación parametrizable hasta quedar Aprobada.

**Architecture:** Módulo nuevo `HorasExtra` que calca el patrón de aprobación de Acciones de Personal (Inc 9) en namespace propio y desacoplado: cadena configurable por institución, snapshot de la cadena por solicitud, avance por nivel con separación de deberes. El costo se calcula al crear y se persiste con snapshots (salario base + divisor + factor) para ser reproducible. Lee (solo lectura) salario de `Plaza.MontoBase`, feriados y jornada para derivar el tipo de extra. Se enchufa de forma aditiva al worker de notificaciones (Inc 12).

**Tech Stack:** .NET 10 Minimal API + EF Core (migraciones) + Npgsql + PostgreSQL (RLS), Angular 22 (standalone, signals, zoneless/OnPush). Pruebas: xUnit + Testcontainers (backend), Vitest (frontend).

**Spec:** `docs/superpowers/specs/2026-12-08-gente360-inc16-horas-extra-design.md`

## Global Constraints

Copiadas del spec §3; aplican a **todas** las tareas:

- **Multi-tenant estricto:** toda entidad `long Id` + `long InstitucionId` primero; config EF en `Gente360DbContext.cs` (método `ConfigurarHorasExtra(ModelBuilder)`); FKs intra-tenant **compuestas** `(XId, InstitucionId)` con `HasPrincipalKey(new { Id, InstitucionId })`; `HasAlternateKey(new { Id, InstitucionId })` solo si otra tabla la referencia; en cada endpoint `ctx.InstitucionId!.Value` + filtro explícito además de RLS.
- **RLS por tabla en la migración:** `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT ... TO gente360_app`.
- **Toda tabla nueva con `institucion_id` entra en `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`.**
- **Migraciones EF Core** (NO `EnsureCreated`), una por cambio de esquema.
- **Encoding:** en `.cs` y templates Angular (backticks) sin tildes ni ñ directas → entidades Unicode (`ó`, `ñ`, …). En `.md`/`.json` tildes reales; en HTML dentro de strings se permiten entidades HTML.
- **Reusar infraestructura:** `ActorHelper.CargarAsync`, `IAutorizacion.Puede`, `AlcanceHelper`/`IAlcancePoblacion.ResolverAsync`, `IReloj.HoyCR()` (nunca `DateTime.Now`), `DateOnly`/`TimeOnly`/`decimal`, `INombramientoRepositorio.VigenteEnAsync`, `IFeriadoRepositorio`, `IAsignacionJornadaRepositorio.VigenteAsync`.
- **Angular 22:** standalone + signals, nunca `[(ngModel)]` (usar `[ngModel]`+`(ngModelChange)`); alias `@core/@shared/@features`; token JWT `g360_token`, claim `institucion_id`.
- **Cálculo reproducible:** el costo se persiste con snapshots; nunca se recalcula contra datos que pudieron cambiar.

## Review Focus

Entradas/fallos que el spec implica y que las pruebas felices no ejercen — cada uno con la prueba que lo fija, en la tarea dueña del código:

- **Funcionario sin salario base** (sin nombramiento vigente con plaza, o `Plaza.MontoBase` null/≤0) → crear solicitud devuelve **409**, no 500 ni costo 0. *(Task 4)*
- **Persona sin jornada asignada vigente** → la derivación de tipo no revienta (supuesto: laborable L-V, no feriado) y `ExcedeTope=false`. *(Task 4)*
- **Fecha pasada en una línea** (`Fecha < HoyCR()`) → **400** (es autorización previa). *(Task 4)*
- **Cadena vacía / institución sin cadena activa o sin pasos** → la solicitud nace **Aprobada** directamente, sin filas de aprobación pendientes. *(Task 5, creación en Task 4)*
- **Proponente = aprobador** y **actor que no es del nivel actual** → aprobar devuelve `NoEsAprobador` (403); un nivel solo avanza cuando lo satisface un aprobador legítimo. *(Task 5)*
- **Reproducibilidad:** si `Plaza.MontoBase` cambia tras aprobar, el detalle y el reporte siguen mostrando el costo con el **snapshot** original. *(Task 4 lo fija con snapshot; Task 6 lo verifica en el reporte)*

---

## File Structure

**Dominio** (`backend/src/Gente360.Dominio/HorasExtra/`):
- `Enums.cs` — `EstadoSolicitudHoraExtra`, `TipoHoraExtra`, `EstadoPasoAprobacionHE`.
- `ParametrosHoraExtra.cs`, `TipoAprobacionHorasExtra.cs`, `PasoAprobacionHorasExtra.cs`, `SolicitudHoraExtra.cs`, `DetalleHoraExtra.cs`, `AprobacionHoraExtra.cs` — entidades.
- `CalculadoraHoraExtra.cs` — función pura de costo.
- `IParametrosHoraExtraRepositorio.cs`, `ICadenaHorasExtraRepositorio.cs`, `ISolicitudHoraExtraRepositorio.cs` — interfaces (DTOs de proyección incluidos).

**Infraestructura** (`backend/src/Gente360.Infraestructura/HorasExtra/`):
- `ParametrosHoraExtraRepositorio.cs`, `CadenaHorasExtraRepositorio.cs`, `SolicitudHoraExtraRepositorio.cs`.
- Config EF: método `ConfigurarHorasExtra(ModelBuilder)` dentro de `Persistencia/Gente360DbContext.cs`.
- Migración nueva en `Infraestructura/Migraciones/` (tablas + RLS + GRANT + seed permisos).

**API** (`backend/src/Gente360.Api/Endpoints/`):
- `HorasExtraEndpoints.cs` (`/horas-extra`: solicitar, bandeja, aprobar, rechazar, cancelar, listar, detalle, reporte).
- `HorasExtraConfigEndpoints.cs` (`/horas-extra/config`: parámetros + cadenas/pasos).
- Registro en `Program.cs` (DI de los 3 repos + `MapHorasExtra()` / `MapHorasExtraConfig()`).

**Notificaciones** (edición aditiva, Inc 12): `ResolutorDestinatarios`, `GeneradorEventos`, `GeneradorDigest`, catálogo de tipos.

**Frontend** (`frontend/src/app/features/horas-extra/` + `core/api/horas-extra.api.ts`).

**Pruebas:** `backend/tests/Gente360.Pruebas/Unit/CalculadoraHoraExtraTests.cs`, `.../Integracion/HorasExtra*Tests.cs`, y altas en `.../Integracion/NoFugaTests.cs`; frontend `*.spec.ts` (Vitest).

---

## Task 1: Entidades, enums, esquema y config EF

**Files:**
- Create: `backend/src/Gente360.Dominio/HorasExtra/Enums.cs`, `ParametrosHoraExtra.cs`, `TipoAprobacionHorasExtra.cs`, `PasoAprobacionHorasExtra.cs`, `SolicitudHoraExtra.cs`, `DetalleHoraExtra.cs`, `AprobacionHoraExtra.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (nuevo `ConfigurarHorasExtra` + llamada en `OnModelCreating` + `DbSet`s)
- Create: migración `Infraestructura/Migraciones/<ts>_HorasExtra.cs` (via `dotnet ef migrations add HorasExtra`)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraEsquemaTests.cs`

**Interfaces:**
- Produces: las 6 entidades y 3 enums del spec §5 (campos exactos). FKs compuestas: `PasoAprobacionHorasExtra→TipoAprobacionHorasExtra`, `DetalleHoraExtra→SolicitudHoraExtra`, `AprobacionHoraExtra→SolicitudHoraExtra`, `ParametrosHoraExtra.TipoAprobacionId?→TipoAprobacionHorasExtra`. AK compuesta solo en `TipoAprobacionHorasExtra` y `SolicitudHoraExtra` (son referenciadas).

- [ ] **Step 1:** Crear `Enums.cs` con `EstadoSolicitudHoraExtra { EnAprobacion, Aprobada, Rechazada, Cancelada }`, `TipoHoraExtra { Ordinaria, FeriadoDescanso }`, `EstadoPasoAprobacionHE { Pendiente, Aprobado, Rechazado, Omitido }`.
- [ ] **Step 2:** Crear las 6 entidades con los campos del spec §5.1–§5.6 (incluido `SolicitudHoraExtra.UnidadId`, `SalarioBaseSnapshot`, `DivisorSnapshot`, `TotalHoras`, `CostoEstimadoTotal`, `NivelActual`; `DetalleHoraExtra.{Fecha,Horas,Tipo,FactorAplicado,CostoEstimado,ExcedeTope}`). `decimal` para dinero/horas/factor.
- [ ] **Step 3:** Agregar `ConfigurarHorasExtra(ModelBuilder)` siguiendo `ConfigurarAccionesPersonal`/`ConfigurarAsistencia`: tablas, FKs compuestas con `HasPrincipalKey`/`HasForeignKey` `(X, InstitucionId)`, AK donde corresponde, nombres de tabla snake/convención existente; registrar `DbSet`s y llamar en `OnModelCreating`.
- [ ] **Step 4:** Escribir `HorasExtraEsquemaTests.cs` — una prueba que inserta en dos instituciones y verifica aislamiento (bajo `app.institucion_id` de la inst A no se ve la fila de B) para `SolicitudHoraExtra` y `ParametrosHoraExtra`. Correr → **FALLA** (no existen tablas).
- [ ] **Step 5:** `dotnet ef migrations add HorasExtra`; editar el `Up` para añadir, por cada tabla: `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ...`, `GRANT SELECT, INSERT, UPDATE, DELETE ... TO gente360_app` (patrón de la migración `AccionesPersonal`). En el mismo `Up`, seed idempotente de permisos `('horas-extra','configurar')` y `('horas-extra','ver')` con `ON CONFLICT DO NOTHING`.
- [ ] **Step 6:** Añadir las 6 tablas al censo de `NoFugaTests.cs`.
- [ ] **Step 7:** Aplicar migración y correr `HorasExtraEsquemaTests` + `NoFugaTests` → **PASAN**.
- [ ] **Step 8:** Commit.

---

## Task 2: Calculadora de costo (pura)

**Files:**
- Create: `backend/src/Gente360.Dominio/HorasExtra/CalculadoraHoraExtra.cs`
- Test: `backend/tests/Gente360.Pruebas/Unit/CalculadoraHoraExtraTests.cs`

**Interfaces:**
- Produces: `static decimal CalculadoraHoraExtra.Costo(decimal salarioBaseMensual, int divisor, decimal factor, decimal horas)` y `static decimal ValorHora(decimal salarioBaseMensual, int divisor)`. Sin dependencias de BD. Lanza/`throw` o retorna 0 ante `divisor <= 0` (decidir: lanzar `ArgumentOutOfRangeException` — el llamador garantiza divisor > 0).

- [ ] **Step 1:** Escribir `CalculadoraHoraExtraTests.cs`: 
  - `Costo(960000, 240, 1.5m, 2) == 12000m` (valorHora 4000 × 1.5 × 2).
  - `Costo(960000, 240, 2.0m, 3) == 24000m`.
  - `ValorHora(960000, 240) == 4000m`.
  - `divisor = 0` → `ArgumentOutOfRangeException`.
- [ ] **Step 2:** Correr → **FALLA** (no existe la clase).
- [ ] **Step 3:** Implementar `CalculadoraHoraExtra` (`valorHora = salario/divisor`; `costo = valorHora*factor*horas`; guarda de divisor).
- [ ] **Step 4:** Correr → **PASAN**.
- [ ] **Step 5:** Commit.

---

## Task 3: Config — parámetros y cadena de aprobación

**Files:**
- Create: `backend/src/Gente360.Dominio/HorasExtra/IParametrosHoraExtraRepositorio.cs`, `ICadenaHorasExtraRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/HorasExtra/ParametrosHoraExtraRepositorio.cs`, `CadenaHorasExtraRepositorio.cs`
- Create: `backend/src/Gente360.Api/Endpoints/HorasExtraConfigEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (DI + `MapHorasExtraConfig`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraConfigTests.cs`

**Interfaces:**
- Consumes: entidades de Task 1.
- Produces:
  - `IParametrosHoraExtraRepositorio`: `Task<ParametrosHoraExtra> ObtenerOEfimeroAsync(long inst, CancellationToken)` (devuelve la fila o una **instancia con valores por defecto** —divisor 240, 1.5, 2.0, tope 12, `TipoAprobacionId=null`— si no existe, sin persistir), `Task GuardarAsync(long inst, ParametrosHoraExtra, long usuarioId, CancellationToken)` (upsert).
  - `ICadenaHorasExtraRepositorio`: `ListarAsync(inst, soloActivas)`, `ObtenerAsync(inst, id)` → `(TipoAprobacionHorasExtra, IReadOnlyList<PasoAprobacionHorasExtra>)?`, `CrearAsync(tipo, usuarioId)`, `ActualizarAsync(tipo, usuarioId)`, `ReemplazarPasosAsync(inst, tipoId, IReadOnlyList<(int Orden, long PersonaId)>, usuarioId)` — forma idéntica a `ITipoAprobacionRepositorio` del Inc 9.
- Endpoints (gated `horas-extra.configurar` vía `IAutorizacion.Puede(actor,"horas-extra","configurar")`, admin bypass):
  `GET/PUT /horas-extra/config/parametros`, `GET/POST/PUT /horas-extra/config/cadenas`, `PUT /horas-extra/config/cadenas/{id}/pasos`.

- [ ] **Step 1:** Escribir `HorasExtraConfigTests.cs`: 
  - `GET parametros` sin fila previa → 200 con defaults (divisor 240, factores 1.5/2.0, tope 12).
  - `PUT parametros` persiste y `GET` lo refleja.
  - crear cadena + `PUT pasos` ordenados → `GET` devuelve los pasos en orden.
  - actor sin `horas-extra.configurar` → **403**.
  - aislamiento: cadena de inst A no visible en inst B.
- [ ] **Step 2:** Correr → **FALLA**.
- [ ] **Step 3:** Implementar interfaces + repos (mirando `TipoAprobacionRepositorio`), endpoints de config, registrar DI y `MapHorasExtraConfig` en `Program.cs`.
- [ ] **Step 4:** Correr → **PASAN**.
- [ ] **Step 5:** Commit.

---

## Task 4: Solicitud — crear (jefatura), cálculo, snapshots y snapshot de cadena

**Files:**
- Create: `backend/src/Gente360.Dominio/HorasExtra/ISolicitudHoraExtraRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/HorasExtra/SolicitudHoraExtraRepositorio.cs`
- Create: `backend/src/Gente360.Api/Endpoints/HorasExtraEndpoints.cs` (solicitar, listar, detalle — el resto del flujo en Task 5)
- Modify: `backend/src/Gente360.Api/Program.cs` (DI + `MapHorasExtra`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraSolicitudTests.cs`

**Interfaces:**
- Consumes: Task 1 (entidades), Task 2 (`CalculadoraHoraExtra`), Task 3 (`IParametrosHoraExtraRepositorio`, `ICadenaHorasExtraRepositorio`), e infra de solo lectura: `INombramientoRepositorio.VigenteEnAsync(inst, personaId, fecha)` → nombramiento (con `PlazaId`, `UnidadId`), `IPlazaRepositorio` (MontoBase), `IFeriadoRepositorio` (feriado activo por fecha), `IAsignacionJornadaRepositorio.VigenteAsync` + `JornadaDia` (día laborable/horas), `IAlcancePoblacion.ResolverAsync`.
- Produces: en `ISolicitudHoraExtraRepositorio`:
  - `record LineaAlta(DateOnly Fecha, decimal Horas)`.
  - `Task<(ResultadoCrearHE Resultado, long? Id)> CrearAsync(long inst, long personaId, long proponentePersonaId, string justificacion, IReadOnlyList<LineaAlta> lineas, long usuarioId, CancellationToken)` donde `enum ResultadoCrearHE { Creada, SinSalarioBase, SinLineas, FechaPasada, PersonaInexistente }`. Internamente: resuelve salario base y unidad del nombramiento vigente; por línea deriva `TipoHoraExtra` (feriado activo **o** `JornadaDia` no laborable ⇒ `FeriadoDescanso`; si no hay jornada vigente ⇒ laborable L-V/no feriado), calcula `CostoEstimado` con `CalculadoraHoraExtra` y `ExcedeTope` (`horasLaborablesDia + Horas > TopeHorasDia`); suma totales; snapshotea la cadena activa de `ParametrosHoraExtra.TipoAprobacionId` en `AprobacionHoraExtra` (si no hay/ sin pasos ⇒ estado `Aprobada`, si hay ⇒ `EnAprobacion`, `NivelActual=1`).
  - `Task<SolicitudHoraExtraDetalle?> ObtenerAsync(long inst, long id, CancellationToken)` → `record SolicitudHoraExtraDetalle(SolicitudHoraExtra Cabecera, IReadOnlyList<DetalleHoraExtra> Lineas, IReadOnlyList<AprobacionHoraExtra> Cadena)`.
  - `Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorProponenteAsync(...)`, `ListarPorInstitucionAsync(long inst, EstadoSolicitudHoraExtra? estado, ...)`.
- Endpoints: `POST /horas-extra` (gate por población: el actor debe tener `personaId` en su `AlcancePoblacion`, admin bypass; valida justificación no vacía, ≥1 línea, cada `Fecha >= HoyCR()`, `Horas > 0`; mapea `ResultadoCrearHE` a 200/400/409); `GET /horas-extra` (proponente ve las suyas, admin las de la institución); `GET /horas-extra/{id}`.

- [ ] **Step 1:** Escribir `HorasExtraSolicitudTests.cs` (sembrando persona con nombramiento vigente + plaza `MontoBase=960000`, jornada L-V 8h, un feriado, y una cadena activa con 1 paso):
  - crear con 1 línea en día laborable → `Tipo=Ordinaria`, `CostoEstimado=12000` (2h×1.5×4000), estado `EnAprobacion`, 1 fila `AprobacionHoraExtra` Pendiente en Orden 1.
  - línea en feriado o sábado → `Tipo=FeriadoDescanso`, factor 2.0.
  - persona sin plaza/`MontoBase` → **409** (`SinSalarioBase`).
  - `Fecha < HoyCR()` → **400** (`FechaPasada`).
  - persona sin jornada vigente → no revienta; `ExcedeTope=false`.
  - `ExcedeTope=true` cuando 8h jornada + 6h extra > tope 12.
  - actor sin la persona en su población (no admin) → **403**.
  - institución sin cadena activa → la solicitud nace `Aprobada` sin filas pendientes.
  - `UnidadId`, `SalarioBaseSnapshot`, `DivisorSnapshot` quedan grabados en la cabecera.
- [ ] **Step 2:** Correr → **FALLA**.
- [ ] **Step 3:** Implementar interfaz, repo (`CrearAsync` transaccional + lecturas), endpoints de solicitar/listar/detalle; DI + `MapHorasExtra` en `Program.cs`. La derivación de tipo y el aviso de tope son helpers privados del repo/servicio.
- [ ] **Step 4:** Correr → **PASAN**.
- [ ] **Step 5:** Commit.

---

## Task 5: Aprobación — bandeja, aprobar/rechazar/cancelar (avance de cadena)

**Files:**
- Modify: `backend/src/Gente360.Dominio/HorasExtra/ISolicitudHoraExtraRepositorio.cs` (métodos de bandeja y resolución)
- Modify: `backend/src/Gente360.Infraestructura/HorasExtra/SolicitudHoraExtraRepositorio.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/HorasExtraEndpoints.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraAprobacionTests.cs`

**Interfaces:**
- Consumes: Task 4.
- Produces (en el mismo repo, patrón `ISolicitudAccionPersonalRepositorio`):
  - `enum ResultadoResolucionHE { Resuelta, NoEncontrada, EstadoInvalido, NoEsAprobador }`.
  - `record ItemBandejaHE(long Id, long PersonaId, string PersonaNombre, long? UnidadId, decimal TotalHoras, decimal CostoEstimadoTotal, int NivelActual, DateTimeOffset FechaCreacion)`.
  - `Task<(IReadOnlyList<ItemBandejaHE> Items, int Total)> BandejaAsync(long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken)` — `EnAprobacion` cuyo `NivelActual` tiene una fila `AprobacionHoraExtra` Pendiente con esa `AprobadorPersonaId`; `todas=true` (admin) devuelve todas las `EnAprobacion`.
  - `Task<ResultadoResolucionHE> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken)`: el actor debe figurar como aprobador Pendiente del `NivelActual` y **no ser el proponente** (si lo es → `NoEsAprobador`). Marca su paso `Aprobado`; si el nivel queda satisfecho avanza `NivelActual` al siguiente `Orden`; si no hay siguiente ⇒ `Estado=Aprobada`, `FechaResolucion`, `ResueltoPor`.
  - `Task<ResultadoResolucionHE> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken)`: mismas precondiciones; `Estado=Rechazada`, graba motivo, se detiene.
  - `Task<ResultadoResolucionHE> CancelarAsync(long inst, long id, long usuarioId, CancellationToken)`: solo el proponente (o admin) y solo si `EnAprobacion`.
- Endpoints: `GET /horas-extra/bandeja`, `POST /horas-extra/{id}/aprobar`, `POST /horas-extra/{id}/rechazar` (motivo obligatorio), `POST /horas-extra/{id}/cancelar`. El aprobar/rechazar se gatea por ser aprobador del nivel (no por permiso); admin bypass. Mapea resultados a 200/404/409/403.

- [ ] **Step 1:** Escribir `HorasExtraAprobacionTests.cs` con una cadena de **2 niveles** (Orden 1 = persona RH; Orden 2 = persona autorizadora):
  - bandeja de la persona del nivel 1 incluye la solicitud; la del nivel 2 **no** (todavía).
  - el **proponente** intenta aprobar → `NoEsAprobador` (403).
  - una persona ajena al nivel actual → `NoEsAprobador`.
  - aprueba nivel 1 → `NivelActual` pasa a 2; ahora aparece en la bandeja del nivel 2 y no en la del 1.
  - aprueba nivel 2 (último) → `Estado=Aprobada`, `FechaResolucion` y `ResueltoPor` seteados.
  - en otra solicitud, rechazar en nivel 1 → `Rechazada` con motivo, se detiene.
  - cancelar por el proponente mientras `EnAprobacion` → `Cancelada`; por un tercero → rechazado.
  - admin (`todas=true`) ve todas las `EnAprobacion`.
- [ ] **Step 2:** Correr → **FALLA**.
- [ ] **Step 3:** Implementar bandeja + aprobar/rechazar/cancelar (transaccional, avance por `Orden`, cualquiera-del-nivel satisface, separación de deberes) mirando `AprobarAsync`/`RechazarAsync`/`CancelarAsync` del Inc 9; endpoints.
- [ ] **Step 4:** Correr → **PASAN**.
- [ ] **Step 5:** Commit.

---

## Task 6: Reporte / resumen (horas y costo por persona y unidad)

**Files:**
- Modify: `backend/src/Gente360.Dominio/HorasExtra/ISolicitudHoraExtraRepositorio.cs`
- Modify: `backend/src/Gente360.Infraestructura/HorasExtra/SolicitudHoraExtraRepositorio.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/HorasExtraEndpoints.cs`
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraReporteTests.cs`

**Interfaces:**
- Consumes: Tasks 4–5.
- Produces: `record ResumenHE(IReadOnlyList<ResumenPersonaHE> PorPersona, IReadOnlyList<ResumenUnidadHE> PorUnidad)`; `record ResumenPersonaHE(long PersonaId, string PersonaNombre, long? UnidadId, decimal Horas, decimal Costo)`; `record ResumenUnidadHE(long? UnidadId, string? UnidadNombre, decimal Horas, decimal Costo)`. `Task<ResumenHE> ResumenAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken)` — agrega **solo** solicitudes `Aprobada` cuyas líneas caen en el rango, usando la **`UnidadId` snapshot** de la cabecera y el `CostoEstimado` persistido por línea.
- Endpoint: `GET /horas-extra/reportes/resumen?desde&hasta` gated `horas-extra.ver`; valida rango (máx. p.ej. 366 días).

- [ ] **Step 1:** Escribir `HorasExtraReporteTests.cs`:
  - dos solicitudes aprobadas de la misma unidad snapshot → el resumen por unidad suma horas y costo; por persona separa.
  - una solicitud `EnAprobacion` o `Rechazada` **no** entra en el resumen.
  - cambiar `Plaza.MontoBase` después de aprobar **no** cambia el costo del resumen (usa el snapshot por línea).
  - actor sin `horas-extra.ver` → **403**.
- [ ] **Step 2:** Correr → **FALLA**.
- [ ] **Step 3:** Implementar `ResumenAsync` + endpoint.
- [ ] **Step 4:** Correr → **PASAN**.
- [ ] **Step 5:** Commit.

---

## Task 7: Notificaciones — enchufar HE al worker (aditivo, Inc 12)

**Files:**
- Modify: el catálogo de tipos de notificación (`CatalogoTiposNotificacion` o equivalente), `ResolutorDestinatarios`, `GeneradorEventos` (mapa de acción→tipo y `SujetoAsync`/`entidadTipo`), `GeneradorDigest` (conteos por módulo) — rutas exactas en `backend/src/Gente360.Infraestructura/Notificaciones/` (ubicar con el patrón de `solicitudaccionpersonal`).
- Test: `backend/tests/Gente360.Pruebas/Integracion/HorasExtraNotificacionesTests.cs`

**Interfaces:**
- Consumes: Tasks 4–5 (bitácora de HE: crear / aprobar / rechazar). Reusa el pipeline del Inc 12 sin cambiar su forma; solo agrega ramas de HE.
- Produces: tipos de notificación de HE y la resolución de destinatarios: al entrar a un nivel → aprobadores del nivel (vía el conteo/digest, como los hermanos); al resolverse (Aprobada/Rechazada) → el proponente. **Extensión aditiva**, no refactor (spec §8.3).

- [ ] **Step 1:** Escribir `HorasExtraNotificacionesTests.cs`: tras crear/avanzar una solicitud HE, el digest de la persona aprobadora del nivel actual incluye su pendiente de HE; al aprobar/rechazar, el proponente recibe el evento. (Modelar igual que las pruebas de notificación de acciones de personal.)
- [ ] **Step 2:** Correr → **FALLA**.
- [ ] **Step 3:** Agregar las ramas de HE en catálogo, `ResolutorDestinatarios`, `GeneradorEventos` y `GeneradorDigest` (replicando lo de `solicitudaccionpersonal`). Si un nivel no resuelve a una persona con usuario, aplicar el mismo fallback que usan los hermanos (documentarlo).
- [ ] **Step 4:** Correr → **PASAN**; correr la suite de notificaciones existente para no regresionar.
- [ ] **Step 5:** Commit.

---

## Task 8: Frontend — feature `horas-extra`

**Files:**
- Create: `frontend/src/app/core/api/horas-extra.api.ts` (+ `.spec.ts`)
- Create: `frontend/src/app/features/horas-extra/` — componentes standalone: `solicitar`, `bandeja`, `mis-solicitudes` (seguimiento), `reporte`, `config` (parámetros + editor de cadena); rutas del feature.
- Modify: el ruteo/navegación raíz y el menú según permisos (`horas-extra.configurar`, `horas-extra.ver`, y visibilidad de "solicitar" para jefaturas).
- Test: `*.spec.ts` (Vitest) de la api y de los componentes clave.

**Interfaces:**
- Consumes: los endpoints de Tasks 3–6.
- Produces: `HorasExtraApi` (signals/HttpClient) con métodos para solicitar, bandeja, aprobar/rechazar/cancelar, listar/detalle, reporte, y config. Componentes standalone + signals, OnPush, `[ngModel]`+`(ngModelChange)`.

- [ ] **Step 1:** Escribir `horas-extra.api.spec.ts`: la api arma bien las URLs/cuerpos (solicitar con líneas; aprobar/rechazar; GET reporte con rango). Correr → **FALLA**.
- [ ] **Step 2:** Implementar `horas-extra.api.ts`. Correr → **PASAN**.
- [ ] **Step 3:** Implementar los componentes: **solicitar** (elegir funcionario de la población, agregar líneas fecha+horas, mostrar tipo/costo estimado y aviso de tope en vivo, total al pie); **bandeja** (pendientes de mi nivel, aprobar/rechazar con motivo); **mis-solicitudes** (estado + avance de cadena); **reporte** (horas y costo por persona/unidad en un rango); **config** (parámetros + editor de cadena ordenada). Rutas + visibilidad por permiso/población.
- [ ] **Step 4:** Escribir specs de componente para el cálculo en vivo del formulario de solicitar y para el flujo aprobar/rechazar de la bandeja. Correr `ng test` → **PASAN**; `ng build` sin errores.
- [ ] **Step 5:** Commit.

---

## Notas de cierre

- **Decisiones del spec §10** (redondeo, valores por institución, trato de días pasados, persona sin jornada, acumulación entre solicitudes, modelado de "cadena activa", fallback de notificación, inmediatez por digest) quedan como están en el diseño; el constructor sigue lo escrito y marca cualquier ajuste.
- Al terminar las 8 tareas: migración aplicada a dev, suite verde, y demo en vivo del flujo completo (solicitar → aprobar multinivel → reporte de costo), siguiendo el ritual de los incrementos anteriores.
- Despliegue a QA/prod y asignación de permisos/cadena por institución son tarea de ops, fuera del SDD.
