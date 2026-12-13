# Diseño — Incremento 17: Vacaciones por periodos acumulados (libro mayor)

> Extiende el módulo de Vacaciones (Incremento 4,
> `2026-11-30-gente360-inc4-vacaciones-design.md`). Donde este documento calla,
> rige lo del Inc 4.

## Intención y por qué
Hoy el saldo de vacaciones es **un solo número de por vida** (devengado − reservado)
y cada boleta es **un solo rango de fechas**. El IFAM necesita gestionar las
vacaciones como las maneja de verdad una institución pública: **por periodos
acumulados por funcionario** (cada año cumplido es un periodo que no caduca), con
boletas que pueden pedir **varios momentos sueltos del calendario** en una sola
solicitud, con **reintegro de días trabajados** (boleta hija), y con **procesos
colectivos** que arma Talento Humano para cierres institucionales. El saldo deja de
ser un agregado y pasa a ser un **libro mayor por periodo**, auditable, que soporta
FIFO, medios días, reintegros exactos y adelantos (saldo negativo) en colectivas.

## Metas
- El saldo de cada funcionario es una **lista de periodos** (uno por año cumplido),
  cada uno con días devengados y días restantes; no caducan, se acumulan.
- El **periodo en curso** (año aún no cumplido) se muestra con **días proporcionales**
  a lo devengado hasta hoy.
- Una boleta puede pedir **varios tramos no contiguos** del calendario en una sola
  solicitud (ej.: 10–15 de mayo y además el 20 de mayo).
- Se admiten **medios días** (0.5) tanto al pedir como al reintegrar.
- El consumo descuenta **FIFO automático**, del periodo más antiguo al más nuevo,
  partiéndose entre periodos si hace falta; cada día consumido queda **marcado con el
  periodo del que salió**.
- **Boleta hija de reintegro:** ligada a una boleta madre aprobada, el funcionario
  pide devolver día(s) que trabajó (dentro de las fechas de la madre); la jefatura la
  aprueba y los días **vuelven al periodo exacto** del que salieron.
- **Proceso colectivo (UTH):** Talento Humano arma un proceso para **las mismas
  fechas** sobre un conjunto de **funcionarios activos** seleccionados; el sistema
  genera una boleta por funcionario (FIFO sobre el saldo de cada quien); la **jefa de
  la UTH aprueba el proceso completo en un solo acto**. En colectivas se **permite
  saldo negativo**.

## No-metas / anti-metas
- No se toca el motor de **devengo parametrizable** (programas + tramos por antigüedad)
  ni el **catálogo de feriados** ni la **aprobación jerárquica por unidad**: se reusan
  tal cual del Inc 4.
- No se calcula aguinaldo/liquidación ni se integra con planilla.
- No hay calendario visual de equipo ni notificaciones por correo (no hay correo).
- **Anti-meta:** que un cambio de configuración de programa/tramos altere
  retroactivamente el saldo de periodos **ya cerrados**. Los periodos cerrados
  congelan su devengo.
- **Anti-meta:** que el funcionario individual pueda quedar en saldo negativo. El
  negativo es exclusivo de las colectivas.

## Restricciones (del proyecto)
- .NET 10 Minimal API + EF Core con **migraciones** (no EnsureCreated). Todo cambio de
  esquema = una migración nueva.
- PostgreSQL con **RLS**: toda tabla nueva lleva `institucion_id bigint`, su política
  `aislamiento_institucion` y `GRANT` al rol `gente360_app` (que es NOSUPERUSER +
  NOBYPASSRLS). AK compuesta `(id, institucion_id)` donde haya FKs entre tablas de
  dominio, igual que el resto del esquema.
- Angular 22 standalone + signals, zoneless, OnPush. Nada de `[(ngModel)]`.
- Strings de C# y templates: entidades Unicode (`ó`, `ñ`), no tildes directas.
  Este `.md` sí lleva tildes reales.
- Multi-institución: todo acotado por población + aislado por institución, como el
  resto.

## Enfoques considerados
- **(A) Periodos materializados + libro de movimientos** — ELEGIDA (con el usuario).
  Se materializan los periodos **cerrados** (congelados) y se lleva un **libro de
  movimientos** (débitos por consumo, créditos por reintegro) ligados a un periodo. El
  saldo de un periodo = devengado − consumido + reintegrado. La boleta se vuelve una
  **cabecera + sus días** (una fila por día, con fracción y el periodo del que salió).
  *Por qué:* es contabilidad de verdad; soporta limpio la acumulación sin caducidad, el
  FIFO partido, el reintegro al periodo exacto, el negativo de colectiva y queda
  **auditable** (cada día y cada movimiento deja rastro). Encaja con las migraciones
  que ya usa el sistema.
