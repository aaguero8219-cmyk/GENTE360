# Diseño — Incremento 2: Administración de usuarios y roles

## Intención y por qué
Inc 1.2 dejó el enlace usuario↔persona, pero los **usuarios y roles solo se crean por seeder/BD**. Este incremento da la administración completa desde la aplicación: crear/editar/activar usuarios, asignarles roles, y gestionar roles y sus permisos desde la UI, de modo que una institución pueda operar su propia seguridad sin tocar la base. Es la base sobre la que se apoyan los demás incrementos (quién puede hacer qué).

## Alcance (goals)
- **Usuarios (institución-scoped, permiso `usuarios.editar`):** alta (correo, nombre, roles, clave temporal), edición (nombre), activar/desactivar, restablecer clave (genera nueva temporal), asignar/reemplazar roles. La lista (`GET /usuarios`) y el enlace persona ya existen.
- **Roles y permisos (permiso `roles.editar`):** listar roles de la institución con sus permisos; crear/editar un rol (nombre, `es_admin`, conjunto de permisos del catálogo); desactivar un rol. `GET /permisos` expone el catálogo para que la UI ofrezca los checkboxes.
- **Autoservicio:** cambiar la propia contraseña (Mi portal).
- **Primer ingreso:** clave temporal + **cambio obligatorio** antes de usar el sistema.

## No-goals (este incremento)
- Administración de usuarios/roles de **plataforma** (institución null) — se mantiene por seeder; va en otro incremento.
- Invitación por correo (GENTE360 no tiene correo cableado).
- Recuperación de contraseña por "olvidé mi clave" (sin correo); el restablecimiento lo hace un admin.
- Autogestión de MFA ya existe (Inc 1.2); no se toca.

## Approaches considerados (cómo recibe su clave un usuario nuevo)
- **(A, elegida) Clave temporal + cambio obligatorio al primer ingreso.** El admin crea al usuario; el sistema genera una clave temporal mostrada **una sola vez**; al primer login se fuerza el cambio. Sin dependencia de correo; seguro.
- (B) El admin fija la clave y la comunica por fuera. Más simple, menos seguro. Descartada por el usuario.
- (C) Invitación por email con token de activación. Descartada: no hay correo en GENTE360.

## Decisiones de diseño (rulings)
1. **Enforcement del cambio obligatorio, server-side (no solo UI).** El login de un usuario con `debe_cambiar_clave = true` emite un token normal pero con el claim **`debe_cambiar_clave: true`**. Un **filtro/middleware** rechaza (**409** con un `code` claro, p. ej. `cambio_clave_requerido`) toda petición autenticada **salvo** `POST /me/clave`, `GET /me/*` mínimos y `/salud`, mientras ese claim esté presente. `POST /me/clave` (clave actual + nueva) valida, actualiza el hash, pone `debe_cambiar_clave = false` y **emite un token nuevo sin el claim**. Así el cambio no se puede saltar por API directa, y no hace falta un segundo audience de token. **409, no 401**, para no disparar el logout del interceptor.
2. **Nunca borrado en duro.** Usuarios y roles se **desactivan** (`activo = false`), para preservar bitácora e integridad de FKs (`usuario_rol`, `rol_permiso`, `persona_id`). (Los roles ya no tienen `activo`; se agrega.)
3. **Barandas de "no quedar sin administrador":** no se puede desactivar el último usuario admin activo de una institución, ni quitarle el atributo admin al último rol admin con usuarios activos, ni desactivar ese rol. El servidor lo valida (409).
4. **Clave temporal** generada con el mismo generador fuerte del seeder; se devuelve **una sola vez** en la respuesta del alta/restablecimiento (nunca se re-muestra ni se guarda en claro). Hash con `HashContrasena` (BCrypt).
5. **Correo único por institución** (ya es índice); alta valida 409 si existe. El admin no puede crear usuarios de **otra** institución ni roles con permisos que él mismo no posee no se restringe en este incremento (admin de institución puede todo dentro de su institución).
6. **Scope:** todo acotado a la institución del actor (RLS + filtro + `usuarios.editar`/`roles.editar`); el admin de plataforma (institución null) queda fuera de estos endpoints (como en Inc 1.2).

## Cambios de esquema (una migración)
- `usuario.debe_cambiar_clave boolean not null default false`.
- `rol.activo boolean not null default true`.
- (Sin otros; `usuario_rol` y `rol_permiso` ya existen.)
Migración EF idempotente en `Gente360.Infraestructura/Migraciones` (startup project Infraestructura).

## Partes que decide el constructor (libradas al plan/implementadores)
- Forma exacta de los DTOs y rutas REST (siguiendo el estilo de `UsuariosEndpoints`/`CatalogosEndpoints`).
- Estructura de las pantallas Angular (siguiendo `catalogos.ts`/`usuarios.ts` y el patrón signals).
- Cómo se presenta el multiselect de permisos (checkboxes agrupados por recurso).

## Verificación (qué prueba que funciona)
- Crear usuario → login con la clave temporal → **forzado a /cambiar-clave**; cualquier otra ruta/endpoint da 409 hasta cambiarla; tras cambiarla, acceso normal.
- Crear un rol con permisos, asignarlo a un usuario → ese usuario ejerce exactamente esos permisos (claim `permisos`).
- Barandas: desactivar el último admin / quitar el último rol admin → 409.
- Aislamiento: un admin de A no ve ni toca usuarios/roles de B.
