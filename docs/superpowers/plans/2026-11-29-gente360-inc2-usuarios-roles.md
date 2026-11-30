# Gente 360 — Incremento 2: Administración de usuarios y roles

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Administrar usuarios y roles desde la aplicación: alta/edición/activación de usuarios, asignación de roles, gestión de roles con sus permisos del catálogo, cambio de contraseña (obligatorio al primer ingreso + autoservicio). Todo institución-scoped.

**Architecture:** Una migración agrega `usuario.debe_cambiar_clave` y `rol.activo` (tablas ya RLS, ya con GRANT UPDATE para el app role — sin GRANT/policy nuevos). El login emite un claim `debe_cambiar_clave`; un middleware server-side bloquea (409) toda petición salvo cambiar la clave mientras el claim esté. Se extienden los endpoints de usuarios y se crea la API de roles. El front suma el flujo de cambio obligatorio, las pantallas de Usuarios (CRUD) y Roles.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL (migraciones), BCrypt, JwtBearer; Angular 22 standalone+signals, Vitest.

**Spec:** `docs/superpowers/specs/2026-11-29-gente360-inc2-usuarios-roles-design.md` (rulings allí).

## Global Constraints

- **Migración EF** en `backend/src/Gente360.Infraestructura/Migraciones/` (desde `backend/`: `dotnet ef migrations add <N> --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`). Las columnas van sobre tablas ya RLS y con GRANT UPDATE para `gente360_app` — **sin policy ni GRANT nuevos**.
- **Encoding:** NO tildes/ñ literales en strings de C# ni en `.ts`/templates — usar `\u00XX`; archivos 100% ASCII. `.md`/`.json`/`.sql`-comentarios con tildes reales OK. La herramienta de edición de este repo corrompe `\u`: verificar con `LC_ALL=C grep -rnP "[^\x00-\x7f]" <archivos>` antes de cada commit.
- **Angular 22:** signals + `@if`/`@for`; NUNCA `[(ngModel)]` (usar `[ngModel]+(ngModelChange)` o el idiom `cambiar()` de catalogos). Rutas eager (`component:`). Aliases `@core/@shared/@features/@env`. `tsconfig` tiene `noPropertyAccessFromIndexSignature` → leer claims JWT como `p['claim']`. JWT en `localStorage` `g360_token`.
- **Seguridad del cambio de clave:** el código inválido / el bloqueo de cambio obligatorio responden con un status que el front NO trate como logout. El interceptor desloguea en **401**; por eso: clave actual incorrecta en `/me/clave` → **400**; bloqueo por cambio obligatorio → **409** con body `{ code: "cambio_clave_requerido" }`.
- **Autorización server-side:** los endpoints autorizan por su cuenta (`Actor(http, "editar")` / `IAutorizacion.Puede`); el gating del front solo oculta controles. Permisos del actor siempre desde BD (`ActorHelper.CargarAsync`), nunca del claim.
- **Invariante "no quedar sin administrador":** tras cualquier operación, la institución debe conservar **≥1 usuario activo con ≥1 rol activo `es_admin=true`**. Si la operación lo violaría → **409**.
- **Clave temporal** nunca en claro salvo en la respuesta del alta/reset (una sola vez); hash con `HashContrasena.Hash` (BCrypt).

## Review Focus

- Login de un usuario con `debe_cambiar_clave` (con y sin MFA) → el token lleva el claim; cualquier endpoint protegido da **409** `cambio_clave_requerido` salvo `POST /me/clave` y `/salud`; tras cambiarla, acceso normal con token nuevo sin el claim. (T2)
- Invariante sin-admin: desactivar el último usuario admin, quitarle el rol admin, desmarcar `es_admin` del último rol admin con usuarios activos, o desactivar ese rol → **409**, sin dejar la institución sin administrador. (T3, T4)
- Aislamiento: un admin de A no lista/crea/edita usuarios ni roles de B; crear rol/usuario con `institucion_id` ajeno es imposible (RLS + filtro). (T3, T4)
- Alta de usuario con correo ya existente en la institución → **409**; asignar un `rolId` de otra institución → **404/400**. (T3)
- Clave actual incorrecta en `POST /me/clave` → **400** (no 401, no desloguea); clave nueva que no cumple la política mínima → **400** sin cambiar nada. (T2)
- Rol creado con un conjunto de permisos → un usuario con ese rol ejerce exactamente esos `permisos` en el claim (no más). (T4)

