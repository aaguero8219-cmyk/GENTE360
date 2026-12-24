# Asistencia 360 — Mejoras al módulo de marcación (diseño)

**Fecha:** 2026-12-23
**Autor:** Alberto Agüero (con Claude Code)
**Estado:** propuesta para aprobación
**Módulo base:** Asistencia (Incremento 15 — `Gente360.Dominio/Asistencia/`)

---

## 1. Intención y por qué

El módulo de asistencia (Inc 15) ya permite definir jornadas, asignarlas, marcar
entrada/salida y pedir correcciones o justificaciones de ausencia. Es una base
sólida, pero le falta lo que vuelve útil a un sistema de control de asistencia en
operación real:

1. **No avisa.** Hoy nadie se entera de una tardía, una ausencia o una marca
   olvidada. El estado del día se calcula solo cuando alguien abre una pantalla; no
   hay ningún proceso que detecte las excepciones ni las notifique.
2. **No sabe desde dónde se marca.** No se captura la ubicación de la marca, así que
   no hay forma de saber si el funcionario marcó desde su sitio de trabajo.
3. **Las justificaciones son pobres.** Solo existen dos tipos (corregir marca,
   justificar ausencia). No se puede justificar una tardía ni una salida temprana, no
   hay catálogo de motivos ni adjuntos (comprobante médico, etc.).
4. **El diseño de las pantallas no acompaña.** El funcionario marca "a ciegas" (sin
   reloj, sin su horario esperado, sin estado del día); la jefatura ve un muro de
   celdas sin contexto y aprueba sin ver las marcas reales.

Este trabajo cierra esos cuatro huecos extendiendo el módulo existente, sin rehacerlo.

### A quién sirve

- **Funcionario:** marca con ubicación, ve su estado del día en tiempo real, recibe
  avisos de lo que puede corregir hoy, y justifica tardías/ausencias/marcas olvidadas.
- **Jefatura:** recibe un resumen diario de las excepciones de su equipo, y resuelve
  las justificaciones viendo el contexto real (marcas, estado calculado, ubicación,
  adjuntos).
- **Gestor de asistencia (UTH/RH):** define jornadas y **sitios de trabajo**
  (geocercas) y los motivos de justificación.

---

## 2. Objetivos / No objetivos / Anti-objetivos

### Objetivos

- Capturar la **ubicación** (lat/long + exactitud) de cada marca y evaluarla contra
  una **geocerca suave** por sitio de trabajo.
- Un **detector programado** que evalúe el día de cada persona y **notifique**
  excepciones con un modelo **híbrido**: al funcionario casi en tiempo real lo
  corregible hoy; a la jefatura, un **resumen diario** del equipo.
- **Justificaciones ampliadas**: tardía, salida temprana, falta de marca y ausencia,
  con **catálogo de motivos** configurable y **adjuntos**.
- **Aprobación de una sola etapa** por la jefatura inmediata, respetando la
  **delegación** ya existente.
- **Rediseño** de las pantallas de marcar, equipo, bandeja y jornadas, y limpieza de
  la navegación.

### No objetivos (fuera de este alcance)

- Horas extra (ya es su propio módulo, Inc 16), planilla/nómina, cálculo de salario.
- Kiosko/biométrico/huella; turnos rotativos automáticos; marcación por almuerzo.
- App móvil nativa nueva: la pantalla de marcar queda **lista para móvil** (responsive,
  origen `Movil` ya existe), pero no se construye una app aparte aquí.
- Mapa cartográfico interactivo pesado; basta mostrar coordenadas + distancia al sitio
  y, a lo sumo, un enlace a un mapa estático.

### Anti-objetivos (harían fracasar el trabajo aunque "funcione")

- Que la geocerca **bloquee** marcas por un GPS impreciso y deje gente sin poder
  marcar. La geocerca es **suave** por decisión de diseño.
- Que la jefatura reciba un correo por cada excepción de cada persona (spam). Por eso
  el resumen a la jefatura es **diario y agrupado**.
- Romper el aislamiento multiinstitución (RLS) o la inmutabilidad de las marcas.

---

## 3. Restricciones (Global Constraints)

- **RLS obligatorio** en toda tabla nueva: columna `institucion_id`, `ENABLE ROW LEVEL
  SECURITY`, `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT
  DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)`, y
  `GRANT` al rol `gente360_app`. Cada tabla nueva se agrega a los `NoFugaTests`.
