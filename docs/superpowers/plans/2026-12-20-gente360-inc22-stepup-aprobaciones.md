# Inc 22 — Step-up en aprobaciones · Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to
> implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Que toda aprobación re-verifique la identidad del aprobador (clave o TOTP) mediante un
gate reutilizable, configurable por institución, con bitácora del método.

**Architecture:** Servicio `IVerificadorStepUp` llamado dentro de cada handler de aprobación
(después de elegibilidad, antes del write); credencial por headers `X-StepUp-*`; config por
institución en tabla tipada con RLS; frontend con diálogo único reutilizado por las bandejas.

**Tech Stack:** .NET 10 Minimal API, EF Core + Npgsql + PostgreSQL (RLS), BCrypt
(`HashContrasena`), Otp.NET (`TotpServicio`), Angular 22 signals, xUnit + Testcontainers.

**Spec:** `docs/superpowers/specs/2026-12-20-gente360-inc22-stepup-aprobaciones-design.md`

## Global Constraints

- Encoding: strings C# y templates Angular (backticks) SIN tildes/ñ literales → `\u00XX`;
  `.md`/`.json` con tildes reales; entidades HTML permitidas en HTML dentro de strings.
- Migraciones EF (no EnsureCreated); tabla con `institucion_id` lleva política RLS
  `aislamiento_institucion` por SQL crudo DENTRO de la migración (patrón
  `20261208191127_HorasExtra.cs` líneas ~302-305). El snapshot acumulativo es la autoridad.
- Fallos del gate: **400/403**, NUNCA 401 (el front cierra sesión ante 401 fuera de `/auth`).
- Acciones de bitácora nuevas: NO terminar en `_rechazada`, NO colisionar con el mapeo de
  `Notificaciones/GeneradorEventos.cs`.
- `ModoStepUp` default efímero = `Clave` (el requisito se cumple sin configuración).
- Anti-replay TOTP: avanzar `TotpUltimoStep` con `ExecuteUpdateAsync` atómico (patrón
  `AutenticacionEndpoints.cs:80-97`), aceptar solo si `filas == 1`.
- Límite CSS 8 KB error / 4 KB warn por componente (angular.json).
- Rama `EstadoSolicitudAccion.EnFirma` de acciones EXENTA del gate clave/TOTP (R-D5).
- Solo `/aprobar` (y `verificar` de atestados) pasan por el gate; `/rechazar` y anulaciones NO (R-D7).

## Review Focus

- Credencial ausente / método no soportado → 400 `step_up_requerido`, nunca el write → Tarea 2/3.
- TOTP reusado en la misma ventana → segundo intento 400 (anti-replay) → Tarea 2.
- Modo=Clave y llega `metodo=totp` → 400 (TOTP no permitido en modo Clave) → Tarea 2.
- Acción en `EnFirma` → gate no aplica; sigue 409 `urlFirma` → Tarea 3.
- Hash inválido/"x" nunca pasa como válido (`Verificar`=false) → Tarea 3 (seed real).

---

## Task 1: Config por institución (entidad + repo + endpoints)