- **(B) Periodos calculados al vuelo, sin materializar.** No se guardan periodos; se
  recalculan con `CalculadoraDevengo` cada vez y solo se guarda en cada boleta de qué
  periodo consumió. *Descartada:* el periodo en curso proporcional + los negativos +
  reconciliar reintegros contra un cálculo que cambia solo lo vuelven frágil y difícil
  de auditar; un cambio de tramos reescribiría saldos históricos.
- **(C) Saldo agregado de hoy + etiqueta de periodo informativa.** *Descartada:* es
  cosmética; no implementa de verdad el saldo por periodo, el FIFO ni el reintegro
  exacto. Incumple lo pedido.

## Modelo de datos (nuevo / modificado)

### Nuevas tablas
- **`periodo_vacaciones`** — un periodo de un funcionario.
  `{ Id, InstitucionId, PersonaId, AnioOrdinal (int, 1=primer año de servicio),
  FechaInicio (DateOnly), FechaFin (DateOnly?, null = periodo en curso),
  DiasDevengados (numeric(6,2), congelado al cerrar; null/ignorado mientras está en
  curso), Cerrado (bool) }`. Único por `(PersonaId, AnioOrdinal)`. AK `(Id,
  InstitucionId)`.
  - El **devengo del periodo en curso** NO se congela: se **calcula al vuelo**
    (`diasTramoActual × mesesEnCurso / 12`, con la calculadora del Inc 4) para
    mostrarlo proporcional y para validar saldo. Al llegar el aniversario, un paso de
    **cierre** fija `DiasDevengados` al año completo del tramo, pone `FechaFin` y
    `Cerrado=true`, y abre el siguiente periodo.
- **`dia_vacaciones`** — el detalle de una boleta (el día marcado, partido por periodo).
  `{ Id, InstitucionId, SolicitudId, Fecha (DateOnly), Fraccion (numeric(4,2)),
  PeriodoId (FK a periodo_vacaciones, de qué periodo salió por FIFO) }`. Único por
  **`(SolicitudId, Fecha, PeriodoId)`** — un mismo día **puede tener varias filas** si
  el FIFO lo parte entre periodos. A nivel de FILA, `Fraccion` puede ser cualquier
  monto positivo (para **vaciar saldos fraccionarios** de un periodo, p.ej. tomar 0.33
  de un periodo y el resto del siguiente); la **suma de `Fraccion` por
  `(SolicitudId, Fecha)`** es la fracción que marcó el funcionario para ese día (**0.5
  o 1.0**). La `Fecha` debe ser día hábil (no fin de semana, no feriado).
- **`movimiento_vacaciones`** — el libro mayor.
  `{ Id, InstitucionId, PeriodoId, SolicitudId, Tipo (int: Consumo | Reintegro),
  Dias (numeric(6,2), positivo), Anulado (bool, default false), Fecha (timestamptz),
  CreadoPor }`. Un consumo resta del periodo, un reintegro suma. El saldo de un periodo
  se deriva de aquí **ignorando los `Anulado`**. Rechazar/cancelar una boleta **no
  borra** sus movimientos: los marca `Anulado=true` (así el libro queda auditable).
- **`proceso_colectivo_vacaciones`** — cabecera del proceso de la UTH.
  `{ Id, InstitucionId, Nombre, Estado (int: Borrador | Solicitado | Aprobado |
  Rechazado | Cancelado), GeneradoPor, FechaCreacion, AprobadoPor?, FechaResolucion?,
  Observacion? }`. Las fechas (tramos) del proceso viven como filas aparte.
- **`tramo_proceso_colectivo`** — los tramos de fechas del proceso (mismas para todos).
  `{ Id, InstitucionId, ProcesoId, FechaDesde (DateOnly), FechaHasta (DateOnly) }`.

### Modificaciones a `solicitud_vacaciones` (la "boleta")
- Mantiene `Id, InstitucionId, PersonaId, Estado, Observacion?, SolicitadoPor,
  AprobadoPor?, FechaResolucion?, FechaCreacion`.
- `FechaDesde`/`FechaHasta` pasan a ser el **envoltorio** (mínimo/máximo de sus días)
  para listados/compatibilidad; la verdad son los `dia_vacaciones`.
- `DiasHabiles`: cambia de `int` a **`numeric(5,1)`** (por los medios días) = suma de
  las fracciones de sus días.
