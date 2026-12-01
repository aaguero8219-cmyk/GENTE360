# Autoservicio del funcionario (Incremento 8) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dar al funcionario autoservicio de **su propio** expediente (ver datos/nombramientos/antigüedad/atestados/documentos, registrar sus atestados, actualizar su contacto, descargar sus documentos) vía endpoints `/me/*`, unificado en un portal "Lo mío".

**Architecture:** Endpoints `/me/*` con `RequireAuthorization()` (sin permiso de RH) que resuelven la persona del llamante con el patrón `Propia` (actor.PersonaId; 409 si no hay persona ligada) y **reusan los servicios/repos de negocio existentes**. Tres piezas nuevas de infraestructura: update de contacto de persona, `ObtenerAsync` de documento + descarga por stream, y un DTO de "mi persona". Frontend: API de autoservicio + portal "Lo mío" + pantalla "Mi expediente". **Sin migración** (ni esquema ni permisos nuevos).

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL + RLS, xUnit + Testcontainers; Angular 22 standalone + signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-01-gente360-inc8-autoservicio-design.md`

## Global Constraints

- **Patrón `Propia` (obligatorio en cada `/me/*`):** grupo `MapGroup("/me/...").RequireAuthorization()` (NUNCA `RequierePermiso`); resolver persona con el helper que carga el actor (ActorHelper.CargarAsync) y toma `actor.PersonaId`; si es null → **409** `{ error = "Tu usuario no está ligado a un funcionario." }`; si no hay institución o el actor/institución no cuadra → 403. Copiar el helper `Propia` de `MisVacacionesEndpoints.cs` verbatim. La persona ligada ES la autoridad: **no** hay chequeo de población ni de permiso.
- **Aislamiento:** toda consulta/escritura filtra `InstitucionId == inst` y opera SOLO sobre `actor.PersonaId`. Un `/me/*` jamás toca otra persona.
- **Contacto editable = SOLO `Correo`, `Telefono`, `Direccion`.** Nunca identidad (cédula/nombre/apellidos/nacimiento) ni empleo (unidad/estado/fechas/programa). El update es un `ExecuteUpdate` de esas 3 columnas.
- **Documentos en `/me` = SOLO `Confidencialidad == "normal"`.** Nunca listar ni descargar `confidencial`/`reservado` en autoservicio.
- **Atestados self-service:** reusar `AtestadoAlta` + `Construir` + `AtestadoRepositorio.AgregarAsync(inst, actor.Id, x)`. Scope de edición/reenvío: `CreadoPor == actor.Id && PersonaId == actor.PersonaId`, y editar SOLO en `RequiereSubsanacion`. Nacen Pendiente (lo fuerza el repo).
- **Sin migración.** Ningún cambio de esquema ni permiso nuevo.
- Enums como string en DTOs. Encoding: en `.cs`/`.ts` nunca acentos/ñ literales (usar `\u00XX`); verificar sobre el blob commiteado (`git show :<ruta> | grep -nP "[^\x00-\x7F]"` vacío).
- Reusar servicios existentes: `IExpedienteConsulta.ObtenerResumenAsync`, `INombramientoRepositorio.ListarAsync`, el servicio/calculadora de antigüedad, `IAtestadoRepositorio.ListarAsync/AgregarAsync`, `IDocumentoRepositorio.ListarAsync`, `IAlmacenObjetos.AbrirAsync`.

## Review Focus

- **Self-authority / aislamiento:** ningún `/me/*` permite ver ni modificar datos de otra persona; `actor.PersonaId` es la única clave; un actor de A nunca ve/afecta datos de B. Suites en T1–T4.
- **Contacto acotado:** `PUT /me/persona/contacto` cambia ÚNICAMENTE Correo/Telefono/Direccion; un cuerpo que incluya unidad/estado/nombre/fechas no los altera. T2.
- **Confidencialidad de documentos:** `/me/documentos` y la descarga `/me` nunca sirven `confidencial`/`reservado` ni un documento de otra persona (404). T4.
- **Scope de atestados self:** no se puede dar de alta/editar un atestado de otra persona; editar solo en RequiereSubsanación (409 si no); la separación de deberes de Inc 3 sigue intacta. T3.
- **Usuario sin persona ligada:** todos los `/me/*` responden **409** (nunca 500/NRE) cuando `PersonaId` es null. T1.

---

## File Structure

- `backend/src/Gente360.Api/Endpoints/MiExpedienteEndpoints.cs` — nuevos `/me/persona`, `/me/expediente`, `/me/nombramientos`, `/me/antiguedad`, `/me/documentos` (lecturas) + `PUT /me/persona/contacto`. `MapMiExpediente` en Program.cs. Incluye/mueve el helper `Propia` a un lugar compartido (`Api/Seguridad/`) si conviene, o se copia.
- `backend/src/Gente360.Api/Endpoints/MisAtestadosEndpoints.cs` — `GET /me/atestados`, `POST /me/atestados/{tipo}`, `PUT /me/atestados/{tipo}/{aid}`, `POST /me/atestados/{tipo}/{aid}/reenviar` (reusan `AtestadoAlta`/`Construir` de `AtestadosEndpoints`).
- `backend/src/Gente360.Api/Endpoints/DocumentosEndpoints.cs` — agregar descarga RH `GET /personas/{id}/documentos/{docId}`; y `GET /me/documentos/{docId}` (self) en MiExpediente o aquí. Helper de streaming compartido.
- `backend/src/Gente360.Dominio/Expediente/IPersonaRepositorio.cs` + `Infraestructura/Expediente/PersonaRepositorio.cs` — `ActualizarContactoAsync`.
- `backend/src/Gente360.Dominio/Documentos/IDocumentoRepositorio.cs` + impl — `ObtenerAsync(inst, id, ct)`.
- `backend/tests/Gente360.Pruebas/Integracion/MiExpediente*Tests.cs`, `MisAtestadosTests.cs`, `DocumentosDescargaTests.cs`.
- `frontend/src/app/core/api/autoservicio.api.ts`; `features/portal/portal.{ts,html}` (reorganización); `features/mi-expediente/mi-expediente.{ts,html,spec.ts}`; `app.routes.ts`; `shared/layout/shell.ts`.
- `docs/despliegue-inc8.md`.

---

### Task 1: Backend — lecturas `/me` del expediente

**Files:** Create `MiExpedienteEndpoints.cs`; Modify `Program.cs` (`MapMiExpediente`). Test `MiExpedienteLecturaTests.cs`.

**Interfaces:**
- Produces: `GET /me/persona` (DTO `MiPersonaDto` con identidad read-only + contacto + contactosEmergencia/beneficiarios [desde los JSON, read] + unidad/estado/fechas + **nombre**); `GET /me/expediente` (`ExpedienteResumen` reusando `IExpedienteConsulta.ObtenerResumenAsync(inst, actor.PersonaId, ct)`); `GET /me/nombramientos` (reusa `INombramientoRepositorio.ListarAsync`); `GET /me/antiguedad` (reusa el servicio/calculadora actual con `persona.FechaBaseAntiguedad`); `GET /me/documentos` (reusa `IDocumentoRepositorio.ListarAsync`, **filtrando `Confidencialidad == "normal"`**). Helper `Propia` (copiado de MisVacacionesEndpoints) devuelve `(inst, personaId, actorId, IResult? error)`.

- [ ] **Step 1:** Tests (Testcontainers, usuario ligado + usuario sin ligar + 2 instituciones): (a) con persona ligada, cada GET devuelve los datos de **su** persona; (b) usuario SIN persona ligada → **409** en todos; (c) `/me/documentos` NO incluye documentos `confidencial`/`reservado`; (d) aislamiento: el `/me/*` del actor de A jamás trae filas de B.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar el grupo `/me` con `Propia`; `MiPersonaDto` + los reads reusando los servicios. Registrar `app.MapMiExpediente()`.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(autoservicio): lecturas /me del expediente`.

### Task 2: Backend — actualizar datos de contacto

**Files:** Modify `IPersonaRepositorio.cs` + `PersonaRepositorio.cs` (`ActualizarContactoAsync`); `MiExpedienteEndpoints.cs` (`PUT /me/persona/contacto`). Test `MiContactoTests.cs`.

**Interfaces:**
- Consumes T1 (`Propia`). Produces `Task ActualizarContactoAsync(long institucionId, long personaId, string? correo, string? telefono, string? direccion, long usuarioId, CancellationToken ct)` (ExecuteUpdate SOLO de `Correo/Telefono/Direccion` + bitácora `persona_contacto_actualizado`) y `PUT /me/persona/contacto` con DTO `ContactoAlta(string? Correo, string? Telefono, string? Direccion)`.

- [ ] **Step 1:** Tests: (a) actualiza Correo/Telefono/Direccion de la propia persona y los demás campos (nombre/unidad/estado/fechas/identidad) quedan **intactos**; (b) correo con formato inválido → 400; teléfono/dirección sobre el tope → 400; (c) usuario sin persona → 409; (d) escribe bitácora; (e) aislamiento: no puede tocar otra persona (no hay forma de nombrar otra; el endpoint usa actor.PersonaId).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar el repo (ExecuteUpdate de 3 columnas en una transacción con la bitácora) + el endpoint con validación.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(autoservicio): actualizar datos de contacto`.

### Task 3: Backend — atestados self-service

**Files:** Create `MisAtestadosEndpoints.cs`; Modify `Program.cs` (`MapMisAtestados`). Test `MisAtestadosTests.cs`. (Reusa `AtestadoAlta`/`Construir`/`Guardar` de `AtestadosEndpoints` — si son privados, exponerlos `internal static` sin cambiar su lógica.)

**Interfaces:**
- Consumes T1 (`Propia`), `AtestadoAlta`+`Construir` (AtestadosEndpoints), `IAtestadoRepositorio.AgregarAsync/ListarAsync` + la lógica de edición/reenvío de Inc 3. Produces `GET /me/atestados` (mis 5 tipos con estadoVerificación+observación, reusa `ListarAsync(inst, actor.PersonaId)`), `POST /me/atestados/{tipo}` (alta, `AgregarAsync(inst, actor.Id, x)`), `PUT /me/atestados/{tipo}/{aid}` (editar propio solo en RequiereSubsanación), `POST /me/atestados/{tipo}/{aid}/reenviar`.

- [ ] **Step 1:** Tests: (a) alta propia → 201, nace **Pendiente**, `CreadoPor` = el usuario del funcionario; (b) `GET /me/atestados` lista los propios con estado/observación; (c) editar un atestado propio en **RequiereSubsanación** funciona; en cualquier otro estado → 409; (d) no se puede editar/reenviar un atestado de **otra** persona ni uno que no creó → 404/409; (e) reenviar deja Pendiente; (f) usuario sin persona → 409; (g) aislamiento A/B.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar reusando `Construir` (mapeo por tipo) + `AgregarAsync` + la validación/transición de Inc 3, con el scope self.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(autoservicio): atestados propios (alta, subsanacion, reenvio)`.

### Task 4: Backend — descarga de documentos (self + RH)

**Files:** Modify `IDocumentoRepositorio.cs` + impl (`ObtenerAsync`); `DocumentosEndpoints.cs` (descarga RH + helper de streaming) y `MiExpedienteEndpoints.cs` (descarga self). Test `DocumentosDescargaTests.cs`.

**Interfaces:**
- Consumes T1 (`Propia`), `IAlmacenObjetos.AbrirAsync(referencia, ct)`. Produces `Task<Documento?> ObtenerAsync(long inst, long id, ct)`; helper compartido que arma la respuesta (abre el stream, fija `Content-Disposition: attachment; filename="<nombre>"` y un content-type genérico `application/octet-stream`); `GET /me/documentos/{docId}` (verifica `doc.PersonaId == actor.PersonaId && Confidencialidad == "normal"`, si no → 404) y `GET /personas/{id}/documentos/{docId}` (gated `personas.ver` + `PersonaVisible`).

- [ ] **Step 1:** Tests: (a) self descarga su documento `normal` → 200, `Content-Disposition` con el nombre, y los **bytes** coinciden con lo subido; (b) self intentando un documento `confidencial`/`reservado` o de **otra** persona → 404; (c) usuario sin persona → 409; (d) RH descarga con `personas.ver` + población → 200; sin permiso → 403; fuera de población → 404; (e) aislamiento entre instituciones (doc de B no se descarga con contexto de A).
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `ObtenerAsync` + el helper + los 2 endpoints. Sembrar un documento en las pruebas subiéndolo por el POST existente para tener una `referencia` real en el almacén.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Verificar encoding. Commit `feat(autoservicio): descarga de documentos (self y RH)`.

### Task 5: Frontend — API de autoservicio + Portal "Lo mío"

**Files:** Create `core/api/autoservicio.api.ts`; Modify `features/portal/portal.{ts,html}`, `shared/layout/shell.ts`. Test `portal.spec.ts` (actualizar).

**Interfaces:**
- Consumes T1–T4. Produces `AutoservicioApi` (métodos tipados: `miPersona()`, `miExpediente()`, `misNombramientos()`, `miAntiguedad()`, `misAtestados()`, `misDocumentos()`, `actualizarContacto(dto)`, `registrarAtestado(tipo,alta)`, `editarAtestado(tipo,id,alta)`, `reenviarAtestado(tipo,id)`, `descargarDocumento(id, nombre)` reusando `ApiService.descargar`). Interfaces TS que espejan los DTOs.

- [ ] **Step 1:** Specs Vitest: (a) el portal carga el resumen de "Mi expediente" (nombre + nombramiento vigente + antigüedad + conteo de atestados) desde `miExpediente()` y lo muestra junto a las tarjetas existentes (vacaciones/permisos/incapacidades/seguridad); (b) maneja el 409 (usuario sin persona) mostrando el aviso en lugar de romper.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar `AutoservicioApi` y reorganizar `portal` en el landing "Lo mío" (tarjeta de Mi expediente con enlace a `/mi-expediente`, además de lo que ya tiene). Agregar el ítem de nav **"Mi expediente"** (`/mi-expediente`, solo auth) en el grupo "Autoservicio".
- [ ] **Step 4:** Run specs → PASS; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(autoservicio): API y portal Lo mio`.

### Task 6: Frontend — pantalla "Mi expediente"

**Files:** Create `features/mi-expediente/mi-expediente.{ts,html,spec.ts}`; Modify `app.routes.ts`. Test incluido.

**Interfaces:** Consumes T5 (`AutoservicioApi`).

- [ ] **Step 1:** Specs Vitest: (a) muestra Datos personales (identidad read-only + formulario de contacto con los valores) y al guardar llama `actualizarContacto`; (b) muestra Nombramientos, Antigüedad, Atestados (con estado) y Documentos; (c) el botón **Descargar** de un documento llama `descargarDocumento`; (d) el formulario de **alta de atestado** llama `registrarAtestado` y, en un atestado en RequiereSubsanación, aparece editar/reenviar.
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implementar la pantalla (signals, OnPush, `@if`/`@for`, nunca `[(ngModel)]`): secciones Datos personales (+form contacto), Nombramientos, Antigüedad, Atestados (lista + form alta + editar/reenviar en subsanación), Documentos (lista + descargar). Ruta `mi-expediente` (solo auth). Reusar formularios de atestado existentes si es práctico.
- [ ] **Step 4:** Run specs → PASS; `ng build` OK.
- [ ] **Step 5:** Verificar encoding `.ts`. Commit `feat(autoservicio): pantalla Mi expediente`.

---

## Cierre (tras las 6 tareas)

- Revisión de rama completa en el modelo más capaz; una ola de fix; re-review.
- Merge fast-forward a `main` + push; **sin migración** que aplicar; reiniciar el backend; demo en vivo (un usuario ligado ve su expediente, actualiza contacto, registra un atestado, descarga un documento; un usuario sin ligar recibe el 409).
- `docs/despliegue-inc8.md` (runbook) y actualizar la memoria del proyecto.

## Self-review (hecha)

- **Cobertura del spec:** Mi expediente lectura (T1), contacto (T2), atestados propios con subsanación (T3), descarga self+RH (T4), portal unificado (T5), pantalla Mi expediente (T6). Los 4 rulings de diseño (contacto=3 campos, docs normal-only, atestados reusan Inc 3, portal unificado) están cubiertos.
- **Review Focus → tarea dueña:** aislamiento/409 (T1), contacto acotado (T2), confidencialidad docs (T4), scope atestados (T3), 409 sin persona (T1). Cada uno con su test.
- **Sin migración:** confirmado; ningún task agrega esquema/permiso.
- **Tipos consistentes:** `Propia` (T1) reusado por T2–T4; `AutoservicioApi` (T5) consumido por T6; DTOs espejan los records del backend.