**Files:**
- Create: `backend/src/Gente360.Dominio/Seguridad/ParametrosStepUp.cs`
- Create: `backend/src/Gente360.Dominio/Seguridad/IParametrosStepUpRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Seguridad/ParametrosStepUpRepositorio.cs`
- Create: `backend/src/Gente360.Api/Endpoints/AprobacionesConfigEndpoints.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSet + mapping)
- Modify: `backend/src/Gente360.Api/Program.cs` (DI del repo + MapGroup del endpoint)
- Create migration: `backend/src/Gente360.Infraestructura/Migraciones/*_Inc22StepUp.cs` (via `dotnet ef`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/StepUpConfigTests.cs`

**Interfaces:**
- Produces: `ParametrosStepUp { long Id; long InstitucionId; ModoStepUp Modo }`,
  `enum ModoStepUp { Clave, ClaveOTotp }`,
  `IParametrosStepUpRepositorio { Task<ParametrosStepUp> ObtenerOEfimeroAsync(long inst, CancellationToken ct); Task GuardarAsync(long inst, ParametrosStepUp p, long usuarioId, CancellationToken ct); }`
- Consumes: patrón `ParametrosHoraExtra` / `ParametrosHoraExtraRepositorio` / `HorasExtraConfigEndpoints`.

- [ ] **Step 1:** Escribir `StepUpConfigTests`: (a) `GET /aprobaciones/config/step-up` sin fila
  devuelve `modo="Clave"`; (b) `PUT` con `{modo:"ClaveOTotp"}` como admin persiste y relee;
  (c) `PUT` sin admin → 403; (d) `PUT` con modo inválido → 400; (e) tras el `PUT` existe una fila
  de bitácora `parametros_step_up_guardado`. Usar `DatosTenant` + `Cliente(usuarioAdmin, inst)`.
- [ ] **Step 2:** Correr los tests → fallan (no existe la ruta).
- [ ] **Step 3:** Crear `ParametrosStepUp` + `ModoStepUp` (enum como texto), el repositorio
  (`ObtenerOEfimeroAsync` devuelve fila efímera `Modo=Clave` si no hay; `GuardarAsync` upsert en
  transacción + `Bitacora{Accion="parametros_step_up_guardado", Entidad="institucion",
  ValorNuevo=JSON}`), el mapping en `Gente360DbContext` (tabla `parametros_step_up`, único por
  `institucion_id`, `Modo` `HasConversion<string>()`), DI en `Program.cs`, y los endpoints
  `AprobacionesConfigEndpoints` (grupo `/aprobaciones/config`, `.RequiereAdminInstitucion()`).
- [ ] **Step 4:** Generar migración `Inc22StepUp` con `dotnet ef migrations add`; añadir a mano el
  bloque RLS (ENABLE ROW LEVEL SECURITY + CREATE POLICY `aislamiento_institucion`) copiando el
  patrón de la migración HorasExtra. Verificar que el snapshot incluye `parametros_step_up`.
- [ ] **Step 5:** Correr `StepUpConfigTests` → pasan.
- [ ] **Step 6:** Commit.

## Task 2: Gate `IVerificadorStepUp`

**Files:**
- Create: `backend/src/Gente360.Dominio/Seguridad/IVerificadorStepUp.cs`
- Create: `backend/src/Gente360.Api/Seguridad/VerificadorStepUp.cs` (impl; vive en Api porque lee
  `HttpContext` headers y usa `Gente360DbContext` + `IProtectorSecretos` + `IBitacoraServicio`)
- Modify: `backend/src/Gente360.Api/Program.cs` (DI scoped)
- Test: `backend/tests/Gente360.Pruebas/Integracion/StepUpGateTests.cs` (ejercita el gate a través
  de UN endpoint de aprobación ya existente — vacaciones — como caso representativo; el resto se
  cubre en Tarea 3)

**Interfaces:**
- Produces: `IVerificadorStepUp { Task<IResult?> VerificarAsync(HttpContext http, Usuario actor, long inst, string entidad, long entidadId, CancellationToken ct); }`
  (devuelve `null` si pasa; un `IResult` 400/403 si falla, habiendo registrado bitácora).
- Consumes: `IParametrosStepUpRepositorio` (Tarea 1), `HashContrasena.Verificar`,
  `TotpServicio.Verificar`, `IProtectorSecretos.Descifrar`, `IBitacoraServicio.Registrar`,
  `Gente360DbContext` (para el `ExecuteUpdateAsync` de `TotpUltimoStep`).

- [ ] **Step 1:** Escribir `StepUpGateTests` apoyándose en el endpoint de vacaciones + un seed de
  usuario con clave real (ver Tarea 3 seed; esta tarea añade el overload del seed si no existe):
  (a) aprobar sin header → 400 `step_up_requerido` y la solicitud sigue pendiente; (b) con
  `X-StepUp-Metodo: clave` + clave correcta → 200 y aprobada; (c) clave incorrecta → 400
  `step_up_invalido` + pendiente; (d) modo `ClaveOTotp` + `metodo:totp` con código válido → 200;
  (e) reuso del mismo código TOTP → 400; (f) modo `Clave` + `metodo:totp` → 400; (g) bitácora
  `stepup_confirmado` / `stepup_fallido` según el caso.
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar `VerificadorStepUp` según el comportamiento del diseño (leer config,
  leer headers, verificar clave o TOTP con anti-replay atómico, registrar bitácora, devolver
  `IResult?`). Cablear en vacaciones `/aprobar` (las demás aprobaciones se cablean en Tarea 3).
  DI scoped en `Program.cs`.
- [ ] **Step 4:** Correr `StepUpGateTests` → pasan.
- [ ] **Step 5:** Commit.

## Task 3: Cablear el gate en los 8 puntos de aprobación + pruebas

**Files (Modify, insertar la llamada al gate tras elegibilidad y antes del write):**
- `backend/src/Gente360.Api/Endpoints/AccionesPersonalEndpoints.cs` (`/aprobar`, SOLO rama no-`EnFirma`)
- `backend/src/Gente360.Api/Endpoints/ActualizacionesEndpoints.cs` (`/aprobar`)
- `backend/src/Gente360.Api/Endpoints/AsistenciaEndpoints.cs` (`/solicitudes/{id}/aprobar`)
- `backend/src/Gente360.Api/Endpoints/HorasExtraEndpoints.cs` (`/aprobar`)
- `backend/src/Gente360.Api/Endpoints/PermisosEndpoints.cs` (`/aprobar`)
- `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs` (`/aprobar`) — ya cableado en Tarea 2;
  confirmar
- `backend/src/Gente360.Api/Endpoints/VacacionesColectivasEndpoints.cs` (`/aprobar`)
- `backend/src/Gente360.Api/Endpoints/AtestadosEndpoints.cs` (`/{tipo}/{aid}/verificar`)
- Modify: `backend/tests/Gente360.Pruebas/Integracion/CatalogosTests.cs` (overload de seed
  `DatosTenant.Usuario(..., string? clave = null, string? totpSecretoBase32 = null)` si no se
  añadió en Tarea 2)
- Test: un test de step-up por endpoint en los archivos de prueba existentes de cada flujo
  (`AccionesPersonalAprobacionTests`, `HorasExtraAprobacionTests`, `PermisosResolucionTests`,
  `VacacionesColectivasTests`, `ActualizacionApiTests`, `AtestadosTests`, `Asistencia/`).

**Interfaces:**
- Consumes: `IVerificadorStepUp.VerificarAsync` (Tarea 2). Cada handler inyecta `IVerificadorStepUp`
  en su delegate y llama `if (await stepUp.VerificarAsync(http, actor, inst, "<entidad>", id, ct)
  is { } err) return err;` justo antes de `AprobarAsync`/`ResolverAsync`/`ActualizarAsync`/
  `ResolverEnBloqueAsync`.

- [ ] **Step 1:** Para cada endpoint, escribir un test mínimo: aprobar sin header → 400 y sin
  cambio de estado; aprobar con clave correcta → éxito. Para acciones, añadir que la rama
  `EnFirma` sigue devolviendo 409 `urlFirma` SIN exigir header (gate exento). Usar el seed con
  clave real.
- [ ] **Step 2:** Correr los nuevos tests → fallan (falta el gate en esos endpoints).
- [ ] **Step 3:** Insertar la llamada al gate en cada handler con la `entidad` correcta
  (`accion_personal`, `actualizacion`, `asistencia`, `horas_extra`, `permiso`,
  `vacaciones_colectiva`, `atestado`; vacaciones ya hecho). En acciones, colocar la llamada DESPUÉS
  del branch `EnFirma` (que sigue devolviendo 409) y tras `Elegibilidad`, antes de `AprobarAsync`.
- [ ] **Step 4:** Correr los tests de los 8 flujos → pasan. Correr además los tests de aprobación
  preexistentes ajustados (ahora exigen header) → pasan.
- [ ] **Step 5:** Commit.

## Task 4: Frontend — diálogo de step-up + cableado en bandejas + UI de config

**Files:**
- Create: `frontend/src/app/shared/step-up/step-up.service.ts`
- Create: `frontend/src/app/shared/step-up/step-up-dialog.component.ts`
- Modify: `frontend/src/app/core/api.service.ts` (o un wrapper) — helper
  `aprobarConStepUp(url: string, body?: unknown)` que abre el diálogo, obtiene la credencial y
  hace el POST con headers `X-StepUp-Metodo`/`X-StepUp-Codigo`; en 400 `step_up_invalido` re-pide.
- Modify: componentes de bandeja que invocan `/aprobar` (vacaciones, permisos, acciones de
  personal [rama no-firma], horas extra, atestados `verificar`, actualizaciones, asistencia,
  vacaciones colectivas) para usar `aprobarConStepUp`.
- Create/Modify: pantalla de parametrización de admin para `GET/PUT /aprobaciones/config/step-up`
  (fijar `Modo`), junto a las demás parametrizaciones.
- Test: `frontend/src/app/shared/step-up/step-up.service.spec.ts` (Vitest) — adjunta headers,
  reintenta en `step_up_invalido`.

**Interfaces:**
- Consumes: el contrato de headers `X-StepUp-*` (Tareas 2/3) y `GET /aprobaciones/config/step-up`
  (Tarea 1) para saber si ofrecer TOTP.

- [ ] **Step 1:** Escribir `step-up.service.spec.ts`: dado un POST que responde 400
  `step_up_invalido` y luego 200, el servicio re-pide credencial y reintenta; adjunta los headers.
- [ ] **Step 2:** Correr Vitest → falla.
- [ ] **Step 3:** Implementar `StepUpService` + `step-up-dialog` (standalone, signals, OnPush, sin
  tildes literales en el template) + el helper en `ApiService`. Cablear las bandejas para que la
  aprobación pase por `aprobarConStepUp`. Añadir la UI de config de `Modo`.
- [ ] **Step 4:** Correr Vitest → pasa. `npm run build` del frontend verde.
- [ ] **Step 5:** Commit.

## Self-review

- **Cobertura del spec:** config por institución (T1), gate clave/TOTP + anti-replay + bitácora
  (T2), los 8 puntos de aprobación + exención `EnFirma` + seed real (T3), frontend + UI config
  (T4). ✓
- **Review Focus:** credencial ausente (T2/T3), reuso TOTP (T2), modo Clave + totp (T2), `EnFirma`
  (T3), hash "x" (T3 seed real). ✓
- **Tipos consistentes:** `VerificarAsync(http, actor, inst, entidad, entidadId, ct) → IResult?`
  usado igual en T2 y T3; `ObtenerOEfimeroAsync`/`GuardarAsync` igual en T1/T2. ✓
- **Proporción:** 4 tareas, sin cuerpos de método copiados; firmas + nombres de test. ✓