- **Nuevas columnas:**
  - `Tipo (int: Madre | Hija)`.
  - `BoletaMadreId (FK a solicitud_vacaciones, null salvo en hijas)`.
  - `ProcesoColectivoId (FK a proceso_colectivo_vacaciones, null salvo boletas de una
    colectiva)`.
- Una **hija** no tiene periodos propios: sus `dia_vacaciones` apuntan a los mismos
  días de la madre que se reintegran, y generan **movimientos de Reintegro** contra el
  `PeriodoId` que esos días tenían en la madre.

### Enums nuevos
- `TipoBoleta { Madre = 0, Hija = 1 }`
- `TipoMovimiento { Consumo = 0, Reintegro = 1 }`
- `EstadoProcesoColectivo { Borrador = 0, Solicitado = 1, Aprobado = 2, Rechazado = 3,
  Cancelado = 4 }`
- Se reusa `EstadoSolicitud { Solicitada, Aprobada, Rechazada, Cancelada }` del Inc 4.

## Motor de saldo por periodo
- **Saldo de un periodo** = `(DiasDevengados si cerrado, o devengo proporcional al vuelo
  si en curso) + Σ(reintegros) − Σ(consumos)`.
- **Saldo del funcionario** = lista ordenada de periodos (viejo→nuevo) con su saldo;
  el total disponible es la suma (puede ser negativo solo si hubo colectiva).
- `SaldoVacacionesServicio` (Inc 4) se **reescribe** para devolver esta estructura por
  periodos en vez del agregado `SaldoVacaciones(Devengado, Reservado, Disponible)`. Se
  conserva un total agregado derivado para las pantallas que aún lo usen.

## Consumo FIFO (boleta normal del funcionario)
1. El funcionario marca en el calendario varios días/tramos; cada día puede ser
   completo o **medio** (0.5). No se pueden marcar fines de semana ni feriados.
2. Al **crear** la boleta (`Solicitada`): se ordenan los días; se recorre el saldo de
   periodos del más antiguo al más nuevo (**saltándose periodos con saldo ≤ 0**, p.ej.
   deudas de colectiva) y cada día (o medio día) se **asigna al primer periodo con
   saldo**, generando el **movimiento de Consumo**. Si a un periodo le queda menos que
   el día pide (ej.: 0.5 y el día es 1.0), el día **se parte**: una fila
   `dia_vacaciones` de 0.5 contra ese periodo y otra de 0.5 contra el siguiente. Un
   periodo individual **nunca queda negativo** por este reparto.
3. **Validación individual: NO se permite negativo**, y se valida contra el **saldo
   proyectado a la fecha de inicio** de la boleta (DECISIÓN DEL USUARIO): se cuenta lo
   que el funcionario **habrá devengado para la fecha del primer tramo** (periodos
   cerrados + proporcional del periodo en curso a esa fecha). Si los días pedidos
   exceden ese saldo proyectado → **409**. (El negativo es exclusivo de colectivas.)
4. Se mantienen del Inc 4: no solape con otra boleta vigente de la misma persona (409);
   tener programa asignado; `FechaHasta >= FechaDesde`.
5. La **aprobación/rechazo/cancelación** sigue el flujo jerárquico del Inc 4. Los
   movimientos de consumo se crean al **crear** la boleta (reserva); si se **rechaza o
   cancela**, se **revierten** (se anulan los movimientos y los días vuelven a su
   periodo). *(Ruling: mantener el modelo "reserva al solicitar" del Inc 4, ahora
   expresado como movimientos reversibles.)*

## Boleta hija de reintegro
1. Sobre una **boleta madre `Aprobada`** (tipo Madre), el funcionario abre una **hija**
   y marca **cuáles días de la madre** trabajó (solo fechas que existen en la madre; se
   puede medio día). Es **retroactiva** (se hace después de las fechas).
2. La hija entra como `Solicitada` y va a la **misma jefatura** que aprueba las
   vacaciones de esa persona (flujo jerárquico del Inc 4).
3. Al **aprobar** la hija: por cada día marcado se crean **movimientos de Reintegro**
   contra **el/los periodos de los que ese día salió en la madre** (si el día estaba
   partido entre dos periodos, el reintegro se reparte a cada uno en su proporción), y
   esos saldos suben. Si la jefatura **rechaza**, no se reintegra nada y la madre queda
   igual.
4. **No se puede devolver más de lo que ese día consumió.** La suma de `Fraccion`
   reintegrada por `(madre, fecha)` entre hijas no rechazadas **≤ la fracción que ese
   día consumió** en la madre. Así, un día completo trabajado a medias se puede devolver
   **0.5 ahora y 0.5 después** (dos hijas), pero nunca más del día. Puede haber
   **varias hijas** por una madre.

