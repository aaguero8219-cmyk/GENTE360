# Diseño — Incremento 4: Vacaciones

## Intención y por qué
Gestionar las vacaciones de los funcionarios: un **saldo** calculado de forma
**parametrizable** (programas de vacaciones con tramos por antigüedad, asignados a
cada funcionario), **solicitudes** de periodos contados en días hábiles (sin
feriados), y un **flujo de aprobación** por la jefatura (o RH), reutilizando el
patrón de bandeja/estados de la verificación de atestados.

## Decisiones ya tomadas (con el usuario)
- **Devengo PARAMETRIZABLE por "programas de vacaciones".** Un programa define una
  tabla de **tramos**: `antigüedad (desde) → días hábiles por año`. El usuario crea
  los programas (nada fijo); a cada funcionario se le **asigna** un programa; el saldo
  se calcula con el programa asignado + la antigüedad del funcionario
  (`CalculadoraAntiguedad`). (La tabla 50sem/5/10/15 años era solo un ejemplo.)
- **Conteo en días hábiles SIN feriados:** excluye fines de semana y feriados; se
  siembra un **catálogo de feriados** nacionales de Costa Rica, editable por año.
- **Flujo mixto de solicitud:** la puede ingresar el **propio funcionario** (tajada de
  autoservicio, posible porque el usuario ya se liga a una persona) **y** RH/jefatura
  para un funcionario de su alcance.
- **Aprobación PARAMETRIZABLE y JERÁRQUICA:** cada **unidad** define quién(es)
  puede(n) aprobar (una o varias personas). Si la jefatura inmediata no está, puede
  aprobar la jefatura **de arriba** — el sistema usa el **organigrama**
  (`Unidad.PadreId`, ya existe) para escalar por orden jerárquico.
- **Tamaño:** todo en un solo incremento (decisión del usuario).

## Entidades (nuevas)
- `ProgramaVacaciones` { Id, InstitucionId, Nombre, Activo, Tramos: [TramoVacaciones] }.
- `TramoVacaciones` { Id, ProgramaId, DesdeMeses (int, antigüedad mínima en meses),
  DiasHabilesPorAnio (decimal) }. Ordenados por DesdeMeses; el tramo aplicable a una
  antigüedad es el de mayor `DesdeMeses <= antigüedad_meses` (el siguiente tramo lo
  acota; sin `Hasta` explícito).
- `Feriado` { Id, InstitucionId, Fecha (DateOnly), Nombre, Activo }. Único por
  (InstitucionId, Fecha). Permite asuetos institucionales además de los nacionales.
- `SolicitudVacaciones` { Id, InstitucionId, PersonaId, FechaDesde, FechaHasta,
  DiasHabiles (calculado al crear), Estado, Observacion?, SolicitadoPor, AprobadoPor?,
  FechaResolucion?, FechaCreacion }.
- Asignación: columna `Persona.ProgramaVacacionesId` (FK compuesta a programa de la
  misma institución, nullable). (Migración sobre `persona`.)
- `AprobadorVacaciones` { Id, InstitucionId, UnidadId, PersonaId }: las personas que
  pueden aprobar en cada unidad (una o varias; parametrizable). Único por
  (UnidadId, PersonaId).

## Cálculo del saldo (devengo) — RULING a confirmar
`días devengados` a una fecha de corte = suma, por cada **año de servicio completado**,
de los `DiasHabilesPorAnio` del tramo en que cae ese año (según el programa asignado);
más la **fracción prorrateada** del año en curso (`díasTramoActual × meses_en_curso / 12`,
redondeado). `saldo disponible` = `devengados − (días de solicitudes Aprobadas) −
(días de solicitudes Solicitadas pendientes, que se reservan)`. Sin programa asignado →
saldo 0 (y no se puede solicitar). **A confirmar:** la fórmula de acumulación (esta es
mi propuesta; si el IFAM acumula distinto —p.ej. por aniversarios en bloque— se ajusta).

## Flujo de estados
`Solicitada → Aprobada | Rechazada | Cancelada`.
- **Crear** (`Solicitada`): el funcionario para su **propia** persona ligada, o
  RH/jefatura (`expediente.editar`) para una persona **en su alcance**. Se calcula
  `DiasHabiles` (hábiles sin feriados) y se **valida contra el saldo disponible**
  (excede → 409). FechaHasta >= FechaDesde; no solape con otra solicitud vigente de la
  misma persona (409).
- **Aprobar/Rechazar (jerárquico y parametrizable):** un usuario puede aprobar una
  solicitud de un funcionario de la unidad `U` si su persona ligada es **aprobadora de
  `U` o de cualquier unidad ANCESTRA de `U`** (subiendo por `PadreId` — así, si la
  jefatura inmediata no está, aprueba la de arriba); **o** si tiene el permiso
  `vacaciones.aprobar` (respaldo central de RH, acotado por su población). La **bandeja**
  de cada usuario muestra las `Solicitada` que puede aprobar: las de funcionarios cuya
  unidad es `U` o descendiente de alguna unidad donde el usuario es aprobador, más (si
  tiene `vacaciones.aprobar`) todas las de su alcance. Rechazar exige **motivo**.
  **Separación de deberes:** no se aprueba la propia solicitud (409).
  Helper nuevo: `AncestrosDeUnidad` (equivalente a `Descendientes()` pero hacia arriba).
- **Cancelar:** el solicitante (o RH) cancela una `Solicitada` (libera la reserva).
- Transiciones ilegales → 409; todo acotado por población + aislado por institución.

## Permisos (nuevos, sembrados por migración)
- `vacaciones.aprobar` — respaldo central (RH): aprobar/rechazar cualquier solicitud
  de su población. (Un aprobador designado por unidad NO necesita este permiso; su
  autoridad viene de ser aprobador de la unidad/ancestra.)
- `vacaciones.configurar` — crear/editar programas, tramos, feriados, asignar el
  programa a un funcionario y **designar los aprobadores de cada unidad**.
- Crear solicitud: el funcionario para su propia persona (sin permiso extra, por el
  enlace usuario↔persona); RH/jefatura por `expediente.editar`.

## Alcance (sizing)
**Un solo incremento** (decisión del usuario), pero es grande: configuración
(programas+tramos, feriados, asignación de programa, aprobadores por unidad) + motor
de devengo/saldo + solicitud (conteo hábil) + aprobación jerárquica + bandeja +
frontend de todo. El plan tendrá bastantes tareas; se ejecutan en orden con revisión
por tarea como en los incrementos anteriores.

## No-goals (de este módulo)
- Autoservicio completo (solo la tajada de "solicitar/ver mis vacaciones"); el portal
  del funcionario completo es otro incremento.
- Cálculo de aguinaldo/liquidación; integración con planilla.
- Calendario visual de equipo; notificaciones por correo (no hay correo).

## Verificación (qué prueba que funciona)
- Crear un programa con tramos, asignarlo a un funcionario → su saldo refleja el
  devengo según su antigüedad.
- Solicitar un periodo → los días hábiles excluyen fines de semana y feriados; si
  excede el saldo → 409.
- La jefatura ve la solicitud en su bandeja (acotada por población), la aprueba → el
  saldo baja; rechaza con motivo → vuelve el saldo; no puede aprobar la suya.
- Aislamiento entre instituciones.
