# Gente 360 — Incremento 3: Verificación de atestados

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Flujo de verificación documental de atestados: un revisor con `atestados.verificar` toma, verifica, rechaza o pide subsanación (con motivo + auditoría), acotado por población y con separación de deberes; subsanar permite editar el atestado y reenviarlo. Bandeja de verificación + acciones en el Expediente 360.

**Architecture:** Una migración agrega 5 columnas de auditoría a la base `Atestado` (vía `ConfigurarAtestado<T>`, en las 5 tablas) y siembra el permiso `atestados.verificar` (las tablas ya son RLS y el app role ya tiene UPDATE — sin GRANT/policy nuevos). El repo suma get-one/actualizar; se agregan endpoints de transición + bandeja + edición. El front suma una bandeja, acciones en el expediente y reutiliza el formulario de atestados en modo edición.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL (migraciones), Angular 22 signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-11-30-gente360-inc3-aprobacion-atestados-design.md`.

## Global Constraints

- **Migración EF** en `backend/src/Gente360.Infraestructura/Migraciones/` (desde `backend/`: `dotnet ef migrations add <N> --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`). Las 5 columnas van en las 5 tablas de atestados (ya RLS, con GRANT UPDATE) — **sin policy/GRANT nuevos**. El permiso `atestados.verificar` se siembra por SQL de migración (`INSERT ... ON CONFLICT DO NOTHING`); el app role no puede insertar en `permiso`.
- **Encoding:** NO tildes/ñ literales en C# ni `.ts`/templates — `\u00XX`; archivos 100% ASCII. **La herramienta de edición DROPEA el backslash** dejando ASCII-basura (`v00e1lido`): antes de cada commit, por archivo, verificar **(a)** `LC_ALL=C grep -nP "[^\x00-\x7f]" <f>` vacío (salvo BOM de EF) **y (b)** conteos iguales `grep -oE "00(e1|e9|ed|f3|fa|f1|fc|f6|d3)" <f> | wc -l` == `grep -oE '\\u00(...)' <f> | wc -l`. Verificar sobre el **blob commiteado** (`git show <commit>:<ruta>`), no el working tree. HTML entities (`&oacute;`) OK en texto de templates `.html`.
- **Angular 22:** signals + `@if`/`@for`; NUNCA `[(ngModel)]`; aliases `@core/@shared/@features/@env`; claims `p['claim']`; rutas eager. ng test = `npx ng test --watch=false`.
- **Autorización + alcance:** las acciones de revisor gatean `atestados.verificar` (`IAutorizacion.Puede(actor,"atestados","verificar")`); editar/reenviar gatean `expediente.editar`. TODA acción por-atestado valida que la persona del atestado esté en el **alcance por población** del actor (`AlcanceHelper.PersonaVisibleAsync`/`EnAlcanceAsync` → **404** si no). **Separación de deberes:** verificar/rechazar/subsanar un atestado cuyo `CreadoPor == actor` → **409**.
- **Transiciones válidas** se validan en el servidor; transición ilegal → **409**. Rechazar y pedir subsanación exigen **motivo** (`Observacion`, 1-1000 chars) → sin motivo **400**.
- **Estados** se guardan como string (ya es `varchar(20)`), sin cambio de columna para los estados.

## Review Focus

- Separación de deberes: el creador no puede verificar/rechazar/subsanar su propio atestado (409), aun con el permiso y en alcance. (T2)
- Alcance: un revisor con alcance acotado solo ve en la bandeja y solo puede actuar sobre atestados de personas de su unidad+descendientes; fuera de alcance → 404. (T2, T4)
- Transiciones ilegales → 409 (p. ej. verificar un Rechazado; reenviar algo que no está en RequiereSubsanación; tomar un Verificado). (T2, T3)
- Editar un atestado **Verificado** lo regresa a **Pendiente**; editar uno en RequiereSubsanación y reenviar lo pasa a Pendiente limpiando la observación. (T3)
- Motivo obligatorio en rechazar/subsanar (400 si falta); se persiste y se ve. (T2)
- Aislamiento entre instituciones en bandeja y acciones. (T2, T4)

---

## File Structure
**Backend:** `Dominio/Expediente/Atestados/EstadoVerificacion.cs` (base +5 campos), `IAtestadoRepositorio.cs` (métodos nuevos), `Infraestructura/Expediente/AtestadoRepositorio.cs`, `Api/Endpoints/AtestadosEndpoints.cs` (transiciones + bandeja + PUT), migración nueva, tests en `Integracion/`.
**Frontend:** `core/api/expediente.api.ts` (verify/edit/bandeja methods + DTO audit fields), `features/atestados/atestado-form.*` (modo edición), `features/atestados/motivo-form.*` (NUEVO, espejo de cese-form), `features/bandeja/bandeja-atestados.*` (NUEVO), `features/expediente/expediente.*` (audit + acciones), `app.routes.ts`, `shared/layout/shell.ts`.

---

## Task 1: Dominio + migración + auditoría + permiso

**Files:** Modify `EstadoVerificacion.cs` (base Atestado), `Gente360DbContext.cs` (`ConfigurarAtestado<T>`), `AtestadoRepositorio.cs` (set CreadoPor al crear), `AtestadosEndpoints.cs` (GET projection + audit); Create migration. Test: `AtestadosTests` (los campos nacen nulos salvo CreadoPor).

**Interfaces (produce):** base `Atestado` suma `long? CreadoPor`, `long? EnRevisionPor`, `long? VerificadoPor`, `DateTimeOffset? FechaVerificacion`, `string? Observacion`. Columnas: `creado_por`, `en_revision_por`, `verificado_por`, `fecha_verificacion`, `observacion` (varchar 1000) — configuradas una vez en `ConfigurarAtestado<T>` (tras `fecha_creacion`). Permiso `atestados.verificar` sembrado.

- [ ] **Step 1:** Agregar los 5 campos al base `Atestado`; configurarlos en `ConfigurarAtestado<T>`.
- [ ] **Step 2:** `AgregarAsync` setea `CreadoPor = usuarioId` al crear.
- [ ] **Step 3:** Extender la proyección del `GET` (los 5 arrays) con `creadoPor, enRevisionPor, verificadoPor, fechaVerificacion, observacion`.
- [ ] **Step 4:** `dotnet ef migrations add AtestadoVerificacionCampos ...` (AddColumn ×5 columnas ×5 tablas) + en el mismo `Up()` un `migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('atestados','verificar') ON CONFLICT (recurso, accion) DO NOTHING;")` y el Down borra el permiso. Revisar que no haya GRANT/policy.
- [ ] **Step 5 (test):** crear un atestado → `creadoPor` = el usuario, el resto nulo, estado Pendiente.
- [ ] **Step 6:** commit `feat(atestados): campos de auditoria + permiso atestados.verificar`.

