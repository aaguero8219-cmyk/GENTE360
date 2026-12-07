# Diseño — Incremento 15: Asistencia y marcación

**Fecha:** 2026-12-06
**Sistema:** Gente 360 · InnovaSoft.cr (Core HR multi-institución)
**Repositorio:** `C:\PROYECTO\GENTE360` — backend .NET 10 + EF Core + PostgreSQL, frontend Angular 22.
**Rama:** `feat/asistencia-marcacion`

---

## 1. Intención y motivación (el porqué)

El sistema ya gestiona el expediente (personas, nombramientos, plazas), permisos, incapacidades,
vacaciones y feriados, pero **no sabe quién trabajó cuándo**. Hoy la "jornada" de una persona es
un simple texto libre (`"Tiempo completo"`, `"Medio tiempo"`) colgado de `Nombramiento` y `Plaza`,
sin horas, sin horario y sin ninguna noción de presencia.

Este incremento introduce la **asistencia**: que cada funcionario marque su entrada y salida, que
el sistema compare esas marcas contra un **horario esperado** y derive el estado de cada día
(presente, tardía, salida temprana, ausente), y que las ausencias se concilien automáticamente con
lo que el propio sistema ya sabe: permisos, incapacidades, vacaciones y feriados aprobados.

Esto habilita dos cosas de valor inmediato:
- **Control de presencia** para jefaturas y RH, con las excepciones (tardías, ausencias, olvidos de
  marca) visibles y resolubles dentro del flujo institucional.
- La **base de "jornada" como entidad real**, que es el insumo indispensable para el futuro módulo
  de **horas extra** (Incremento 16): sin horario esperado no se puede distinguir hora ordinaria de
  extraordinaria.

### Decisiones de producto tomadas en el brainstorming

| Tema | Decisión |
|------|----------|
| Canal de marcación | **Software, sin hardware biométrico.** Marcación **personal**: cada quien marca en su propia sesión autenticada (web + el botón en la app móvil que ya existe). La identidad la resuelve el login. |
| Antifraude | El riesgo de "marcar sin estar presente" se trata como **asunto de política**, no técnico. Geocerca queda como opción futura, fuera de alcance. |
| Jornada | **Entidad nueva**: catálogo por institución, con **horario por día de la semana** (entrada/salida/almuerzo que pueden variar por día) + **tolerancia** configurable. Sin turnos rotativos. |
| Estado diario | Calculado cruzando marcas vs. jornada esperada, descontando feriados y permisos/incapacidades/vacaciones aprobados. |
| Resolución de excepciones | **La jefatura resuelve** las excepciones de su equipo (reusando el "alcance por jefatura" existente); **RH supervisa**. El funcionario **solicita** la corrección/justificación, igual que un permiso. |
| Arquitectura del estado diario | **Híbrido (C)**: marcas append-only; el estado del día se **calcula en vivo**; las correcciones y justificaciones son **filas de primera clase** que la jefatura aprueba. |

---

## 2. Objetivos / No-objetivos / Anti-objetivos

### Objetivos
1. Que un funcionario marque **entrada** y **salida** desde su sesión (web en este incremento; la app móvil consumirá el mismo endpoint después), de forma simple e instantánea.
2. Modelar la **jornada/horario** como entidad por institución, con horario por día de la semana y tolerancia, y **asignarla** a cada persona con vigencia.
3. Calcular, para cualquier persona y rango de fechas, el **estado de cada día laboral** comparando marcas vs. jornada esperada.
4. **Conciliar automáticamente** las ausencias con permisos, incapacidades, vacaciones y feriados ya aprobados en el sistema.
5. Permitir que el funcionario **solicite** correcciones (olvidó marcar) y justificaciones (ausencia válida), y que su **jefatura las resuelva** dentro de su alcance; RH supervisa y configura.
6. Dar a jefatura y RH una **vista de equipo** y una **bandeja de excepciones**, más un **reporte** de asistencia por persona/unidad y período.

