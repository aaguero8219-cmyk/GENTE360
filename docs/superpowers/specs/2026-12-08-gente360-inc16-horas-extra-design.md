# Diseño — Incremento 16: Horas Extra

**Fecha:** 2026-12-08
**Sistema:** Gente 360 · InnovaSoft.cr (Core HR multi-institución)
**Repositorio:** `C:\PROYECTO\GENTE360` — backend .NET 10 + EF Core + PostgreSQL, frontend Angular 22.
**Rama:** `feat/horas-extra`
**Se apoya en:** Inc 15 (Asistencia/jornada) e Inc 9 (Acciones de Personal — patrón de cadena de aprobación).

---

## 1. Intención y motivación (el porqué)

El sistema ya sabe quién trabajó cuándo (asistencia, Inc 15) y conoce el salario base de cada
funcionario (la plaza de su nombramiento vigente). Lo que **no** tiene es una forma de **autorizar y
costear las horas extra**: hoy una jefatura que necesita que alguien trabaje tiempo extraordinario no
tiene dónde pedirlo, ni el sistema dice **cuánto costaría** esa extra, ni queda registro de quién la
autorizó.

Este incremento introduce las **horas extra** como un trámite con **autorización previa**: la jefatura
**solicita** autorización para que un funcionario de su equipo trabaje N horas extra en una o varias
fechas; el sistema **calcula el costo estimado** en colones (a partir del salario base de la plaza); y
la solicitud recorre una **cadena de aprobación parametrizable** hasta quedar **aprobada**. El valor:
controlar el gasto *antes* de que ocurra, dejar trazabilidad de quién autoriza, y darle a RH una foto
de cuánto cuesta la extra por persona y unidad.

### Decisiones de producto tomadas en el brainstorming

| Tema | Decisión |
|------|----------|
| Momento de la solicitud | **Autorización previa (antes de trabajar).** La solicitud autoriza horas futuras; el costo es una **estimación comprometida**. No hay conciliación con marcas reales en este incremento. |
| Quién solicita / quién aprueba | **La jefatura solicita** (para un funcionario de su población). La aprobación recorre una **cadena parametrizable**; la configuración por defecto es *RH → una persona autorizadora configurable*, pero el flujo completo es editable por institución según sus necesidades. |
| Flujo parametrizable | La cadena de aprobación es **configurable por institución** (pasos ordenados, cada paso = una persona aprobadora), reusando el patrón ya probado en Acciones de Personal (Inc 9). El trío por defecto es solo una configuración de esa cadena. |
| Alcance de la solicitud | **Un funcionario + uno o varios días** en una misma solicitud (cabecera + líneas por día). |
| Cálculo del costo | **Parametrizable por institución.** `costo = (salario base mensual ÷ divisor) × factor × horas`. Se **distinguen tipos** de extra (ordinaria vs. feriado/día de descanso) con **factores distintos**, también parametrizables. El tipo lo **deriva el sistema** de la fecha (feriados + día no laborable de la jornada), no se elige a mano. |
| Base salarial | Solo **salario base de la plaza** (`Plaza.MontoBase`), que es lo único que el sistema conoce hoy. Sin anualidades ni pluses. |
| Tope legal | Jornada + extra ≤ tope diario (def. 12 h): se **avisa** en la solicitud (bandera por línea); **no bloquea**. El autorizador decide. |
| Estado terminal | **Aprobada.** Este incremento no llega a planilla, liquidación ni pago. |

---

## 2. Objetivos / No-objetivos / Anti-objetivos

### Objetivos
1. Que una **jefatura** registre una **solicitud de horas extra** para un funcionario de su población, con **uno o varios días** (fecha + horas por día) y una justificación.
2. **Calcular el costo estimado** de cada línea y el total, derivando el valor hora del salario base de la plaza del nombramiento vigente, con **fórmula y factores parametrizables por institución**.
3. **Distinguir** horas extra **ordinarias** (días laborables, factor def. 1.5×) de las de **feriado/día de descanso** (factor def. 2×), derivando el tipo automáticamente de la fecha.
4. Hacer recorrer la solicitud por una **cadena de aprobación parametrizable** (pasos ordenados, aprobadores configurables por institución) hasta **Aprobada** o **Rechazada**, con separación de deberes.
5. **Avisar** cuando una línea exceda el tope diario (jornada + extra), sin bloquear.
6. Darle a RH una **bandeja** de solicitudes por aprobar y un **reporte/resumen** de horas y costo por persona y unidad en un período (solo aprobadas).
7. Permitir a RH **parametrizar** el cálculo (divisor, factores, tope) y la **cadena de aprobación**.