- **Migraciones EF Core** en `Gente360.Infraestructura/Migraciones/`, aplicables por
  `dotnet ef migrations script --idempotent` (nunca `--no-build`).
- **Encoding:** en strings de C# **sin tildes/ñ literales** → usar `\uXXXX`. Las
  plantillas `.html` y los comentarios de documentación XML sí pueden llevar tildes.
  Los `.md`/`.json` llevan tildes reales.
- **Hora de Costa Rica = UTC-6 fijo** (sin horario de verano), como ya hace
  `CalculadoraAsistencia` y el worker.
- **Marca append-only:** el rol de la app conserva solo `SELECT`/`INSERT` sobre
  `marca`. Las columnas de ubicación se llenan **al insertar**; una marca nunca se edita.
- **Step-up** preservado en la aprobación (como hoy en `AsistenciaEndpoints`).
- **Aislamiento del worker:** todo trabajo de fondo nuevo se engancha al
  `NotificacionesWorker` existente, que ya fija el tenant por institución en cada scope
  antes de abrir conexión (RLS por institución). No se crea otro BackgroundService.
- **Pruebas:** backend xUnit + Testcontainers; frontend `ng test` (no `npx vitest`
  directo — no resuelve los alias de tsconfig).

---

## 4. Alternativas de implementación

1. **Un solo incremento, por rebanadas verticales (ELEGIDA).** Extender Inc 15 y
   agregar encima, en un solo plan SDD con tareas independientes: geocerca → detector +
   notificaciones → justificaciones/aprobación → rediseño de pantallas + marca móvil.
   A favor: cohesión, un solo despliegue y migración; el rediseño se hace con todos los
   datos nuevos ya presentes. En contra: plan grande.
2. **Dos incrementos secuenciales (motor, luego experiencia).** Primero el backend
   completo, luego la UX. A favor: el motor queda blindado antes de tocar UX. En contra:
   la primera entrega no es visible al usuario final; dos despliegues y dos migraciones.
3. **Spike de geocerca primero.** Prototipo desechable de captura de ubicación +
   geocerca suave para validar permisos del navegador y exactitud GPS, luego el plan.
   A favor: baja el riesgo de lo más nuevo. En contra: retrasa todo lo demás; la
   geocerca suave es terreno conocido.

**Decisión:** alternativa **1**. El módulo ya está maduro (no hay riesgo de arranque) y
el rediseño sale mejor cuando los datos nuevos ya existen.

---

## 5. Lo que se construye

### 5.1 Geocerca suave + ubicación de la marca

**Sitios de trabajo (tabla nueva `sitio_trabajo`, con RLS).** Catálogo configurable:
`Nombre`, `Latitud`, `Longitud`, `RadioMetros`, `Activo`. Ej.: "Oficinas centrales",
radio 150 m.

**Asignación de sitio.** Por **unidad** (toda una unidad marca en su sitio), con
**override por persona** (teletrabajo, giras). Se sigue el patrón de asignación con
vigencia ya usado en `AsignacionJornada`. El sitio efectivo de una persona en una fecha
= override de persona si existe, si no el de su unidad, si no "sin sitio" (no se evalúa
geocerca).

**Captura de ubicación.** La pantalla de marcar pide la ubicación del navegador
(Geolocation API) al marcar. Se envían al backend `latitud`, `longitud`,
`exactitudMetros`. Si el usuario **niega** el permiso o el navegador no la entrega, la
marca **se registra igual** y queda como **"sin ubicación"**.

**Columnas nuevas en `marca`** (se llenan al insertar; marca sigue append-only):
`Latitud`, `Longitud`, `ExactitudMetros` (todas nullables), `SitioTrabajoId` (nullable,
el sitio efectivo al momento de marcar) y `DentroDelSitio` (nullable: `true` dentro del
radio, `false` fuera, `null` sin ubicación o sin sitio asignado). La distancia se
calcula con la fórmula de Haversine contra el centro del sitio y se compara con
`RadioMetros` **al momento de marcar** (se guarda el resultado, no se recalcula luego).

**Comportamiento fuera del perímetro (geocerca suave):** la marca se acepta y queda
señalada como "fuera de sitio". Visible para la jefatura; el funcionario puede
justificarla. No bloquea.