## Task 2: Transiciones de revisor (tomar/verificar/rechazar/subsanar)  _(dep T1)_

**Files:** Modify `IAtestadoRepositorio.cs`, `AtestadoRepositorio.cs`, `AtestadosEndpoints.cs`. Test: `AtestadosTests.cs` (+ actualizar `No_existe_endpoint_de_verificacion_en_inc1`), `PoblacionTests.cs`.

**Interfaces:**
- Repo: `Task<Atestado?> ObtenerAsync(long inst, string tipo, long id, CancellationToken ct)` (tracked; switch sobre las 5 DbSets por `tipo` plural grados/certificaciones/capacitaciones/experiencias/idiomas); `Task ActualizarAsync(Atestado atestado, string accion, long? usuarioId, string? valorNuevo, CancellationToken ct)` (SaveChanges + bitácora, patrón de `AgregarAsync`).
- Endpoints (en el grupo `/personas/{id:long}/atestados`, nuevas rutas `/{tipo}/{aid:long}/<accion>`), cada una: carga la persona + `AlcanceHelper.PersonaVisibleAsync` → 404 fuera de alcance; gate `atestados.verificar` (helper `Puede(http, ctx, "atestados","verificar")` — ajustar `Puede` para recibir el recurso, o un helper nuevo); valida la transición; bitácora.
  - `POST .../tomar` → Pendiente|EnRevisión → EnRevisión, `EnRevisionPor=actor`. (Lock suave: permitido re-tomar.)
  - `POST .../verificar` → Pendiente|EnRevisión → Verificado (`VerificadoPor`, `FechaVerificacion=UtcNow`, limpia EnRevisionPor). **Separación de deberes**: `CreadoPor==actor` → 409.
  - `POST .../rechazar` body `{ motivo }` → Rechazado; motivo 1..1000 (400 si falta); guarda `Observacion`. Separación de deberes.
  - `POST .../subsanacion` body `{ motivo }` → RequiereSubsanación; motivo oblig.; `Observacion`. Separación de deberes.
  - Transición ilegal → 409.

