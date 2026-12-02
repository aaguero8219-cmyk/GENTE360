# Despliegue — Incremento 9: Acciones de personal (movimientos)

**Rama:** `feat/gente360-inc9-acciones-personal` · **Base:** `main`
**Alcance:** movimientos de personal (traslado, ascenso, reasignación, cambio de jornada, cambio de
condición, prórroga) como **solicitud con cadena de aprobación ordenada y parametrizable** que, al
aprobarse el último nivel, **auto-aplica** cerrando el nombramiento vigente y creando el resultante.

## 1. Qué incluye

- **Backend**
  - Config (gated `acciones-personal.configurar`): `TipoAprobacion` con **pasos ordenados** (uno o más
    aprobadores-persona por nivel), `TipoAccionPersonal` (clase de movimiento + tipo de aprobación).
    Endpoints `/acciones-personal/config/tipos-aprobacion` (+ `/{id}/pasos`) y `.../tipos-accion`.
  - Flujo (auth, sin permiso — se gatea por población / aprobador): `POST /acciones-personal`
    (proponer, la jefatura sobre su población), `GET /acciones-personal/bandeja` (mis pendientes de
    aprobar), `GET /acciones-personal` (seguimiento), `GET /acciones-personal/{id}` (detalle + cadena),
    `POST /acciones-personal/{id}/{aprobar|rechazar|cancelar}`.
  - **Auto-aplica** al aprobar el último nivel: en una transacción cierra el nombramiento vigente
    (fija `VigenciaHasta` = fecha efectiva) y crea el resultante con el número de acción de personal;
    el constraint EXCLUDE rechaza solapes (→ 409, la solicitud queda EnAprobación). **No** cambia el
    estado de la persona.
  - **Migraciones:** `20261201223206_AccionesPersonal` (5 tablas con RLS + clave alterna/FK compuestas
    + siembra el permiso `('acciones-personal','configurar')`) y `20261201230000_AccionesPersonalPasosMultiPersona`
    (ajusta los índices únicos para permitir varias personas por nivel).
- **Frontend**
  - `core/api/acciones-personal.api.ts`; pantallas de **configuración** (tipos de aprobación con editor
    de pasos ordenados; tipos de acción) gated `acciones-personal.configurar`; **proponer**, **bandeja**
    (aprobar/rechazar) y **seguimiento**; ítems de menú en Gestión Humana y Administración.

## 2. Base de datos (por ambiente: dev, QA, prod)

> Las migraciones agregan 5 tablas + 1 permiso (idempotente). La segunda ajusta índices.

1. Aplicar las migraciones pendientes:
   ```
   dotnet ef database update --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --connection "<cadena admin>"
   ```
   (o el mecanismo del pipeline). Precondición heredada: el rol que corre migraciones puede
   `CREATE EXTENSION btree_gist` (ya usado por nombramientos).
2. **Otorgar `acciones-personal.configurar`** a los roles de RH que parametrizan:
   ```sql
   INSERT INTO rol_permiso (rol_id, permiso_id)
   SELECT r.id, p.id FROM rol r CROSS JOIN permiso p
   WHERE p.recurso='acciones-personal' AND p.accion='configurar'
     AND r.nombre IN ('Recursos Humanos','Gerencia')  -- ajustar
   ON CONFLICT DO NOTHING;
   ```
   (Admin de institución/plataforma ya puede configurar por bypass.)

## 3. Parametrización inicial (OBLIGATORIA antes de usar el flujo)

El flujo requiere datos de configuración por institución:
1. Crear al menos un **Tipo de aprobación** con **≥1 paso** (cada paso = una o más personas
   aprobadoras, en orden). *Si un paso apunta a una persona sin usuario ligado, ese nivel no podrá
   aprobar desde su bandeja; el admin de institución puede aprobar por bypass para destrabar.*
2. Crear los **Tipos de acción** (nombre, clase de movimiento, tipo de aprobación).
Sin esto, proponer devuelve 409 ("el tipo de aprobación no tiene pasos") o no hay tipos que elegir.

## 4. Reinicio
- Reconstruir/reiniciar la API (detener el proceso que bloquee el `bin`). Desplegar el frontend
  (`ng build` de producción; sin errores de CSS por componente).

## 5. Verificación
- La jefatura propone un movimiento para alguien de su unidad → la solicitud entra `EnAprobación`.
- El/los aprobador(es) del nivel la aprueban en orden; al aprobar el último nivel, el **nombramiento
  vigente queda cerrado a la fecha efectiva** y aparece el **nuevo nombramiento** con el número de
  acción; la solicitud queda `Aprobada` y enlaza `NombramientoResultanteId`.
- Si el nuevo nombramiento **solaparía** otro → 409 y la solicitud sigue `EnAprobación`.
- Rechazar en cualquier nivel → `Rechazada` (con motivo).

## 6. Rulings a confirmar con IFAM
1. Un nivel con varias personas se satisface con que **cualquiera** apruebe (no "todas").
2. La cadena se **congela** al crear la solicitud (reconfigurar no afecta las en curso).
3. **Separación de deberes:** el proponente no puede aprobar.
4. El auto-aplica **no** cambia el estado de la persona (no es un cese).
5. "Ascenso" y "reasignación" no se distinguen por regla (no hay escalafón de clases).
6. v1 **no** es el motor de flujos no-code completo (sin ramas/condiciones, sin escalamiento por
   plazos, sin delegación, sin PDF de resolución) — todo eso es follow-up.

## 7. Rollback
- `dotnet ef database update` a la migración anterior revierte ambas migraciones (Down borra
  rol_permiso + permiso y hace DROP de las 5 tablas). El frontend es aditivo (retirar rutas/menú para
  ocultar el módulo).