### 5.2 Detector programado + notificaciones híbridas

**Problema que resuelve:** hoy el estado del día se calcula en vivo y no se persiste, así
que no hay dónde "anclar" una notificación ni cómo evitar repetirla.

**Día persistido (tabla nueva `dia_asistencia`, con RLS).** Un snapshot por
`(PersonaId, Fecha)` con el resultado de `CalculadoraAsistencia`: `Estado`,
`HoraEntradaEfectiva`, `HoraSalidaEfectiva`, `MinutosTarde`, `MinutosSalidaTemprana`,
`Cobertura`, y marca de cuándo se procesó. Se escribe/actualiza por el detector. Este
snapshot:
- ancla las notificaciones y su deduplicación,
- alimenta las pantallas de equipo y los reportes **sin recálculo N+1 en vivo**,
- permite que una justificación se refiera a un día/excepción concreto.

La `CalculadoraAsistencia` sigue siendo la fuente de verdad del cálculo; el detector
**persiste** su salida. Para el aviso de "no marcaste la entrada" el detector distingue
el caso de hoy en que ya pasó la hora de entrada esperada + tolerancia y aún no hay
marca (hoy la calculadora devuelve `EnCurso` sin penalizar; se extiende el detector para
reconocer "entrada vencida sin marca" sin cambiar la semántica de `EstadoDia`).

**Enganche al worker existente (`NotificacionesWorker`), sin crear otro servicio:**
- **Pase de eventos** (cada `MinutosEventos`): genera los avisos **casi en tiempo real
  al funcionario** sobre el día de hoy — "ya pasó tu hora de entrada y no has marcado",
  "marcaste con N minutos de atraso", "ayer no marcaste la salida".
- **Pase diario** (a la hora `HoraDigest`): procesa el día cerrado y genera el **resumen
  diario a la jefatura** (agrupado por equipo) y, al funcionario, el consolidado de su
  día (ausencia injustificada, etc.).

**Dos formas de notificar, para no caer en el spam que prohíbe el anti-objetivo:**

- **Al funcionario — avisos por tipo, casi en tiempo real** (pase de eventos). Una
  notificación por excepción propia del día. Dedup `asist:<tipo>:<personaId>:<fecha>` +
  `CrearSiAusenteAsync`, así reprocesar el mismo día no duplica.

  | Tipo (al funcionario) | Qué avisa |
  |------|------|
  | `asistencia_marca_entrada_faltante` | pasó la hora de entrada + tolerancia y no hay marca (hoy) |
  | `asistencia_marca_salida_faltante` | el día cerró sin marca de salida (día siguiente) |
  | `asistencia_tardia` | marcó con atraso |
  | `asistencia_salida_temprana` | salió antes |
  | `asistencia_ausencia_injustificada` | día laborable sin marcas ni cobertura |

- **A la jefatura — UN resumen diario agrupado** (pase diario). Una sola notificación por
  jefe por día (tipo nuevo `asistencia_resumen_jefatura`), que **cuenta** las excepciones
  del equipo (tardías, ausencias, marcas fuera de sitio, salidas tempranas) y enlaza a
  `/asistencia/equipo`. **No** una notificación por persona ni por tipo. Dedup
  `asistdigest:<jefeUsuario>:<fecha>`. Sigue exactamente la forma del `GeneradorDigest` /
  `pendiente_digest` que ya existe. **Decisión de diseño (mía):** por eso la jefatura
  **no** aparece como destino en los tipos por-excepción de arriba; esos son solo del
  funcionario, y la jefatura ve todo junto en su resumen.

Destinos resueltos por las reglas **ya existentes**: `PersonaDeLaEntidad` (funcionario) y
`JefaturaUnidad` (jefatura).

**Canales (decisión mía, guiada por el anti-spam):** los avisos del funcionario en tiempo
real van por **push + campana in-app** (no correo, para no inundar su bandeja); el resumen
diario de la jefatura va por **correo + in-app**, igual que `pendiente_digest`.