- [ ] **Step 1 (tests):** verificar/rechazar/subsanar felices + estado/observación; motivo faltante→400; transición ilegal→409; separación de deberes→409; actualizar `No_existe_endpoint_de_verificacion_en_inc1` (ahora existen); extender `PoblacionTests.Subrecursos...` o un test nuevo: revisor acotado 404 fuera de alcance, 200 dentro; aislamiento entre instituciones. Usar `DatosTenant`/`FabricaApi`; sembrar `atestados.verificar` (ya en el catálogo por T1) a un usuario.
- [ ] **Step 2-4:** fallan → implementar repo+endpoints → verdes.
- [ ] **Step 5:** commit `feat(atestados): transiciones de verificacion con alcance y separacion de deberes`.

## Task 3: Edición para subsanación + reenviar  _(dep T1)_

**Files:** Modify `IAtestadoRepositorio.cs`, `AtestadoRepositorio.cs`, `AtestadosEndpoints.cs`. Test: `AtestadosTests.cs`.

**Interfaces:**
- `PUT /personas/{id}/atestados/{tipo}/{aid}` body `AtestadoAlta` (el mismo DTO union del alta) → **204**. Gate `expediente.editar` + alcance. Permitido solo si el atestado está en `RequiereSubsanación` **o** `Verificado`; si `Verificado` → tras aplicar cambios pasa a **Pendiente** (limpia VerificadoPor/FechaVerificacion); otros estados → 409. Revalida los campos del tipo (misma validación que el alta) y los catálogos (grado). Repo: `Task ActualizarContenidoAsync(...)` que aplica los campos sobre la entidad tracked por tipo.
- `POST /personas/{id}/atestados/{tipo}/{aid}/reenviar` → RequiereSubsanación → **Pendiente** (limpia Observacion, EnRevisionPor). Gate `expediente.editar` + alcance. Bitácora `atestado_reenviado`.

- [ ] **Step 1 (tests):** editar en RequiereSubsanación mantiene el estado y cambia campos; editar un Verificado lo regresa a Pendiente; editar en Pendiente/EnRevisión/Rechazado → 409; reenviar desde RequiereSubsanación → Pendiente limpiando observación; reenviar desde otro estado → 409; validación de campos en la edición (400).
- [ ] **Step 2-4:** fallan → implementar → verdes.
- [ ] **Step 5:** commit `feat(atestados): edicion de subsanacion y reenviar`.

## Task 4: Front — bandeja de verificación + formulario de motivo  _(dep T2)_

**Files:** Modify `expediente.api.ts` (o `core/api/atestados.api.ts` nuevo), `app.routes.ts`, `shell.ts`; Create `features/atestados/motivo-form.*`, `features/bandeja/bandeja-atestados.*`.