## Proceso colectivo (UTH)
1. Un funcionario de **Talento Humano** (permiso `vacaciones.colectiva.generar`) crea un
   proceso `Borrador`: nombre, **uno o varios tramos de fechas** (mismas para todos) y
   **selecciona funcionarios activos** de una lista filtrable (acotada por su
   población + institución).
2. Al **solicitar** el proceso, la selección se **re-valida** (no se confía en el
   Borrador) y el sistema **genera una boleta Madre por cada funcionario** para esas
   fechas, con `ProcesoColectivoId` puesto, descontando **FIFO sobre el saldo de cada
   quien**. A los que **no pueden recibir boleta** —sin programa asignado, inactivos al
   momento de solicitar, con otra boleta que solapa esas fechas, o 0 días hábiles en
   los tramos— **los excluye y los reporta** a TH; el proceso sigue con el resto
   (no es todo-o-nada).
3. **Se permite saldo negativo (solo en colectivas):** si a un funcionario no le
   alcanza, FIFO vacía sus periodos hasta cero y **el faltante se carga como consumo
   contra el periodo en curso**, que puede quedar negativo. En el libro el negativo es
   simplemente el saldo negativo de ese periodo (**sin movimiento de traspaso**); el
   total disponible del funcionario es la **suma de sus periodos**, así que la deuda se
   refleja en el total. A medida que devenga, el proporcional del periodo en curso va
   **tapando** el negativo; al cerrar, el periodo cierra con su devengo completo menos
   lo consumido (puede cerrar negativo) y el total global sigue reflejando la deuda
   hasta que el devengo futuro la tape. FIFO de boletas posteriores **salta** los
   periodos en negativo. (= "contra lo que va acumulando".)
4. La **jefa de la UTH** (permiso `vacaciones.colectiva.aprobar`) **aprueba el proceso
   completo en un acto**: todas las boletas del proceso pasan a `Aprobada` y sus
   consumos quedan firmes. No pasa por la jefatura de cada quien.
5. **Separación de deberes (DECISIÓN DEL USUARIO):** el **generador** no puede estar
   entre los funcionarios del proceso que genera ni aprobarlo; la **jefa UTH que
   aprueba** tampoco puede estar entre los funcionarios de ese proceso. Sus propias
   vacaciones del cierre se tramitan **aparte** (boleta individual, o un proceso
   aprobado por otra autoridad). Intento de incluirlos o de auto-aprobar → 409.
6. Rechazar el proceso → todas sus boletas `Rechazada` y sus consumos revertidos.
7. Si un funcionario de la colectiva **trabajó** durante el cierre, hace su **boleta
   hija** de reintegro normal contra su boleta madre de la colectiva.

## Permisos / roles (nuevos, sembrados por migración)
- `vacaciones.colectiva.generar` — armar procesos colectivos y seleccionar funcionarios.
- `vacaciones.colectiva.aprobar` — aprobar/rechazar procesos colectivos (la jefa de la
  UTH).
- Se reusan `vacaciones.aprobar` y `vacaciones.configurar` del Inc 4. La hija de
  reintegro NO necesita permiso extra (el funcionario sobre su propia madre; la aprueba
  su jefatura como cualquier boleta).

## Frontend (Angular 22)
- **Mis vacaciones:** reemplazar los dos inputs de fecha por un **calendario de
  selección múltiple** (marcar varios días/tramos sueltos; marcar un día como medio);
  mostrar el **saldo desglosado por periodos** (viejo→nuevo, con el periodo en curso
  proporcional). Desde una boleta madre aprobada, acción **"Reintegrar días
  trabajados"** que abre la hija marcando días de la madre.
- **Bandeja de aprobación:** muestra boletas madre e hijas que el usuario puede
  aprobar; la hija indica a qué madre pertenece y cuántos días reintegra.
- **Colectivas (UTH):** pantalla para `vacaciones.colectiva.generar` (armar proceso:
  tramos de fechas + selección de funcionarios activos, con aviso de a quién le quedará
  saldo negativo); y para `vacaciones.colectiva.aprobar` (revisar y aprobar/rechazar el
  proceso en bloque).
- API client `core/api/vacaciones.api.ts` se amplía; rutas nuevas bajo el área de
  vacaciones con `permisoGuard`.

