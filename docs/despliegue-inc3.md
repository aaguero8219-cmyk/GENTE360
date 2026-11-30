# Despliegue — Incremento 3 (verificación de atestados)

Runbook para llevar el Incremento 3 a QA/producción. Complementa
[`despliegue-inc2.md`](despliegue-inc2.md).

## 1. Migración de base de datos

Inc 3 agrega **una** migración: `20261130022619_AtestadoVerificacionCampos`.

- Agrega 5 columnas de auditoría a **cada una de las 5 tablas de atestados**
  (`grado_academico`, `certificacion`, `capacitacion`, `experiencia_laboral`,
  `idioma`): `creado_por`, `en_revision_por`, `verificado_por`, `fecha_verificacion`,
  `observacion` (varchar 1000).
- Siembra el permiso **`atestados.verificar`** en el catálogo global
  (`INSERT ... ON CONFLICT DO NOTHING`).

Las 5 tablas **ya tienen RLS y el rol `gente360_app` ya tiene GRANT UPDATE**, así que
la migración es solo `AddColumn` + el `INSERT` del permiso: **no requiere GRANT ni
políticas RLS nuevas**.

Aplicarla con el rol administrador, desde `backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

O el bundle idempotente (`dotnet ef migrations script --idempotent ...`). Aplicar
antes las migraciones pendientes de Inc 1.1/1.2/2 si el ambiente venía atrás.

## 2. Otorgar el permiso de verificación — y el ALCANCE

Para habilitar a un rol como **revisor**, otórguele `atestados.verificar` con el SQL
idempotente de
[`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql)
(ajuste la lista del bloque `IN` para incluir `('atestados','verificar')`).

> **CRÍTICO — el alcance falla cerrado.** La verificación está acotada por población:
> un revisor solo ve en la bandeja y solo puede actuar sobre atestados de personas de
> **su unidad + descendientes**. Si el revisor **no** tiene alcance, la bandeja le sale
> vacía y toda acción da 404. Por eso, al darle `atestados.verificar`, asegúrese de
> que el rol/usuario también tenga **uno** de:
> - `personas.ver.todas` (ve toda la institución — para un área central de RH), **o**
> - estar **ligado a una persona con un nombramiento vigente** en una unidad (ve esa
>   unidad y sus descendientes — para una jefatura).

## 3. Comportamiento nuevo relevante

- **Flujo:** Pendiente → (Tomar →) EnRevisión → Verificado / Rechazado /
  RequiereSubsanación. Rechazar y pedir subsanación exigen **motivo**.
- **Separación de deberes:** quien cargó un atestado **no** puede verificarlo /
  rechazarlo / pedir su subsanación (409).
- **Subsanación:** un atestado en RequiereSubsanación se **edita** y se **reenvía**
  (vuelve a Pendiente). Editar un atestado **Verificado lo regresa a Pendiente**
  (integridad; se re-verifica).
- **Desactivar un rol** sigue revocando el acceso (Inc 2); un rol inactivo con
  `atestados.verificar` no habilita nada.
- **Bandeja:** Verificación en el menú (requiere `atestados.verificar`), lista los
  Pendiente/EnRevisión del alcance del revisor. Las acciones también están en el
  Expediente 360 de cada persona.

> Nota de concurrencia (aceptada): la validación de estado y el guardado no son
> atómicos; dos revisores actuando sobre el **mismo** atestado en el mismo instante
> podrían pisarse (el último gana). El paso "Tomar" (lock suave, muestra quién lo
> tiene) lo mitiga; un endurecimiento futuro puede usar `SELECT ... FOR UPDATE`.

## 4. Verificación post-despliegue

1. `GET /salud` → `{ "estado": "ok" }`.
2. Con un usuario que tenga `atestados.verificar` **y** alcance: entrar a
   **Verificación** → ve atestados pendientes de su población; **Tomar** uno →
   **Verificar** → queda Verificado con quién/cuándo.
3. **Rechazar** sin motivo → error (400); con motivo → el atestado queda Rechazado con
   la observación visible en el expediente.
4. **Separación de deberes:** el usuario que cargó un atestado no puede verificarlo
   (409).
5. **Subsanación:** pedir subsanación → en el expediente, editar el atestado y
   **Reenviar** → vuelve a Pendiente.
6. Un revisor **sin** alcance: la bandeja sale vacía (comportamiento esperado;
   otorgarle `personas.ver.todas` o ligarlo a una persona con nombramiento).