**Interfaces:**
- Backend bandeja (lo agrega esta tarea en el backend también): `GET /atestados/bandeja?pagina&tamano` → `{ items: ItemBandeja[]; total }` con los atestados `Pendiente`+`EnRevisión` de la institución del actor, acotados por población; `ItemBandeja = { tipo, id, personaId, personaNombre, titulo, estado, enRevisionPor?, fechaCreacion }`. Gate `atestados.verificar`. (Repo: query a las 5 tablas por estado pendiente + join persona para nombre/unidad + filtro por `AlcanceVisible` + orden por fecha + paginación; por-tabla y concatenar en memoria es aceptable.) Test de integración de la bandeja (alcance + aislamiento).
- Front: `AtestadosApi` (o extender `ExpedienteAcciones`): `bandeja(pagina): Promise<PaginaBandeja>`, `tomar/verificar(persona,tipo,id)`, `rechazar/subsanar(persona,tipo,id,motivo)`. `BandejaAtestadosComponent` (ruta `/bandeja-atestados`, `permisoGuard('atestados.verificar')`, ítem de menú `permiso:'atestados.verificar'`) mirando `seguridad.ts` (lista paginada race-safe) con las acciones por fila; el motivo se captura con `MotivoFormComponent` (espejo de `cese-form.ts`: textarea signal + validación 1..1000 + outputs `confirmado(motivo)`/`cancelado`) abierto inline.

- [ ] Pasos TDD: backend bandeja (test de alcance/aislamiento); front bandeja lista + acciones (mock), motivo-form valida y emite; gating. `ng test`/`ng build` + backend filter verdes. Commit `feat(atestados): bandeja de verificacion y formulario de motivo`.

## Task 5: Front — acciones y edición en el Expediente 360  _(dep T2, T3, T4)_

**Files:** Modify `expediente.ts`+`.html`, `atestado-form.ts`+`.html`, `expediente.api.ts`.

**Interfaces:** En `FilaAtestado` cargar `id`, `tipo` (normalizar singular↔plural), `observacion`, `verificadoPor`, `fechaVerificacion`. Mostrar la observación + quién/cuándo verificó, y (si `tienePermiso('atestados.verificar')`) las acciones tomar/verificar/rechazar/subsanar (reusando `MotivoFormComponent`). Para subsanación: un botón "Editar" (si `expediente.editar` y estado RequiereSubsanación/Verificado) abre `AtestadoFormComponent` en **modo edición** (input nuevo `atestado`/`modo`: pre-llena `valores`, bloquea el selector de tipo, al guardar llama `ExpedienteAcciones.editarAtestado(persona,tipo,id,dto)` → PUT) + un botón "Reenviar" (RequiereSubsanación → `reenviar`). Refrescar la lista tras cada acción.

- [ ] Pasos TDD (specs de expediente/atestado-form): la fila muestra estado+observación; las acciones postean a la ruta correcta; el form en modo edición pre-llena y hace PUT; gating. `ng test`/`ng build` verdes. Commit `feat(atestados): verificacion y edicion en el expediente`.

## Task 6: Runbook de despliegue (Inc 3)

**Files:** Create `docs/despliegue-inc3.md`. Aplicar la migración `AtestadoVerificacionCampos` (AddColumn ×5 tablas + siembra `atestados.verificar`; sin GRANT/policy); otorgar `atestados.verificar` a los roles revisores (SQL idempotente de `database/deploy/...`); verificación post-deploy (tomar→verificar un atestado de prueba; rechazar sin motivo→400; separación de deberes). Commit `docs(despliegue): runbook inc 3`.

---

## Orden de ejecución
T1 → T2 → T3 (backend) → T4 → T5 (frontend; T4 dep T2, T5 dep T2/T3/T4) → T6 (docs). Revisión por tarea; revisión de rama Opus; finishing-a-development-branch (merge+push); aplicar la migración a dev y mostrar en vivo (bandeja → tomar/verificar; subsanar → editar → reenviar).
