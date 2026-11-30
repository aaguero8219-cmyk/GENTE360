# Despliegue — Incremento 4 (Vacaciones)

Runbook para llevar el Incremento 4 a QA/producción. Complementa
[`despliegue-inc3.md`](despliegue-inc3.md).

## 1. Migración de base de datos

Inc 4 agrega **una** migración: `20261130045010_Vacaciones`.

- Crea **5 tablas** nuevas (todas por-institución, con RLS y GRANT para
  `gente360_app`): `programa_vacaciones`, `tramo_vacaciones`, `feriado`,
  `aprobador_vacaciones`, `solicitud_vacaciones`.
- Agrega la columna **`persona.programa_vacaciones_id`** (`bigint` nullable, FK
  compuesta a `programa_vacaciones(id, institucion_id)`, `ON DELETE RESTRICT`).
- Siembra los permisos **`vacaciones.aprobar`** y **`vacaciones.configurar`** en
  el catálogo global (`INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`).

Las 5 tablas quedan con `ENABLE ROW LEVEL SECURITY` + política
`aislamiento_institucion` (misma del resto del esquema) y `GRANT SELECT, INSERT,
UPDATE, DELETE ... TO gente360_app`. La única FK con `ON DELETE CASCADE` es
`tramo_vacaciones → programa_vacaciones` (borrar un programa borra sus tramos);
el resto es `RESTRICT`.

Aplicarla con el rol administrador, desde `backend/`:

```
dotnet ef database update \
  --project src/Gente360.Infraestructura \
  --startup-project src/Gente360.Infraestructura \
  --connection "<cadena del rol administrador>"
```

O el bundle idempotente (`dotnet ef migrations script --idempotent ...`). Aplicar
antes las migraciones pendientes de Inc 1.1/1.2/2/3 si el ambiente venía atrás.

## 2. Otorgar los permisos — y el ALCANCE

El módulo usa **dos** permisos nuevos. Otórguelos con el SQL idempotente de
[`../database/deploy/2026-11-29-inc1.2-permisos.sql`](../database/deploy/2026-11-29-inc1.2-permisos.sql)
(ajuste la lista del bloque `IN` para incluir `('vacaciones','configurar')` y/o
`('vacaciones','aprobar')` según el rol):

- **`vacaciones.configurar`** — administra programas, tramos, feriados, asigna el
  programa de vacaciones a cada funcionario y **designa los aprobadores de cada
  unidad**. Es configuración central (no acotada por población). Dé este permiso
  al rol de RH que parametriza el módulo.
- **`vacaciones.aprobar`** — **respaldo central** de RH: permite aprobar/rechazar
  cualquier solicitud **de su población**. No lo necesita un aprobador designado
  por unidad (su autoridad viene de ser aprobador de la unidad o de una
  ancestra).

> **CRÍTICO — cómo funciona la autoridad de aprobación.** Un usuario puede
> aprobar/rechazar la solicitud de un funcionario de la unidad `U` si:
> 1. su **persona ligada** es aprobadora de `U` o de **cualquier unidad ancestra**
>    de `U` (se sube por el organigrama, `unidad.padre_id`) — designado por
>    `vacaciones.configurar` en la pantalla de configuración; **o**
> 2. tiene **`vacaciones.aprobar`** **y** el funcionario está en su **población**
>    (`AlcancePoblacion`: unidad + descendientes, o alcance total con
>    `personas.ver.todas`).
>
> Por eso, para que un **aprobador designado por unidad** funcione, el usuario
> debe estar **ligado a una persona** (su `persona_id`). Y para un **aprobador
> central**, además de `vacaciones.aprobar` necesita población (una persona con
> nombramiento vigente, o `personas.ver.todas`); sin alcance, la bandeja le sale
> vacía y las acciones dan 403/404 (falla cerrado).

## 3. Datos a sembrar (producción)

El módulo no trae datos por defecto en producción (el sembrador `--sembrar` con
el programa demo + feriados CR 2026 + un aprobador es **solo Development**). En
QA/producción, con un usuario `vacaciones.configurar`:

1. **Feriados**: cargar el calendario de feriados/asuetos de la institución por
   año (pantalla Config. de vacaciones → Feriados). Determinan los días hábiles.
2. **Programa(s) de vacaciones**: crear al menos un programa con sus **tramos**
   (`desde meses de antigüedad → días hábiles por año`). El tramo aplicable a una
   antigüedad es el de mayor `desde` que no la supere.
3. **Asignar el programa** a cada funcionario (pestaña Vacaciones del expediente,
   selector de programa). Sin programa asignado, el saldo es 0 y no puede
   solicitar.
4. **Aprobadores por unidad**: designar, en cada unidad, la o las personas que
   pueden aprobar (pantalla de configuración). Recuerde que la autoridad escala a
   las unidades descendientes.

## 4. Comportamiento nuevo relevante

- **Saldo (devengo):** por cada año de servicio completado se acumulan los días
  del tramo correspondiente al **inicio** de ese año, más la **fracción
  prorrateada** del año en curso. Disponible = devengado − (días de solicitudes
  **Solicitadas** + **Aprobadas**, que reservan). Cancelar/rechazar libera la
  reserva.
  > **Decisiones a confirmar con el negocio (son parámetros derivados, sin
  > pérdida de datos si cambian):** (a) la **fórmula de acumulación** anterior;
  > (b) un programa **desactivado pero asignado** sigue devengando (desactivar un
  > programa impide nuevas asignaciones/listado, no borra el saldo de quien ya lo
  > tiene). Si el IFAM acumula distinto, se ajusta el motor y se recalcula.
- **Solicitud:** se cuenta en **días hábiles** (excluye fines de semana y
  feriados activos). `FechaHasta ≥ FechaDesde`; un periodo sin días hábiles → 400;
  solape con otra solicitud vigente → 409; exceder el saldo → 409; sin programa →
  409.
- **Flujo:** Solicitada → Aprobada | Rechazada | Cancelada. Rechazar exige
  **motivo**. **Separación de deberes:** nadie aprueba su propia solicitud (409).
- **Autoservicio:** el funcionario ve su saldo, solicita y cancela lo suyo en
  **Mi portal → Mis vacaciones** (`/mis-vacaciones`); requiere que su usuario esté
  **ligado a una persona** (si no, un aviso lo indica). RH/jefatura puede
  gestionar por el funcionario desde la pestaña Vacaciones del expediente
  (`expediente.editar` + población).
- **Bandeja de aprobación** (`/vacaciones/bandeja`, menú Vacaciones): muestra solo
  las solicitudes que el usuario puede aprobar (designado por unidad/ancestra, o
  población si tiene `vacaciones.aprobar`).

> Nota de concurrencia (aceptada, igual que en atestados): validar el estado y
> guardar no son atómicos; dos resoluciones simultáneas de la misma solicitud
> podrían pisarse (gana la última). La reserva de saldo se cuenta por fila, así
> que no hay doble descuento.

## 5. Verificación post-despliegue

1. `GET /salud` → `{ "estado": "ok" }`.
2. Config: crear un programa con tramos y un par de feriados; asignar el programa
   a un funcionario de prueba → su saldo refleja el devengo según antigüedad.
3. Solicitar un periodo (autoservicio o por RH) → los días hábiles excluyen fines
   de semana y feriados; exceder el saldo → error (409).
4. Designar un aprobador en la unidad (o una ancestra) → ve la solicitud en su
   bandeja, la aprueba → el saldo baja; rechaza con motivo → vuelve el saldo.
5. **Separación de deberes:** el propio solicitante no puede aprobar su solicitud
   (409).
6. **Aislamiento:** un aprobador de la institución A no ve ni toca solicitudes de
   B.
7. Un aprobador **sin** autoridad (ni designado ni con `vacaciones.aprobar`+
   población): la bandeja sale vacía (esperado).
