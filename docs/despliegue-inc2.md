# Despliegue — Incremento 2 (administración de usuarios y roles)

Runbook para llevar el Incremento 2 a QA/producción. Complementa
[`despliegue-inc1.2.md`](despliegue-inc1.2.md); no lo reemplaza.

## 1. Migración de base de datos

Inc 2 agrega **una** migración:

- `20261130003442_UsuarioDebeCambiarClaveRolActivo` — dos columnas:
  - `usuario.debe_cambiar_clave boolean NOT NULL DEFAULT false`
  - `rol.activo boolean NOT NULL DEFAULT true`

Ambas van sobre tablas que **ya tienen RLS** y sobre las que el rol de aplicación
`gente360_app` **ya tiene GRANT UPDATE**, así que la migración es solo `AddColumn`:
**no requiere GRANT ni políticas RLS nuevas**.

Aplicarla con el rol administrador de la base, desde `backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

O el bundle idempotente para que lo revise/corra un DBA:

```
dotnet ef migrations script --idempotent \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --output inc2.sql
```

> Si QA/prod venían de Inc 1.1, aplique también las migraciones pendientes de
> Inc 1.1/1.2 según `despliegue-inc1.2.md` antes o junto con esta.

## 2. Comportamiento nuevo relevante para operación

- **Cambio de contraseña obligatorio al primer ingreso.** Un usuario con
  `debe_cambiar_clave = true` recibe en el login un token con ese indicador; el
  servidor **bloquea (409) toda petición** salvo `POST /me/clave` hasta que la
  cambie. Al cambiarla, recibe un token limpio. El front lo lleva a una pantalla de
  cambio obligatorio.
- **El primer administrador** de un ambiente nuevo lo crea el sembrador
  (`--sembrar`, solo Development) **sin** `debe_cambiar_clave`, para no quedar
  bloqueado. En QA/prod, el primer admin se siembra por BD/migración según su
  procedimiento; decida si quiere forzarle el cambio.
- **Usuarios creados desde la pantalla** (Administración → Usuarios) nacen con una
  **clave temporal de un solo uso** (se muestra una vez al admin) y
  `debe_cambiar_clave = true`. Lo mismo al "Restablecer clave".
- **Roles inactivos.** Desactivar un rol (no se borra) **revoca el acceso**: la
  autorización ignora los roles con `activo = false`. Un rol inactivo no otorga
  permisos ni el bypass de administrador.
- **Baranda "no quedar sin administrador".** El servidor rechaza (409) desactivar
  el último usuario administrador activo, quitarle su rol de administrador, o
  desmarcar/desactivar el último rol administrador con usuarios activos.
- **Permisos finos.** Para que un rol **no-admin** use estas pantallas, otórguele
  `usuarios.ver`/`usuarios.editar` (gestión de usuarios) y `roles.ver`/`roles.editar`
  (gestión de roles) con el SQL idempotente de
  [`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql)
  (ajuste la lista de permisos del bloque `IN`).

## 3. Verificación post-despliegue

1. `GET /salud` → `{ "estado": "ok" }`.
2. Login de un administrador de institución; **Administración → Roles**: crear un
   rol con un conjunto de permisos; **Administración → Usuarios**: crear un usuario
   con ese rol → aparece la **clave temporal** una sola vez.
3. Cerrar sesión; ingresar con ese usuario y la clave temporal → el sistema **fuerza
   el cambio de contraseña**; cualquier otra ruta responde 409 hasta cambiarla.
   Tras cambiarla, acceso normal, y el usuario ejerce exactamente los permisos del
   rol.
4. Desactivar ese rol → el usuario pierde esos permisos (reingresar para refrescar
   el token).
5. Intentar desactivar el último administrador → **409** (la baranda lo impide).