### No-objetivos (explícitamente fuera de este incremento)
- **Horas extra** (ordinarias vs. extraordinarias) → Incremento 16, que se apoyará en la jornada que este crea.
- **Kiosko compartido**, lector biométrico, tarjeta/credencial física.
- **Geocerca / validación de ubicación** en la marca.
- **El botón de marcación en la app móvil** (repo aparte `C:/PROYECTO/MOVIL/ifam-movil`): Inc 15 entrega el endpoint que la móvil consumirá (acepta `Origen=Movil`) y la UI web; el cableado del botón móvil lo hace el proyecto móvil después.
- **Turnos rotativos** (mañana/tarde/noche asignados por fecha).
- **Cálculo de rebajos salariales**, sanciones disciplinarias automáticas o integración con planilla.
- Migrar o reinterpretar el texto `Jornada` existente en `Nombramiento`/`Plaza` (se conserva tal cual; ver §7.2).

### Anti-objetivos (señales de que algo salió mal aunque "funcione")
- **Nunca** borrar ni editar una marca ya registrada (son evidencia; append-only).
- **Nunca** permitir que un funcionario apruebe sus propias correcciones/justificaciones.
- **No** alterar el comportamiento actual de permisos, incapacidades o vacaciones; este módulo los **lee**, no los modifica.
- **No** romper el aislamiento multi-institución (RLS + filtro explícito).

---

## 3. Restricciones (constraints) — obligatorias para todo el incremento

Estas restricciones son del sistema y aplican a **todas** las tareas del plan:

1. **Patrón multi-tenant estricto** (confirmado en el código existente):
   - Toda entidad: `long Id` + `long InstitucionId` como primeros campos.
   - Configuración EF en el archivo único `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (método `ConfigurarXxx(ModelBuilder)` por módulo).
   - FKs a otras tablas del tenant son **compuestas** `(XId, InstitucionId)` con `HasPrincipalKey(new { Id, InstitucionId })` (las FK no respetan RLS; deben forzar misma institución).
   - `HasAlternateKey(new { Id, InstitucionId })` **solo si otra tabla la referencia** por FK compuesta.
   - En la migración: `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT ... TO gente360_app`.
   - La institución de la petición la fija `ContextoInstitucionPeticion` / `ResolucionInstitucionMiddleware` (claim JWT `institucion_id`) y el `InstitucionConnectionInterceptor` (`set_config('app.institucion_id', ...)`). En cada endpoint se usa `ctx.InstitucionId!.Value` y se filtra explícitamente, además de la RLS.
   - **Toda tabla nueva con `institucion_id` se agrega a `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`** (prueba de no fuga entre tenants y censo de siembra).
2. **Migraciones EF Core** (NO `EnsureCreated`). Cada cambio de esquema es una migración nueva.
3. **Encoding:** en strings de C# (`.cs`) y en templates de Angular (backticks) **no** usar tildes ni ñ directas; usar entidades Unicode (`\u00f3`, `\u00f1`, …). En `.md` y `.json` sí van tildes reales. En HTML dentro de strings se permiten entidades HTML.
4. **Tablas de bitácora/append-only** (las marcas): `GRANT SELECT, INSERT` únicamente al rol `gente360_app` (patrón `movimiento_plaza`).
5. **Reutilizar la infraestructura existente**, no reinventarla:
   - Seguridad: `ActorHelper.CargarAsync`, `IAutorizacion.Puede(actor, recurso, accion)`, `AlcanceHelper.EnAlcanceAsync` (alcance de población por jefatura).
   - Tiempo: `IReloj` (`HoyCR()`); nunca `DateTime.Now` directo.
   - Fechas/horas: `DateOnly` y `TimeOnly`, como en permisos/incapacidades.
6. **Pruebas con Testcontainers** contra PostgreSQL real (xUnit), como el resto del backend. Frontend con Vitest vía `ng test`.
7. **Angular 22** standalone + signals, zoneless/OnPush; nunca `[(ngModel)]`. Alias `@core/@shared/@features`. Token JWT `g360_token`, claim `institucion_id`.

---

## 4. Enfoques considerados (approaches)

La decisión de arquitectura es **dónde "vive" el estado diario** de asistencia.

- **A — Derivado puro.** Solo se guardan marcas, catálogo de jornadas y asignaciones; el estado de cada día se calcula al vuelo al consultarlo. *Simple y siempre consistente, pero no hay fila concreta sobre la cual la jefatura "resuelva" una ausencia, y los reportes pesan más.*
- **B — Materializado.** Un proceso nocturno genera una fila `DiaAsistencia` por persona con su estado. *Reportes y bandejas rápidas, pero exige correr el proceso y recomputar cuando se aprueba un permiso retroactivo que justifica días ya materializados. Más piezas móviles.*
- **C — Híbrido (ELEGIDO).** Marcas append-only; el estado del día se **calcula en vivo** (igual que ya se calculan los saldos de permisos); las **correcciones y justificaciones** son filas de primera clase (`SolicitudAsistencia` por persona+fecha) que la jefatura resuelve. *Un permiso retroactivo justifica solo con recalcular — sin proceso nocturno — y la jefatura igual tiene algo concreto que aprobar. Calca el patrón de permisos que el equipo ya conoce.*

**Por qué C:** evita el proceso nocturno y el problema del permiso retroactivo; reaprovecha el patrón "cálculo en vivo + solicitudes" de permisos. **A** deja las excepciones sin fila donde agarrarse. **B** añade un job y recomputaciones que C no necesita. El costo de C es que los reportes de rango largo calculan en vivo; se acota con índices por `(InstitucionId, PersonaId, Fecha/Momento)` y rangos de consulta razonables (un mes por defecto).

---

## 5. Modelo de dominio

Todas las entidades nuevas llevan `Id` + `InstitucionId` y siguen el patrón multi-tenant de §3.

### 5.1 `Jornada` (catálogo por institución) — *referenciada ⇒ lleva AK compuesta*
Carpeta propuesta: `backend/src/Gente360.Dominio/Asistencia/`.
- `Id`, `InstitucionId`
- `Nombre` (p.ej. "Administrativa"), `Codigo` (corto, único por institución)
- `ToleranciaEntradaMinutos` (int, gracia antes de contar tardía)
- `ToleranciaSalidaMinutos` (int, gracia antes de contar salida temprana)
- `Activo` (bool)
- Relación 1..N con `JornadaDia`.

### 5.2 `JornadaDia` (horario por día de la semana) — *hoja*
- `Id`, `InstitucionId`
- `JornadaId` (FK compuesta a `Jornada`)
- `DiaSemana` (enum `DiaSemana { Lunes=1 … Domingo=7 }`)
- `EsLaborable` (bool) — si `false`, ese día no se espera marca
- `HoraEntrada` (`TimeOnly`), `HoraSalida` (`TimeOnly`)
- `InicioAlmuerzo?` (`TimeOnly?`), `FinAlmuerzo?` (`TimeOnly?`) — opcionales
- Único por `(JornadaId, DiaSemana)`.
- Las horas laborales esperadas del día = (salida − entrada) − (fin − inicio almuerzo).

### 5.3 `AsignacionJornada` (jornada vigente de una persona) — *hoja, effective-dated*
- `Id`, `InstitucionId`
- `PersonaId` (FK compuesta a `Persona`)
- `JornadaId` (FK compuesta a `Jornada`)
- `VigenciaDesde` (`DateOnly`), `VigenciaHasta` (`DateOnly?`, nulo = abierta)
- Regla: a lo sumo una asignación vigente por persona en una fecha dada (validación en servicio; constraint de exclusión GiST opcional, como en nombramientos).
- **No** toca `Nombramiento`/`Plaza`: el texto `Jornada` de ambos se conserva como estaba (ver §7.2).

### 5.4 `Marca` (fichaje, append-only / bitácora) — *hoja; GRANT SELECT, INSERT*
- `Id`, `InstitucionId`
- `PersonaId` (FK compuesta a `Persona`)
- `Fecha` (`DateOnly`, fecha local CR de la marca; facilita indexar/consultar el día)
- `Momento` (`DateTimeOffset`/timestamptz, instante exacto)
- `Tipo` (enum `TipoMarca { Entrada, Salida }`)
- `Origen` (enum `OrigenMarca { Web, Movil }`)
- `CreadoPor` (sub del actor = la propia persona)
- **Nunca** se actualiza ni borra. Una marca errónea se neutraliza mediante una `SolicitudAsistencia` de corrección aprobada (override en el cálculo), no editando la marca.

### 5.5 `SolicitudAsistencia` (excepción: corrección o justificación) — *hoja; GRANT completo*
- `Id`, `InstitucionId`
- `PersonaId` (FK compuesta a `Persona`)
- `Fecha` (`DateOnly`) — el día que corrige/justifica
- `Tipo` (enum `TipoSolicitudAsistencia { CorreccionMarca, JustificacionAusencia }`)
- Para corrección: `HoraEntradaPropuesta?` (`TimeOnly?`), `HoraSalidaPropuesta?` (`TimeOnly?`)
- `Motivo` (texto, obligatorio)
- `Estado` (enum `EstadoSolicitudAsistencia { Solicitada, Aprobada, Rechazada, Cancelada }`)
- `SolicitadoPor`, `ResueltoPor?`, `FechaResolucion?`, `MotivoResolucion?`
- Cuando está **Aprobada** y es `CorreccionMarca`, sus horas propuestas **sustituyen** las marcas en el cálculo de ese día. Cuando es `JustificacionAusencia` aprobada, el día pasa a **Ausente justificado**.

### 5.6 Enums
`DiaSemana`, `TipoMarca`, `OrigenMarca`, `TipoSolicitudAsistencia`, `EstadoSolicitudAsistencia`,
y el enum de salida del cálculo `EstadoDia` (ver §6).

---

## 6. Cálculo del estado diario — `CalculadoraAsistencia`

Servicio de dominio (sin estado persistente propio). Entrada: `persona`, `fecha` (o rango).
Para cada fecha produce un `ResultadoDia { Fecha, Estado, HoraEntradaEfectiva?, HoraSalidaEfectiva?, MinutosTarde?, MinutosSalidaTemprana?, Cobertura? }`.

`EstadoDia`:
`NoLaborable`, `Feriado`, `Completo`, `Tardia`, `SalidaTemprana`, `TardiaYSalidaTemprana`,
`MarcaIncompleta`, `AusenteJustificado`, `AusenteInjustificado`.

Algoritmo (orden de evaluación):
1. **Jornada esperada:** ubicar la `AsignacionJornada` vigente en `fecha` → su `Jornada` → el `JornadaDia` del día de la semana.
   - Sin asignación vigente, o `JornadaDia.EsLaborable == false` → `NoLaborable` (fin).
2. **Feriado:** si la fecha es un `Feriado` activo de la institución → `Feriado` (fin).
3. **Cobertura por ausencia aprobada:** consultar coberturas de la persona en la fecha:
   - `SolicitudVacaciones` aprobada que incluya la fecha, o `Incapacidad` registrada (rango de días naturales) que la incluya, o `SolicitudPermiso` **de día** aprobado que la incluya → `AusenteJustificado` (fin).
   - `SolicitudPermiso` **por horas** aprobado (que ya trae franja concreta `HoraInicio`/`HoraFin` — confirmado en `Dominio/Permisos/SolicitudPermiso.cs`) recorta el horario esperado de ese día: si la franja cubre el inicio de la jornada, se corre la **hora de entrada esperada** hasta el `HoraFin` del permiso; si cubre el final, se adelanta la **hora de salida esperada** hasta el `HoraInicio` del permiso; el cálculo sigue con el horario restante.
4. **Marcas efectivas:** tomar las `Marca` de la fecha; si existe `SolicitudAsistencia(CorreccionMarca)` **Aprobada**, sus horas sustituyen/complementan a las marcas. Emparejar primera entrada y última salida del día.
   - Entrada sin salida (o viceversa) → `MarcaIncompleta` (salvo que una corrección aprobada la complete).
5. **Comparación vs. jornada + tolerancia:**
   - Entrada ≤ `HoraEntrada + ToleranciaEntrada` y salida ≥ `HoraSalida − ToleranciaSalida` → `Completo`.
   - Entrada tardía → `Tardia` (con `MinutosTarde`). Salida anticipada → `SalidaTemprana`. Ambas → `TardiaYSalidaTemprana`.
6. **Sin marcas y sin cobertura:**
   - Si hay `SolicitudAsistencia(JustificacionAusencia)` **Aprobada** para la fecha → `AusenteJustificado`.
   - Si no → `AusenteInjustificado`.

Notas:
- Las fuentes de cobertura (permisos/incapacidades/vacaciones/feriados) se **leen** mediante los repositorios existentes; si hace falta, se agregan métodos de consulta "coberturas de persona en rango" sin modificar la lógica de esos módulos.
- El cálculo usa `IReloj.HoyCR()` para "hoy" (p.ej. un día en curso sin salida aún no es `MarcaIncompleta` definitiva).
- **El almuerzo no se marca** en este incremento: `Marca.Tipo` es solo `{Entrada, Salida}` y el día se arma con la primera entrada y la última salida. Los campos `InicioAlmuerzo`/`FinAlmuerzo` de `JornadaDia` solo sirven para calcular las horas esperadas (insumo de horas extra, Inc 16); no se verifica adherencia al almuerzo ni se construye una UX de 4 marcas.

---

## 7. Decisiones de implementación (el "cómo" ya resuelto)

### 7.1 Endpoints (Minimal API, archivo por módulo en `Gente360.Api/Endpoints/`, registrados en `Program.cs`)
- **Autoservicio funcionario** (`MisAsistenciaEndpoints.cs`):
  - `POST /me/asistencia/marcas` — registra una marca (`Tipo` Entrada/Salida, `Origen`). Deriva persona del actor; append-only.
  - `GET /me/asistencia?desde&hasta` — mi estado diario y mis marcas en el rango.
  - `POST /me/asistencia/solicitudes` — crear corrección/justificación (mía).
  - `GET /me/asistencia/solicitudes` — mis solicitudes.
  - `POST /me/asistencia/solicitudes/{id}/cancelar`.
- **Jefatura / RH** (`AsistenciaEndpoints.cs`):
  - `GET /asistencia/equipo?desde&hasta&unidadId?` — estado del equipo dentro del **alcance** del actor (`AlcanceHelper`).
  - `GET /asistencia/solicitudes` — bandeja de excepciones del alcance (filtros por estado).
  - `POST /asistencia/solicitudes/{id}/aprobar` · `POST /asistencia/solicitudes/{id}/rechazar`.
  - `GET /asistencia/reportes/resumen?desde&hasta&unidadId?` — resumen por persona/unidad (conteos de tardías, ausencias, etc.).
- **Configuración RH** (`AsistenciaConfigEndpoints.cs`):
  - CRUD de `Jornada` + sus `JornadaDia`.
  - Asignar/terminar `AsignacionJornada` por persona.

### 7.2 Asignación de jornada vs. el texto existente
El string `Jornada` de `Nombramiento`/`Plaza` **se conserva sin cambios** (display/legado). La jornada
real para asistencia vive en `AsignacionJornada` (effective-dated, gestionada desde este módulo). Se
podrá, como utilidad opcional de RH, pre-sembrar asignaciones a partir del texto, pero no es requisito.
*(Alternativa descartada: agregar `JornadaId` a `Nombramiento` — acopla la jornada al flujo de acciones
de personal y obligaría a tocar ese módulo; `AsignacionJornada` lo mantiene independiente.)*

### 7.3 Seguridad y permisos funcionales (sembrar en migración, patrón `ON CONFLICT DO NOTHING`)
- `asistencia.marcar` — marcar la propia asistencia (autoservicio; todo funcionario activo).
- `asistencia.ver` — consultar asistencia de equipo/institución.
- `asistencia.resolver` — aprobar/rechazar solicitudes de asistencia.
- `asistencia.configurar` — jornadas y asignaciones.
- La **jefatura** ve y resuelve **solo dentro de su alcance** (`AlcanceHelper.EnAlcanceAsync`); RH (según rol/permiso) ve toda la institución. El admin de plataforma mantiene su bypass existente.
- **Nadie resuelve su propia solicitud** (anti-objetivo): una `SolicitudAsistencia` queda excluida de la bandeja de quien la presentó. Si el solicitante es una jefatura, su solicitud se enruta a su **jefatura superior** (si existe dentro del alcance) o, en su defecto, a **RH** con `asistencia.resolver`. La regla vive en los endpoints de aprobar/rechazar (rechazo si `ResueltoPor == SolicitadoPor`) y en el filtrado de la bandeja.

### 7.4 Frontend (`frontend/src/app/features/asistencia/` + `core/api/asistencia.api.ts`)
- **Marcar** (funcionario): tarjeta con botón Entrada/Salida grande, hora actual y estado del día. **Alcance de este incremento: web.** La app móvil (repo aparte) solo consume el endpoint de marcación; su botón lo cablea el proyecto móvil después, no en Inc 15.
- **Mi asistencia**: historial por mes con el estado de cada día y acceso a "solicitar corrección/justificación".
- **Equipo** (jefatura): grilla de días del equipo en el alcance.
- **Bandeja de excepciones** (jefatura/RH): lista de `SolicitudAsistencia` pendientes con aprobar/rechazar.
- **Jornadas** (RH, en parametrización): catálogo + editor de horario por día + asignación.
- Identidad visual y estándar de formularios del sistema (signals, OnPush).

### 7.5 Migraciones y pruebas
- Una o varias migraciones EF que creen `jornada`, `jornada_dia`, `asignacion_jornada`, `marca`,
  `solicitud_asistencia`; con RLS `aislamiento_institucion`, GRANT a `gente360_app` (marca: solo
  SELECT+INSERT), AK compuesta en `jornada` (es referenciada), y siembra de los 4 permisos.
- Agregar las 5 tablas a `NoFugaTests.cs` (incluido el censo de tablas no sembradas, como en Inc 13/14).
- Pruebas de integración del `CalculadoraAsistencia` contra PostgreSQL real cubriendo cada `EstadoDia`
  y la conciliación con permiso/incapacidad/vacación/feriado (incluido permiso retroactivo).

---

### 7.6 Notificaciones
El flujo de solicitudes **espeja al de permisos**, reusando la infraestructura de avisos existente (correo Graph + push FCM):
- Al **crear** una `SolicitudAsistencia`, se notifica a quien debe resolverla (la jefatura del alcance, o el superior/RH según la regla de §7.3).
- Al **resolver** (aprobar/rechazar), se notifica al funcionario solicitante.
- Las **marcas** en sí no generan notificación.
Se reutiliza el mismo notificador/servicio que ya usan los permisos; no se crea infraestructura de avisos nueva.

## 8. Puntos de integración con lo existente (solo lectura)
- `SolicitudPermiso` (Aprobada; día u horas, con/sin goce) — `Dominio/Permisos/`.
- `Incapacidad` (Registrada; rango de días naturales inclusive) — `Dominio/Expediente/Incapacidades/`.
- `SolicitudVacaciones` (Aprobada; días hábiles) — `Dominio/Vacaciones/`.
- `Feriado` (activo, por institución) y `CalendarioHabil` — `Dominio/Vacaciones/`.
- `Persona`, `Nombramiento` (puesto/unidad/vigencia), `Unidad` (dependencia) — `Dominio/Expediente/`, `Dominio/Catalogos/`.
Ninguno se modifica en su comportamiento; a lo sumo se les agregan métodos de consulta de solo lectura.

---

## 9. Lo que queda a criterio del constructor
- Nombres internos de repositorios/servicios y su inyección, siguiendo el estilo de permisos.
- Forma exacta de los DTOs de request/response y su validación (siguiendo el estilo existente).
- Detalle visual fino de las pantallas Angular dentro del estándar del sistema.
- Si el constraint de exclusión GiST para "una asignación vigente por persona" se implementa en BD o
  solo como validación de servicio (preferible BD si es barato, como en nombramientos).
- Estructura concreta del resumen/reporte (columnas, agregados) mientras cubra tardías/ausencias por persona y unidad.
- Cómo se empaqueta en tareas para el SDD (lo define el plan).

---

## 10. Resumen de entidades nuevas

| Entidad | Tipo | AK compuesta | GRANT | Referencia a |
|---------|------|--------------|-------|--------------|
| `Jornada` | catálogo | **Sí** (referenciada) | full | — |
| `JornadaDia` | hoja | No | full | `Jornada` |
| `AsignacionJornada` | hoja (effective-dated) | No | full | `Persona`, `Jornada` |
| `Marca` | bitácora append-only | No | **SELECT, INSERT** | `Persona` |
| `SolicitudAsistencia` | hoja (ciclo de vida) | No | full | `Persona` |
