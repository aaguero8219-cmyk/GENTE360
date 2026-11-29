# Despliegue — Incremento 1.2 (cierres de seguridad + demo)

Runbook para llevar el Incremento 1.2 de Gente 360 a QA/producción. Cubre también
las dos migraciones de Inc 1.1 que todavía podrían faltar en esos ambientes.

> **Ámbito de este incremento:** no agrega ninguna migración de esquema nueva
> (todo usa columnas y permisos que ya existen). Lo que hay que hacer en el
> servidor es: aplicar las migraciones pendientes de Inc 1.1, asegurar la
> configuración de Data Protection y, si corresponde, otorgar permisos finos a
> roles no-admin.

## 1. Migraciones de base de datos

Inc 1.2 no trae migraciones. Pero Inc 1.1 dejó dos que deben estar aplicadas en
QA/prod:

- `20261129024804_TotpSecretCifrado` — ensancha `usuario.totp_secret` (100 → 500)
  para alojar el secreto TOTP **cifrado**.
- `20261129030215_UsuarioPersonaAlcance` — agrega `usuario.persona_id` + FK
  compuesta y siembra el permiso `personas.ver.todas`.

Aplicarlas con el rol administrador de la base (el que puede crear objetos), desde
`backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

Alternativa recomendada para producción (bundle idempotente que un DBA puede
revisar y correr sin el SDK de EF):

```
dotnet ef migrations script --idempotent \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --output inc-pendientes.sql
```

El script idempotente se puede correr tantas veces como haga falta: aplica solo lo
que falte.

## 2. Data Protection (clave para el MFA cifrado)

El `totp_secret` se cifra con ASP.NET **Data Protection**. El llavero (key ring)
debe ser **persistente y respaldado**; si se pierde o rota sin control, los
secretos MFA cifrados quedan **irrecuperables** (los usuarios no podrán validar su
segundo factor) o, si queda legible por terceros, **expuestos**.

- Configurar `DataProtection:Ruta` apuntando a una carpeta:
  - con **ACL restringida** (solo la identidad del pool de la API),
  - incluida en los **respaldos**,
  - estable entre despliegues (no una carpeta temporal que se borre).
- La API **valida la ruta al arrancar** fuera de Development/Testing: si
  `DataProtection:Ruta` no está configurada, o la carpeta no se puede crear/escribir,
  falla rápido con un `InvalidOperationException` que nombra la ruta.
- Detalle y justificación en [`despliegue-preconditions.md`](despliegue-preconditions.md).

> En producción conviene proteger el llavero en reposo (certificado/DPAPI/KMS según
> el sistema operativo destino). Esa es una decisión de despliegue; el código no la
> fuerza.

## 3. Precondiciones heredadas (de Inc 1)

- El rol de aplicación `gente360_app` debe ser **no-propietario y sin BYPASSRLS**
  (si no, la RLS no aísla entre instituciones).
- El rol que corre migraciones necesita `CREATE EXTENSION btree_gist` (para la
  restricción de no-solape de nombramientos).
- `ForwardedHeaders` configurado si la API corre detrás de un proxy inverso (para
  el rate limiter de `/auth` y las IPs de la bitácora).

## 4. Permisos finos para roles no-admin

El catálogo de permisos existe (`personas.ver`, `personas.editar`,
`personas.ver.todas`, `expediente.ver`/`editar`, `usuarios.ver`/`editar`,
`roles.ver`/`editar`, `bitacora.ver`, `catalogos.editar`), pero hoy en prod solo lo
ejerce el **bypass de admin** (`rol.es_admin = true`). Para habilitar un rol
**no-admin** (por ejemplo "RRHH") que:

- gestione el enlace usuario↔persona → necesita `usuarios.ver` y `usuarios.editar`;
- vea la bitácora → `bitacora.ver`;
- vea **toda** la población de su institución sin ser admin → `personas.ver.todas`
  (si no se le da, solo verá su unidad y descendientes, según RF-SEG-02);

usar el script idempotente
[`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql),
ajustando el nombre del rol, el código de institución y la lista de permisos.
Ejecutarlo con el **rol administrador** de la base (no `gente360_app`).

## 5. Enlace usuario↔persona

A partir de Inc 1.2 el enlace se administra **desde la aplicación**: pantalla
**Administración → Usuarios** (requiere el permiso `usuarios.editar`). Ya no es
necesario tocar la base manualmente. En ambientes de desarrollo, el sembrador
(`--sembrar`, solo Development) crea usuarios demo ya ligados.

## 6. MFA (segundo factor)

Los usuarios se enrolan por sí mismos en **Autoservicio → Mi portal**:

1. "Activar la verificación en dos pasos" → el servidor genera y **cifra** el
   secreto, y devuelve la clave + un enlace `otpauth://` para la app autenticadora.
2. El usuario confirma con un código de 6 dígitos.
3. Para **desactivar** se exige un código válido vigente (una sesión robada no puede
   apagar el MFA sin el segundo factor).

Un código inválido responde **400** (no 401) para no cerrar la sesión del usuario.

## 7. Verificación post-despliegue

- `GET /salud` → `{ "estado": "ok" }`.
- Login de un admin de institución; la pantalla **Seguridad y bitácora** carga y
  pagina.
- Para un rol con `personas.ver.todas` recién otorgado: confirmar que ve toda la
  población; para un rol sin él, que ve solo su unidad.
- Enrolar MFA de una cuenta de prueba en **Mi portal** y validar el login con el
  segundo factor.