### No-objetivos (explícitamente fuera de este incremento)
- **Conciliación con marcas reales** / reconocimiento posterior de lo efectivamente trabajado → futuro.
- **Pago, planilla o liquidación.** El estado terminal es *Aprobada*; no se genera movimiento de pago.
- **Pluses salariales** (anualidades, carrera profesional, recargos) en la base del costo → solo salario base de plaza.
- **Recargo nocturno** diferenciado o jornada nocturna como tercer tipo → futuro (v1 solo ordinaria vs. feriado/descanso).
- **Firma digital** de la autorización (el patrón RÚBRICA del Inc 14) → futuro; el estado terminal es aprobación lógica.
- **Edición de una solicitud en trámite o aprobada** (se cancela y se rehace).

### Anti-objetivos (señales de que algo salió mal aunque "funcione")
- **Nunca** permitir que el **proponente apruebe su propia solicitud** (separación de deberes).
- **Nunca** costear con un salario base que cambió después: el costo se calcula con un **snapshot** del salario base al crear la solicitud.
- **No** modificar asistencia, permisos, vacaciones, plazas ni nombramientos: este módulo los **lee**.
- **No** romper el aislamiento multi-institución (RLS + filtro explícito).
- **No** dejar una solicitud aprobada cuya cadena no se recorrió entera.

---

## 3. Restricciones (constraints) — obligatorias para todo el incremento

Son restricciones del sistema y aplican a **todas** las tareas del plan:

1. **Patrón multi-tenant estricto:**
   - Toda entidad: `long Id` + `long InstitucionId` como primeros campos.
   - Configuración EF en `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (método `ConfigurarXxx(ModelBuilder)` por módulo).
   - FKs a otras tablas del tenant son **compuestas** `(XId, InstitucionId)` con `HasPrincipalKey(new { Id, InstitucionId })`.
   - `HasAlternateKey(new { Id, InstitucionId })` **solo si** otra tabla la referencia por FK compuesta.
   - En la migración: `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT ... TO gente360_app`.
   - La institución de la petición la fija `ContextoInstitucionPeticion` / `ResolucionInstitucionMiddleware` + `InstitucionConnectionInterceptor`. En cada endpoint se usa `ctx.InstitucionId!.Value` y se filtra explícitamente, además de la RLS.
   - **Toda tabla nueva con `institucion_id` se agrega a `backend/tests/Gente360.Pruebas/Integracion/NoFugaTests.cs`** (no fuga entre tenants + censo de siembra).
2. **Migraciones EF Core** (NO `EnsureCreated`). Cada cambio de esquema es una migración nueva.
3. **Encoding:** en `.cs` y en templates Angular (backticks) **no** usar tildes ni ñ directas; usar entidades Unicode (`\u00f3`, `\u00f1`, …). En `.md` y `.json` sí van tildes reales. En HTML dentro de strings se permiten entidades HTML.
4. **Reutilizar la infraestructura existente**, no reinventarla:
   - Seguridad: `ActorHelper.CargarAsync`, `IAutorizacion.Puede(actor, recurso, accion)`, `AlcanceHelper`/`AlcancePoblacion` (población por jefatura).
   - Tiempo: `IReloj` (`HoyCR()`); nunca `DateTime.Now`.
   - Fechas/horas/dinero: `DateOnly`, `TimeOnly`, `decimal` (como permisos, vacaciones y plazas).
   - Notificaciones: el módulo del Inc 12.
5. **Pruebas con Testcontainers** contra PostgreSQL real (xUnit); frontend con Vitest vía `ng test`.
6. **Angular 22** standalone + signals, zoneless/OnPush; nunca `[(ngModel)]`. Alias `@core/@shared/@features`. Token JWT `g360_token`, claim `institucion_id`.
7. **Cálculo reproducible:** el costo nunca se recalcula "en vivo" contra datos que pudieron cambiar; se guarda el salario base y el factor usados (snapshots), de modo que una solicitud aprobada muestre siempre el mismo costo.

---

## 4. Enfoques considerados (approaches)

**A. Cadena de aprobación — cómo materializar el "flujo parametrizable".**

- **A1 — Espejar el patrón de Acciones de Personal en un namespace propio de HE (ELEGIDO).** HE tiene su propio catálogo de cadena (`TipoAprobacionHorasExtra` + `PasoAprobacionHorasExtra`) y su propio snapshot por solicitud (`AprobacionHoraExtra`), idénticos en forma al patrón del Inc 9 pero desacoplados. *Bajo riesgo: no se toca código en producción del Inc 9; cada módulo manda sobre su flujo.* Costo: alguna duplicación de forma (un enum de estado de paso, la lógica de avance de nivel).
- **A2 — Extraer la cadena a un mecanismo compartido en `Comun`.** Más DRY, pero es refactor de código ya desplegado (Inc 9) → superficie de riesgo mayor para un beneficio que no es urgente.
- **A3 — Reusar las mismas tablas del Inc 9.** Acopla y ensucia la semántica (un "tipo de acción de personal" no es una cadena de HE). Descartado.

**Por qué A1:** el patrón ya está probado en producción; copiar su forma en un módulo nuevo es
predecible y aislado. Si en el futuro un tercer módulo necesita cadenas, ahí vale la pena extraer a
`Comun` (A2) con los dos casos reales en mano. La duplicación de A1 es pequeña y explícita.

**B. Dónde vive el costo.** Se calcula al **crear** la solicitud y se **persiste** (total en la
cabecera, por línea en el detalle), junto con el **snapshot del salario base** y del **factor**. No se
recalcula al consultar. Alternativa descartada: recomputar en vivo — rompería la reproducibilidad (el
`Plaza.MontoBase` puede cambiar por una acción de personal posterior) y haría que una solicitud
aprobada "cambiara de precio".

---

## 5. Modelo de dominio

Namespace nuevo `Gente360.Dominio.HorasExtra`. Todas las entidades llevan `long Id` + `long InstitucionId`.

### 5.1 `ParametrosHoraExtra` (config de cálculo por institución) — *hoja; una fila por institución*
- `DivisorHoras` (int, def. 240 = 30 días × 8 h) → valor hora = salario mensual ÷ divisor.
- `FactorOrdinaria` (decimal, def. 1.5).
- `FactorFeriadoDescanso` (decimal, def. 2.0).
- `TopeHorasDia` (int, def. 12) → base del aviso (jornada + extra).
- `TipoAprobacionId` (long?, FK compuesta a `TipoAprobacionHorasExtra`) → la cadena activa que se
  snapshotea al crear una solicitud. Nulo o sin pasos ⇒ la solicitud nace **Aprobada** (sin cadena).

### 5.2 `TipoAprobacionHorasExtra` (catálogo de cadena) — *referenciada ⇒ AK compuesta `(Id, InstitucionId)`*
- `Nombre`, `Codigo`, `Activo`.

### 5.3 `PasoAprobacionHorasExtra` (un paso de la cadena) — *hoja; FK compuesta a 5.2*
- `TipoAprobacionId` (long), `Orden` (int), `AprobadorPersonaId` (long). Forma idéntica a
  `PasoAprobacionTipo` del Inc 9.

### 5.4 `SolicitudHoraExtra` (cabecera del trámite) — *referenciada por 5.5 y 5.6 ⇒ AK compuesta*
- `PersonaId` (el funcionario que trabajará la extra).
- `UnidadId` (long?; **snapshot** de la unidad del nombramiento vigente de la persona al crear, para que el reporte por unidad sea reproducible aunque la persona cambie de unidad después).
- `ProponentePersonaId` (la jefatura que solicita).
- `Justificacion` (string, obligatoria).
- `Estado` (`EstadoSolicitudHoraExtra`).
- `NivelActual` (int; nivel de la cadena que está pendiente).
- `TotalHoras` (decimal), `CostoEstimadoTotal` (decimal).
- `SalarioBaseSnapshot` (decimal; `Plaza.MontoBase` del nombramiento vigente de la persona al crear — **salario base mensual bruto en colones**; ver §9).
- `DivisorSnapshot` (int; el divisor vigente al crear — para reproducir el cálculo).
- `FechaCreacion` (DateTimeOffset).

### 5.5 `DetalleHoraExtra` (una línea por día) — *hoja; FK compuesta a 5.4*
- `SolicitudId` (long), `Fecha` (DateOnly), `Horas` (decimal).
- `Tipo` (`TipoHoraExtra`; derivado de la fecha al crear).
- `FactorAplicado` (decimal; snapshot del factor según tipo).
- `CostoEstimado` (decimal; `SalarioBaseSnapshot ÷ DivisorSnapshot × FactorAplicado × Horas`).
- `ExcedeTope` (bool; aviso: horas laborables de la jornada de ese día + `Horas` > `TopeHorasDia`).

### 5.6 `AprobacionHoraExtra` (paso de la cadena de una solicitud concreta — snapshot) — *hoja; FK compuesta a 5.4*
- `SolicitudId` (long), `Orden` (int), `AprobadorPersonaId` (long).
- `Estado` (`EstadoPasoAprobacionHE`), `ResueltoPor` (long?), `Fecha` (DateTimeOffset?), `Motivo` (string?).

### 5.7 Enums (namespace `HorasExtra`, propios por el desacople de A1)
```
EstadoSolicitudHoraExtra { EnAprobacion, Aprobada, Rechazada, Cancelada }
TipoHoraExtra            { Ordinaria, FeriadoDescanso }
EstadoPasoAprobacionHE   { Pendiente, Aprobado, Rechazado, Omitido }
```

---

## 6. Cálculo del costo — `CalculadoraHoraExtra`

Función **pura** (sin dependencias de BD), para poder probarla en aislamiento:

```
valorHora = salarioBaseMensual / divisor
factor    = tipo == Ordinaria ? factorOrdinaria : factorFeriadoDescanso
costo     = valorHora * factor * horas
```

- Opera en `decimal`; el redondeo final a colones lo define el constructor (ver §10).
- **Derivación del tipo** (en el servicio, no en la función pura, porque consulta catálogos): para una
  `persona` + `fecha`:
  - Si existe un `Feriado` activo de la institución en esa fecha **o** el `JornadaDia` del día de la
    semana de la **asignación de jornada vigente** de la persona es **no laborable** ⇒
    `FeriadoDescanso`.
  - En otro caso ⇒ `Ordinaria`.
  - Si la persona **no tiene jornada asignada vigente**: se asume laborable de L-V (no feriado) para la
    derivación; el aviso de tope no aplica (sin jornada no hay horas laborables base). *(Decisión a
    confirmar con IFAM — ver §10.)*
- **Aviso de tope** (`ExcedeTope`): `horasLaborablesDelDia` (de la `JornadaDia`, 0 si no laborable o
  sin jornada) `+ Horas > TopeHorasDia`.

---

## 7. Flujo y autorización (el "cómo" ya resuelto)

Calca el flujo del Inc 9 (snapshot de cadena + avance por nivel), adaptado a HE.

- **Solicitar** `POST /horas-extra` (la jefatura): el actor debe tener a `PersonaId` en su **población**
  (`AlcanceHelper`/`AlcancePoblacion`; admin institución bypass). Valida: justificación no vacía, ≥1
  línea, cada `Fecha >= HoyCR()` (es autorización **previa**; no se autorizan días pasados — ver §10),
  `Horas > 0`. El servicio, en una transacción:
  1. Resuelve el **salario base**: `Plaza.MontoBase` del nombramiento vigente de la persona. Si no hay
     nombramiento vigente con plaza y `MontoBase > 0` ⇒ **409** ("el funcionario no tiene salario base
     para costear la extra").
  2. Por cada línea: deriva `Tipo`, calcula `CostoEstimado` y `ExcedeTope`; suma `TotalHoras` y
     `CostoEstimadoTotal`.
  3. **Snapshotea** los pasos de la cadena activa (`ParametrosHoraExtra.TipoAprobacionId`) en filas
     `AprobacionHoraExtra`. Si no hay cadena o no tiene pasos ⇒ estado **Aprobada**; si hay ⇒
     **EnAprobacion**, `NivelActual = 1`.
- **Bandeja** `GET /horas-extra/bandeja`: solicitudes `EnAprobacion` cuyo **nivel actual** incluye (como
  `AprobadorPersonaId`) a la **persona ligada** del actor (`usuario.PersonaId`). Admin institución ve
  todas las de su institución.
- **Aprobar / Rechazar** `POST /horas-extra/{id}/aprobar|rechazar`: el actor debe ser aprobador del
  **nivel actual** (su `PersonaId` figura en un `AprobacionHoraExtra` del `NivelActual`, `Pendiente`) y
  **no ser el proponente**. Aprobar marca su paso `Aprobado`; si el nivel queda satisfecho (cualquiera
  del nivel aprobó), avanza `NivelActual`; si era el último ⇒ **Aprobada** (terminal). Rechazar ⇒
  solicitud **Rechazada** (motivo obligatorio), se detiene.
- **Cancelar** `POST /horas-extra/{id}/cancelar`: el **proponente** (o admin) mientras esté
  `EnAprobacion`.
- **Seguimiento** `GET /horas-extra` (el proponente ve las suyas; admin las de la institución),
  `GET /horas-extra/{id}` (detalle: líneas + costo + cadena y su avance).
- **Reporte** `GET /horas-extra/reportes/resumen?desde&hasta`: agregados de **horas y costo** por
  persona y por unidad (la **unidad snapshot** de cada solicitud, §5.4 — no la unidad actual de la
  persona), **solo solicitudes Aprobadas**, en el rango. Gated `horas-extra.ver` (RH).
- **Config** (gated `horas-extra.configurar`, RH/admin):
  - `GET/PUT /horas-extra/config/parametros` (divisor, factores, tope, cadena activa).
  - `GET/POST/PUT /horas-extra/config/cadenas` (+ `.../cadenas/{id}/pasos` para definir la cadena
    ordenada de aprobadores).

### Permisos nuevos (seed en migración, patrón `ON CONFLICT DO NOTHING`)
- `('horas-extra','configurar')` — parametrizar cálculo y cadena.
- `('horas-extra','ver')` — ver el reporte/resumen de costos.
- El **solicitar** no usa permiso: se gatea por **población** (jefatura). El **aprobar** no usa permiso:
  se gatea por ser **aprobador-persona** del nivel. El **admin institución** entra por bypass.

---

## 8. Decisiones de implementación (el "cómo")

### 8.1 Endpoints (Minimal API, archivo por módulo en `Gente360.Api/Endpoints/`, registrados en `Program.cs`)
- `HorasExtraEndpoints.cs` — `MapGroup("/horas-extra")`: solicitar, bandeja, aprobar, rechazar,
  cancelar, listar, detalle, reporte.
- `HorasExtraConfigEndpoints.cs` — `MapGroup("/horas-extra/config")`: parámetros + cadenas/pasos.

### 8.2 Frontend (`frontend/src/app/features/horas-extra/` + `core/api/horas-extra.api.ts`)
- **Solicitar** (jefatura): elegir funcionario de su población, agregar líneas (fecha + horas) con el
  **costo estimado y el tipo mostrados en vivo** y el aviso de tope por línea; total al pie.
- **Bandeja** (aprobadores): pendientes de mi nivel, con detalle y botones aprobar/rechazar (motivo).
- **Seguimiento** (proponente): mis solicitudes y su estado/avance de cadena.
- **Reporte** (RH): horas y costo por persona/unidad en un rango.
- **Config** (RH): parámetros de cálculo y editor de la cadena de aprobación (pasos ordenados).

### 8.3 Notificaciones (módulo Inc 12)
El módulo de notificaciones del Inc 12 **no es una API de "enviar"**: es un worker que genera eventos
desde la bitácora (`GeneradorEventos`), resuelve destinatarios (`ResolutorDestinatarios`) y manda un
**digest diario** (`GeneradorDigest`), con ramas **por módulo** cableadas a mano (catálogo de tipos,
mapa de acciones, `entidadTipo`). Enchufar HE es por tanto una **extensión aditiva** de esos puntos
— el mismo cableado que cada módulo de aprobación ya tiene —, no un refactor: es el **único** punto
donde HE toca código compartido de otro incremento, y es la excepción acotada a la regla A1 (§4).
- HE se comporta **igual que sus hermanos** (vacaciones, permisos, acciones de personal): los
  aprobadores del nivel actual se enteran por el **digest diario**. El sistema hoy **no** manda aviso
  inmediato por nivel (es un no-objetivo deliberado del Inc 12). *(Si IFAM quiere aviso inmediato, es
  trabajo extra sobre el worker; ver §10.)*
- Al **Aprobar** (terminal) o **Rechazar** ⇒ evento que notifica al **proponente**, por el mismo
  mecanismo.
- Tareas concretas: agregar el **catálogo de tipos** de HE, las ramas de HE en `ResolutorDestinatarios`
  y `GeneradorEventos`, y el conteo de HE en `GeneradorDigest`. *(Fallback de destinatario cuando un
  nivel no resuelve a una persona con usuario: ver §10.)*

### 8.4 Migraciones y pruebas
- Una migración EF nueva con las 6 tablas (§5), RLS + GRANT por tabla, y el **seed** de permisos y de
  `ParametrosHoraExtra` por institución con los valores por defecto.
- Todas las tablas nuevas entran en `NoFugaTests.cs`.
- Pruebas de integración (Testcontainers): cálculo y derivación de tipo (ordinaria/feriado/descanso),
  snapshot de costo reproducible, snapshot y avance de la cadena multi-nivel, separación de deberes
  (proponente no aprueba), aviso de tope, 409 sin salario base, no fuga entre tenants.
- `CalculadoraHoraExtra` con pruebas unitarias puras (sin BD).

---

## 9. Puntos de integración con lo existente (solo lectura)
- `Plaza.MontoBase` vía `Nombramiento` vigente de la persona (`Dominio/Expediente/`, `Dominio/Plazas/`)
  — es el **salario base mensual bruto** en colones (el mismo valor que la constancia salarial ya
  presenta como "salario base mensual"; `ServicioConstancias` lee `detalle.Plaza.MontoBase`). Del mismo
  nombramiento vigente se lee la **unidad** para el snapshot de §5.4.
- `Feriado` (activo, por institución) y `AsignacionJornada`/`JornadaDia` vigente (`Dominio/Vacaciones/`,
  `Dominio/Asistencia/`) → derivar el tipo de extra y las horas laborables del día para el aviso.
- `AlcanceHelper`/`AlcancePoblacion` (`Dominio/Equipo/` o `Seguridad/`) → población de la jefatura.
- `Persona`, `Unidad` (`Dominio/Expediente/`, `Dominio/Catalogos/`) → reporte y presentación.
Ninguno se modifica; a lo sumo se les agregan consultas de solo lectura.

---

## 10. Lo que queda a criterio del constructor / a confirmar con IFAM
- **Redondeo** del costo (a colón entero vs. 2 decimales) y presentación de moneda.
- Si el **divisor** por defecto (240) y los factores (1.5 / 2.0) son los que IFAM usa, o si varían por
  institución desde el día uno (el modelo ya lo permite; es solo el valor sembrado).
- Si se permiten **fechas de hoy** además de futuras, y el tratamiento exacto de **días pasados**
  (la decisión actual: solo `Fecha >= HoyCR()`).
- Qué hacer cuando una **persona sin jornada asignada** entra en una solicitud (supuesto actual:
  laborable L-V, sin aviso de tope).
- **Acumulación entre solicitudes**: si dos solicitudes cubren la misma persona+fecha, el aviso de tope
  hoy mira solo dentro de una solicitud. Bloqueo/aviso cruzado queda como mejora futura.
- Nombres internos de repositorios/servicios y la forma exacta de los DTOs y su validación, siguiendo
  el estilo de permisos/acciones de personal.
- Si el "una cadena activa por institución" se modela como FK en `ParametrosHoraExtra` (propuesto) o con
  una bandera `Activo` única en el catálogo de cadenas.
- **Fallback de notificación** cuando un nivel de la cadena no resuelve a una persona con usuario.
- **Inmediatez de la notificación:** la decisión actual es avisar a los aprobadores por el **digest
  diario** (como el resto del sistema). Aviso inmediato por nivel sería trabajo extra sobre el worker
  del Inc 12.
- Cómo se empaqueta en tareas para el SDD (lo define el plan).

---

## 11. Resumen de entidades nuevas
| Entidad | Rol | Clave |
|---------|-----|-------|
| `ParametrosHoraExtra` | Config de cálculo + cadena activa (1 por institución) | hoja |
| `TipoAprobacionHorasExtra` | Catálogo de cadena de aprobación | AK `(Id, InstitucionId)` |
| `PasoAprobacionHorasExtra` | Paso ordenado de la cadena (aprobador-persona) | hoja |
| `SolicitudHoraExtra` | Cabecera (persona, unidad snapshot, proponente, totales, snapshots salario/divisor) | AK `(Id, InstitucionId)` |
| `DetalleHoraExtra` | Línea por día (fecha, horas, tipo, factor, costo, aviso tope) | hoja |
| `AprobacionHoraExtra` | Snapshot de la cadena de una solicitud + su avance | hoja |

**Permisos nuevos:** `horas-extra.configurar`, `horas-extra.ver`.