---

## File Structure

**Backend:**
- Entidades: `Gente360.Dominio/Seguridad/Usuario.cs` (+`DebeCambiarClave`), `Rol.cs` (+`Activo`).
- `Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (config de las 2 columnas).
- Migración nueva en `Migraciones/`.
- `Gente360.Infraestructura/Seguridad/JwtEmisor.cs` (claim condicional).
- `Gente360.Infraestructura/Seguridad/GeneradorClaves.cs` (NUEVO: extraer `GenerarClave` del `Sembrador`; `Sembrador` pasa a usarlo).
- `Gente360.Api/Middleware/CambioClaveObligatorioMiddleware.cs` (NUEVO) + registro en `Program.cs`.
- `Gente360.Api/Endpoints/CuentaEndpoints.cs` (NUEVO: `POST /me/clave`) + registro.
- `Gente360.Api/Endpoints/UsuariosEndpoints.cs` (extender: POST, PUT, PUT roles, POST reset-clave).
- `Gente360.Api/Endpoints/RolesEndpoints.cs` (NUEVO: GET/POST/PUT/DELETE roles, GET /permisos) + registro.
- Tests en `tests/Gente360.Pruebas/Integracion/`.

**Frontend:**
- `core/auth/sesion.store.ts` (+`debeCambiarClave`), `core/auth/auth.interceptor.ts` (+rama 409), `core/auth/cambio-clave.guard.ts` (NUEVO), `core/api/errores-api.ts` (+`code`).
- `core/api/cuenta.api.ts` (NUEVO: `cambiarClave`), `core/api/usuarios.api.ts` (extender), `core/api/roles.api.ts` (NUEVO).
- `features/auth/cambiar-clave.ts`+`.html`+`.spec.ts` (NUEVO, fuera del shell), hooks en `features/auth/login.ts` y `mfa.ts`.
- `features/usuarios/usuarios.*` (extender a CRUD), `features/roles/roles.*` (NUEVO), `features/portal/portal.*` (+sección cambiar mi clave).
- `app.routes.ts` (+/roles, +/cambiar-clave, +cambioClaveGuard en el shell), `shared/layout/shell.ts` (+item Roles).

---

## Task 1: Fundación backend (columnas + claim + generador de claves)

**Files:** Modify `Usuario.cs`, `Rol.cs`, `Gente360DbContext.cs`, `JwtEmisor.cs`, `Sembrador.cs`; Create migration, `GeneradorClaves.cs`. Test: `tests/.../Integracion/CambioClaveClaimTests.cs`.

**Interfaces (produce):**
- `Usuario.DebeCambiarClave` (bool, default false), `Rol.Activo` (bool, default true).
- `GeneradorClaves.Nueva()` → string (mover la lógica actual de `Sembrador.GenerarClave()`; `Sembrador` ahora llama a `GeneradorClaves.Nueva()`).
- `JwtEmisor.Emitir`: agrega `claims["debe_cambiar_clave"] = true` **solo si** `usuario.DebeCambiarClave` (tras el bloque de `permisos`).

- [ ] **Step 1:** Agregar `DebeCambiarClave` a `Usuario` y `Activo` a `Rol`; configurar columnas en `Gente360DbContext` (`debe_cambiar_clave` default false; `activo` default true — ver bloques `usuario` y `rol`).
- [ ] **Step 2:** `dotnet ef migrations add UsuarioDebeCambiarClaveRolActivo ...` (solo `AddColumn`, sin GRANT/policy).
- [ ] **Step 3:** Crear `GeneradorClaves.Nueva()` extrayendo la lógica de `Sembrador.GenerarClave()`; apuntar `Sembrador` al nuevo helper.
- [ ] **Step 4:** En `JwtEmisor.Emitir`, agregar el claim condicional.
- [ ] **Step 5 (test):** `CambioClaveClaimTests` (FabricaApiJwt): sembrar un usuario con `DebeCambiarClave=true` + hash real, `POST /auth/login`, leer el token (`ReadJsonWebToken`) y asertar `debe_cambiar_clave == true`; un usuario sin el flag → el claim ausente.
- [ ] **Step 6:** Correr filtro + commit `feat(seguridad): columna debe_cambiar_clave + rol.activo + claim`.

## Task 2: Gate de cambio obligatorio + `POST /me/clave`

**Files:** Create `CambioClaveObligatorioMiddleware.cs`, `CuentaEndpoints.cs`; Modify `Program.cs`. Test: `.../Integracion/CambioClaveGateTests.cs`.
**Depende de T1.**

**Interfaces:**
- Middleware (tras `UseAuthentication()`, junto a `ResolucionInstitucionMiddleware`): si `http.User` tiene el claim `debe_cambiar_clave` == true, y la ruta NO es `POST /me/clave` ni `/salud` (ni `/auth/*`), responde **409** `application/problem+json` con `{ code: "cambio_clave_requerido", ... }` y corta. Si no, `next`.
- `POST /me/clave` (grupo `/me`, `RequireAuthorization()`, con rate limit — reusar la policy `"mfa"` o una `"clave"`): body `CambiarClave(string? ClaveActual, string? ClaveNueva)`. Carga el actor (como `MfaEnrolamientoEndpoints`), verifica `ClaveActual` con `HashContrasena.Verificar` (incorrecta → **400**), valida `ClaveNueva` (mínimo 10 chars → si no, 400), setea `ContrasenaHash = Hash(nueva)`, `DebeCambiarClave = false`, SaveChanges, bitácora `clave_cambiada`, y devuelve `TokenRespuesta(jwt.Emitir(usuario))` (token fresco sin el claim).

- [ ] **Step 1 (tests):** `CambioClaveGateTests` (FabricaApiJwt con token real que lleva el claim — sembrar `DebeCambiarClave=true`, loguear, usar ese token): un `GET /usuarios` (u otro protegido) → **409** `cambio_clave_requerido`; `GET /salud` → 200; `POST /me/clave` con clave actual correcta + nueva válida → 200 con token; el token devuelto NO lleva el claim; con ese token nuevo, `GET /usuarios` ya no da 409. Clave actual incorrecta → **400**; clave nueva corta → **400**.
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar middleware + `CuentaEndpoints.MapCuenta` + registro en `Program.cs` (middleware tras auth; `app.MapCuenta()` junto a los demás).
- [ ] **Step 4:** Correr → pasan.
- [ ] **Step 5:** commit `feat(seguridad): gate de cambio obligatorio y POST /me/clave`.

## Task 3: Usuarios CRUD (alta, edición, roles, reset)  _(depende de T1)_

**Files:** Modify `UsuariosEndpoints.cs`. Test: extender `UsuariosTests.cs`.

**Interfaces (nuevas rutas en el grupo `/usuarios`, gate `Actor(http, "editar", ct)`):**
- `POST /usuarios` body `CrearUsuario(string Correo, string Nombre, long[] RolIds)` → **201** `{ id, claveTemporal }`. Valida correo no vacío/único en la institución (409), roles pertenecen a la institución y activos (si no, 400). Crea `Usuario{InstitucionId=inst, Correo(normaliza minúsculas), Nombre, ContrasenaHash=Hash(GeneradorClaves.Nueva()), DebeCambiarClave=true, Activo=true}` + `UsuarioRol`. Devuelve la clave temporal **una vez**. Bitácora `usuario_creado`.
- `PUT /usuarios/{id}` body `EditarUsuario(string Nombre, bool Activo)` → **204**. Si `Activo=false` violaría la invariante sin-admin → **409**. Bitácora `usuario_editado`.
- `PUT /usuarios/{id}/roles` body `AsignarRoles(long[] RolIds)` → **204**. Reemplaza el set de `UsuarioRol`; valida roles de la institución; si quitar roles violaría la invariante → **409**. Bitácora `usuario_roles`.
- `POST /usuarios/{id}/reset-clave` → **200** `{ claveTemporal }`. Nueva clave temporal, `DebeCambiarClave=true`. Bitácora `usuario_clave_reseteada`.
- Helper `QuedariaSinAdminAsync(db, inst, ...)` para la invariante (cuenta usuarios activos con rol activo `es_admin` tras el cambio).

- [ ] **Step 1 (tests):** en `UsuariosTests`: alta ok (201 + claveTemporal + el usuario nace con DebeCambiarClave) ; correo duplicado → 409; rol de otra institución → 400/404; desactivar al último admin → 409; quitar el rol admin al último admin → 409; reset-clave setea DebeCambiarClave; aislamiento (no crear en otra institución).
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar las 4 rutas + el helper de invariante.
- [ ] **Step 4:** Correr → pasan.
- [ ] **Step 5:** commit `feat(usuarios): alta/edicion/roles/reset con barandas de admin`.

## Task 4: API de Roles + catálogo de permisos

**Files:** Create `RolesEndpoints.cs`; Modify `Program.cs`. Test: `.../Integracion/RolesTests.cs`.

**Interfaces (grupo `/roles`, gate `Actor(http, "editar"|"ver")`):**
- `GET /roles` → `RolLista(long Id, string Nombre, bool EsAdmin, bool Activo, string[] Permisos)[]` (permisos como `recurso.accion`), institución del actor; gate `roles.ver`.
- `GET /permisos` → `PermisoCatalogo(string Recurso, string Accion, string Clave)[]` (catálogo global, para los checkboxes); gate `roles.ver`.
- `POST /roles` body `CrearRol(string Nombre, bool EsAdmin, string[] Permisos)` → **201** `{ id }`. Valida nombre único en la institución (409), permisos existen en el catálogo (400). Crea `Rol{InstitucionId=inst, Nombre, EsAdmin, Activo=true}` + `RolPermiso`. Gate `roles.editar`. Bitácora `rol_creado`.
- `PUT /roles/{id}` body `EditarRol(string Nombre, bool EsAdmin, bool Activo, string[] Permisos)` → **204**. Reemplaza permisos. Si desmarcar `EsAdmin` o `Activo=false` violaría la invariante sin-admin → **409**. Bitácora `rol_editado`.
- `DELETE /roles/{id}` → **204** (desactiva, `Activo=false`); misma invariante → **409**. Bitácora `rol_desactivado`.

- [ ] **Step 1 (tests):** `RolesTests`: crear rol con permisos → un usuario con ese rol ejerce exactamente esos permisos (verificar vía `GET /me/permisos` o el claim); nombre duplicado → 409; permiso inexistente → 400; desmarcar es_admin/desactivar el último rol admin con usuarios → 409; aislamiento entre instituciones.
- [ ] **Step 2:** Correr → fallan.
- [ ] **Step 3:** Implementar `RolesEndpoints.MapRoles` + registro.
- [ ] **Step 4:** Correr → pasan.
- [ ] **Step 5:** commit `feat(roles): API de roles y catalogo de permisos`.

## Task 5: Front — flujo de cambio de clave (obligatorio + autoservicio)  _(depende de T2)_

**Files:** Modify `sesion.store.ts`, `auth.interceptor.ts`, `errores-api.ts`, `login.ts`, `mfa.ts`, `app.routes.ts`, `features/portal/portal.*`; Create `cambio-clave.guard.ts`, `core/api/cuenta.api.ts`, `features/auth/cambiar-clave.*`.

**Interfaces:**
- `SesionStore`: `UsuarioSesion.debeCambiarClave?: boolean` (opcional; setear **solo si** el claim es truthy — NO romper el `toEqual` exacto de `auth.service.spec`); `readonly debeCambiarClave = computed(() => this.usuario()?.debeCambiarClave ?? false)`.
- `CuentaApi.cambiarClave(claveActual, claveNueva): Promise<{ token: string }>` (POST `/me/clave`); el llamador hace `sesion.entrar(token)`.
- `cambioClaveGuard: CanActivateFn` → si `sesion.debeCambiarClave()` devuelve `createUrlTree(['/cambiar-clave'])`, si no `true`. Se agrega al `canActivate` del shell (NO a `/cambiar-clave`).
- `auth.interceptor`: en `catchError`, si `e.status===409 && esApi && !esAuth && e.error?.code==='cambio_clave_requerido'` y la URL no es `/me/clave` → `router.navigate(['/cambiar-clave'])` (sin `salir()`).
- `errores-api`: `CuerpoError` suma `code?: string`.
- `login.ts`/`mfa.ts`: tras éxito, si `sesion.debeCambiarClave()` → `/cambiar-clave`, si no `/`.
- `/cambiar-clave` (ruta top-level, fuera del shell como login/mfa): `CambiarClaveComponent` (claveActual, claveNueva, confirmar) → `cuenta.cambiarClave` → `sesion.entrar(token)` → `/`.
- `features/portal`: sección "Cambiar mi contraseña" (autoservicio voluntario) usando `CuentaApi`.

- [ ] **Step 1 (tests):** decode de `debeCambiarClave` (reusar helper `jwt(payload)`); interceptor enruta a /cambiar-clave en 409 con code (y NO desloguea); guard redirige cuando debeCambiarClave; `CambiarClaveComponent` postea y entra con el token nuevo; sección portal postea.
- [ ] **Step 2-4:** fallan → implementar → `ng test --watch=false` verde + `ng build` OK.
- [ ] **Step 5:** commit `feat(ui): flujo de cambio de clave obligatorio y autoservicio`.

## Task 6: Front — pantalla de Usuarios (CRUD)  _(depende de T3)_

**Files:** Modify `core/api/usuarios.api.ts`, `features/usuarios/usuarios.*`.

**Interfaces:** `UsuariosApi` suma `crear(dto): Promise<{id; claveTemporal}>`, `editar(id, {nombre, activo}): Promise<void>`, `asignarRoles(id, rolIds): Promise<void>`, `resetClave(id): Promise<{claveTemporal}>`. La pantalla extiende la tabla actual con: botón "Nuevo usuario" (form correo+nombre+roles multiselect → muestra la **clave temporal una vez**), editar nombre, activar/desactivar, asignar roles (checkboxes de roles activos), reset-clave (muestra la nueva temporal una vez). Controles solo con `tienePermiso('usuarios.editar')`. Roles disponibles: cargar de `RolesApi.listar()`.

- [ ] Pasos TDD (patrón `usuarios.spec.ts`): alta postea el body correcto y muestra la clave; 409 correo duplicado mensaje claro; activar/desactivar; asignar roles; reset muestra clave. `ng test`/`ng build` verdes. Commit `feat(ui): pantalla de usuarios CRUD`.

## Task 7: Front — pantalla de Roles  _(depende de T4)_

**Files:** Create `core/api/roles.api.ts`, `features/roles/roles.*`; Modify `app.routes.ts` (`/roles` con `permisoGuard('roles.ver')`), `shared/layout/shell.ts` (item `{t:'Roles', i:'seg', ruta:'/roles', permiso:'roles.ver'}`).

**Interfaces:** `RolesApi`: `listar(): Promise<RolLista[]>`, `permisos(): Promise<PermisoCatalogo[]>`, `crear(dto)`, `actualizar(id,dto)`, `desactivar(id)`. Pantalla espejando `catalogos.ts` (form-signal + `cambiar()`): lista de roles con su estado y permisos; editor con nombre, checkbox es_admin, y **permisos agrupados por recurso** como checkboxes (en un `Set<string>`/array dentro del form). Controles solo con `tienePermiso('roles.editar')`.

- [ ] Pasos TDD (patrón catalogos/usuarios spec): listar roles; crear rol con permisos postea el set correcto; editar; desactivar; 409 de invariante muestra mensaje. `ng test`/`ng build` verdes. Commit `feat(ui): pantalla de roles y permisos`.

## Task 8: Runbook de despliegue (addendum Inc 2)

**Files:** Create `docs/despliegue-inc2.md`.
Contenido (.md, tildes reales): aplicar la migración `UsuarioDebeCambiarClaveRolActivo` a QA/prod (mismo comando/bundle idempotente que Inc 1.2); nota de que las columnas no requieren GRANT/policy; recordatorio de que el **primer admin** de un ambiente nuevo nace sin `debe_cambiar_clave` (por el seeder), y que a los usuarios creados por la nueva pantalla se les entrega una clave temporal de un solo uso; verificación post-deploy (crear un usuario, login con la temporal, cambio forzado, luego acceso normal).

- [ ] Escribir el doc. Commit `docs(despliegue): addendum inc 2`.

---

## Orden de ejecución
T1 → T2 → T3 → T4 (backend) → T5 → T6 → T7 (frontend; T5 dep T2, T6 dep T3, T7 dep T4) → T8 (docs). Revisión por tarea; revisión de rama Opus al final; una ola de fix; finishing-a-development-branch (merge a main + push); aplicar la migración a la BD dev y mostrar en vivo (crear un usuario → cambio forzado → roles).