**Alcance y recuperación del detector (decisión mía):** el **pase de eventos** evalúa el
día **abierto (hoy)** de las personas activas con **jornada vigente** y persiste su
snapshot; el **pase diario** procesa el **día recién cerrado** y, si el worker estuvo
caído, **rellena** los días cerrados aún sin snapshot (ventana acotada), disparando los
avisos pendientes. Puede requerir un repositorio nuevo para enumerar "personas activas con
jornada en la fecha X"; los umbrales/cadencia ya son `MinutosEventos`/`HoraDigest`.

Como estas excepciones **no nacen de la bitácora** (una tardía es la *ausencia* de algo),
el detector es un **generador nuevo** (`GeneradorAsistencia`) invocado desde los dos
pases del worker, en paralelo al `GeneradorEventos`/`GeneradorDigest` actuales. No se
toca el generador de bitácora salvo para el fix de abajo.

**Fix de arrastre:** el enlace de `solicitud_asistencia_creada` apunta a
`/asistencia/bandeja` (ruta inexistente); se corrige a `/asistencia/solicitudes`.

### 5.3 Justificaciones ampliadas + aprobación de una etapa

**Tipos de justificación.** Se extiende `TipoSolicitudAsistencia` para cubrir los cuatro
casos del usuario:

| Caso del usuario | Tipo | Nota |
|------------------|------|------|
| Llegué tarde | `JustificacionTardia` *(nuevo)* | referida al día; motivo + adjunto |
| Salí temprano | `JustificacionSalidaTemprana` *(nuevo)* | referida al día; motivo + adjunto |
| Olvidé marcar entrada/salida | `CorreccionMarca` *(existe)* | declara la hora real; jefatura confirma |
| Ausencia de día completo | `JustificacionAusencia` *(existe)* | con tipo/motivo + adjunto |

La `CalculadoraAsistencia` ya consume `CorreccionMarca` y `JustificacionAusencia` para
reclasificar el día. Las dos nuevas justificaciones **marcan el día como justificado**
para su excepción (tardía/salida temprana), sin cambiar las horas efectivas.
**Decisión de diseño (mía):** la calculadora **sigue siendo la única fuente de verdad** y
pasa a reconocer también los dos tipos nuevos (igual que ya reconoce los dos actuales),
exponiendo una bandera "justificado" en su resultado; así las pantallas que hoy llaman la
calculadora en vivo (`/asistencia/equipo`, `/asistencia/reportes/resumen`) quedan
correctas sin divergir del snapshot. El detector persiste esa salida en `dia_asistencia`.
La forma exacta de guardar la bandera (sin inflar `EstadoDia`) queda para el plan.

**Catálogo de motivos (tabla nueva `motivo_asistencia`, con RLS).** Configurable por el
gestor: `Nombre`, `AplicaA` (a qué tipos de justificación aplica), `Activo`. La solicitud
gana `MotivoId` (FK nullable) y conserva el `Motivo` libre como detalle.

**Adjuntos.** Se reutiliza el mecanismo de **Documentos** existente
(`EntidadTipo="solicitudasistencia"` + `EntidadId`), igual que el resto del expediente.

**Aprobación de una sola etapa, respetando delegación.** La resuelve la **jefatura
inmediata** de la unidad del solicitante, o un **delegado vigente** de esa jefatura.
**Decisión de diseño (mía) — importante:** el endpoint de resolución
(`AsistenciaEndpoints`) **hoy ya autoriza** por `asistencia.resolver` + alcance
poblacional (unidad del actor y sus descendientes; RH = total), con dos reglas de
seguridad: una unidad **sin jefatura** la resuelve RH, y la solicitud de una **jefatura
sobre sí misma** escala a RH. Esas reglas **se conservan tal cual** (quitarlas dejaría
solicitudes huérfanas o rompería la separación de funciones). La delegación se **suma
encima**: un **delegado vigente** de la jefatura inmediata (`DelegacionAprobacion` con
`Alcance = Todos`, o `PorTramite` con `TipoTramite = "asistencia"`) también queda
autorizado. Es un cambio **aditivo**, no una reescritura del camino de autorización. Se
conserva el **step-up** actual al aprobar.

### 5.4 Rediseño de las pantallas

Estilo institucional Gente 360 (azul `#1D2958`/`#003A70`, dorado `#C9A84C`), limpio sobre
blanco, consistente con el resto del sistema. Se eliminan los estilos en línea del HTML.