## Migración / compatibilidad de datos existentes
- Una migración EF Core nueva crea las tablas, políticas RLS, GRANTs, AK compuestas y
  columnas nuevas; cambia `solicitud_vacaciones.dias_habiles` a `numeric(5,1)`.
- **Backfill (parte de la migración o paso idempotente):**
  1. Para cada persona con `ProgramaVacacionesId`, materializar sus `periodo_vacaciones`
     cerrados (un periodo por año cumplido, con `DiasDevengados` del tramo) y abrir el
     periodo en curso.
  2. Convertir cada `solicitud_vacaciones` existente en el nuevo modelo: generar sus
     `dia_vacaciones` (un día hábil por fecha del rango, fracción 1.0), marcar
     `Tipo = Madre`. Solo las `Solicitada`/`Aprobada` asignan FIFO a periodos y crean
     movimientos de consumo; las `Rechazada`/`Cancelada` se convierten a días **sin
     movimientos** (quedan como histórico, sin impacto en saldo).
  3. Se **preserva** el `DiasHabiles` histórico (NO se recalcula, para no reescribir el
     pasado si cambió el catálogo de feriados).
  4. El backfill **tolera y reporta** los casos en que el nuevo FIFO dejaría a alguien
     negativo (no aborta): emite un **reporte** (y admite correrse en seco / dry-run)
     para que RH lo revise.
  - Siembra demo (QA ifam): queda consistente tras el backfill; si el seeder crea datos
    de vacaciones, se adapta al nuevo modelo.

## Decisiones de detalle (resueltas tras la revisión de constructor)
Calls que tomé yo para cerrar huecos; se marcan aquí para que el usuario pueda vetarlas.
- **Devengo/antigüedad:** se **reusa tal cual** `CalculadoraAntiguedad` +
  `CalculadoraDevengo` del Inc 4 (ancla en la fecha de ingreso de la persona; el tramo
  de cada año se toma por la antigüedad **al inicio** de ese año; redondeo del
  proporcional como ya existe). `AnioOrdinal` = n-ésimo año de servicio.
- **Reprogramación / asignación tardía de programa:** los periodos **cerrados**
  congelan el programa/tramo con que se materializaron; cambiar después el
  `Persona.ProgramaVacacionesId` (endpoint del Inc 4) **solo afecta el devengo futuro**,
  no re-materializa periodos cerrados. Sin programa → no hay periodos → no puede
  solicitar (igual que Inc 4).
- **Cancelación fuera de alcance de este incremento:** se mantiene Inc 4 — solo se
  cancela una boleta `Solicitada`. **No** se cancela una boleta `Aprobada`, ni un
  funcionario puede salirse de una colectiva ya aprobada (es un cierre institucional).
  Si más adelante se requiere, es otro incremento.
- **Reversión en el libro:** rechazo/cancelación marca los movimientos `Anulado=true`
  (no los borra); el saldo ignora los anulados. (Ver esquema.)

## Qué queda a criterio del constructor
- Mecánica exacta del **paso de cierre** de periodos (cuándo corre: perezoso al
  consultar saldo / al crear boleta, o un comando; el diseño exige el resultado, no el
  disparador).
- Estructura interna de los helpers de asignación FIFO y de reversión de movimientos,
  mientras respeten las reglas de arriba.
- Detalles del componente de calendario (librería o propio), siempre que permita
  selección múltiple no contigua y medio día, y bloquee fines de semana/feriados.
- Forma de los DTOs y nombres internos no fijados aquí.

## Verificación (qué prueba que funciona)
- Un funcionario con 3 años de servicio ve **3 periodos cerrados + el periodo en curso
  proporcional**; ninguno caduca.
- Una boleta con **dos tramos sueltos** y **un medio día** descuenta FIFO del periodo
  más viejo; los días quedan marcados con su periodo; `dias_habiles` cuenta el medio
  como 0.5 y excluye fines de semana/feriados.
- Pedir más días de los disponibles (individual) → **409** (sin negativo).
- Reintegro: aprobar una **hija** devuelve los días al **periodo exacto** de la madre y
  sube ese saldo; rechazarla no cambia nada; no se puede devolver el mismo día dos veces.
- Colectiva: TH arma un proceso para N funcionarios activos con las **mismas fechas**;
  se genera una boleta por persona; a quien no le alcanza queda **negativo contra el
  periodo en curso**; la **jefa UTH aprueba en bloque**; el generador no puede aprobar.
- **Aislamiento entre instituciones** en todas las tablas nuevas (RLS).
- Backfill: tras migrar, saldos y boletas existentes quedan consistentes con el nuevo
  modelo.