- **Marcar (`/marcar`):** reloj en vivo; **horario esperado de hoy** y tolerancia;
  **tarjeta de estado del día** (marcas ya hechas, estado calculado); **captura y estado
  de ubicación** (dentro del sitio / fuera / sin ubicación); botones deshabilitados y
  mensaje claro si el usuario no está ligado a un funcionario; **responsive** (listo para
  móvil); prevención de doble marca.
- **Equipo (`/asistencia/equipo`):** se alimenta del snapshot `dia_asistencia` (sin N+1
  en vivo); columnas con **día de semana**; **leyenda de colores** por estado; **totales**
  por persona (tardías, ausencias, etc.); **celda abrible** (drill-down: marcas reales +
  ubicación + estado + justificación); **estado vacío que guía** ("asigná jornadas para
  empezar").
- **Bandeja de solicitudes (`/asistencia/solicitudes`):** **pendientes + histórico**
  (resueltas); al resolver, **tarjeta de contexto** con las marcas reales del día, el
  estado calculado, la jornada, la ubicación (dentro/fuera + distancia) y los adjuntos.
  Diferenciada de la vista del funcionario.
- **Jornadas (`/parametrizacion/jornadas`):** "aplicar a L–V" / copiar a todos los días;
  aclarar u ocultar los campos de almuerzo que hoy no se usan; y una **sección nueva de
  sitios de trabajo** (geocerca: nombre, centro, radio, asignación por unidad/persona).
- **Navegación:** diferenciar las **dos entradas "Solicitudes de asistencia"** (jefatura
  vs. funcionario) y aplicar **gating por permiso** a los ítems de autoservicio.

---

## 6. Permisos

Se reutilizan los permisos existentes: `asistencia.marcar` (funcionario),
`asistencia.ver` / `asistencia.resolver` (jefatura), `asistencia.configurar` (gestor —
también cubre jornadas, sitios de trabajo y motivos). No se crean recursos nuevos salvo
que el plan encuentre un hueco; si hiciera falta, se sigue el patrón del sistema (recurso
+ acciones) y se siembra idempotentemente en la migración. El otorgamiento a roles reales
es configuración de negocio por institución (no se fabrica en producción).

---

## 7. Qué queda a criterio del constructor (plan)

- Forma exacta de la asignación de sitio (columna en unidad + tabla de override, vs. una
  sola tabla de asignación con vigencia tipo `AsignacionJornada`).
- Cómo se refleja "justificado" para tardía/salida temprana en `dia_asistencia`
  (bandera vs. otro mecanismo), sin inflar `EstadoDia`.
- Umbrales/parámetros del detector (cada cuánto corre el pase de eventos ya es
  `MinutosEventos`; la hora de "entrada vencida" sale de la jornada + tolerancia).
- Textos finales de las plantillas de notificación (título/cuerpo/ruta), respetando el
  encoding.
- Detalle visual fino (tablas, chips, leyenda), siguiendo la identidad Gente 360 y los
  patrones de las demás pantallas.

---

## 8. Riesgos

- **Exactitud del GPS en interiores:** mitigado por la geocerca suave (nunca bloquea) y
  por guardar `ExactitudMetros` para que la jefatura lo pondere.
- **Permiso de ubicación denegado:** la marca se registra igual como "sin ubicación".
- **Carga del detector:** acotada por institución y por lote, igual que el worker actual;
  el snapshot evita recálculo en lecturas.
- **Doble notificación:** evitada por `ClaveDedup` + `CrearSiAusenteAsync`.

---

## 9. Desviaciones de implementación

Registradas durante la ejecución del plan (SDD), para trazabilidad:

- **Clave de deduplicación del detector:** la clave usa el sufijo del usuario —
  `asist:<tipo>:<persona>:<fecha>:<usuarioId>`— y no solo
  `asist:<tipo>:<persona>:<fecha>`. Razón: `Notificacion` es **por usuario**
  (`UsuarioId`), y el índice único de deduplicación es `(InstitucionId, ClaveDedup)`,
  no por usuario. Sin el sufijo, en una persona con **varias cuentas** solo la primera
  cuenta recibiría el aviso y el resto se descartaría silenciosamente en
  `CrearSiAusenteAsync`. El sufijo sigue la convención ya existente de otros tipos
  (`evt:...:{uid}`, `venc:...:{uid}`) y mantiene la idempotencia (probada por el test de
  deduplicación).
