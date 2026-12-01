# Gente 360 — Incremento 9: Acciones de personal (movimientos) — diseño

**Fecha:** 2026-12-01
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan (`docs/superpowers/plans/2026-12-01-gente360-inc9-acciones-personal.md`)

## 1. Intención y por qué

Formalizar los **movimientos de personal** (traslado, ascenso, reasignación, cambio de jornada,
cambio de condición, prórroga) como un **flujo con aprobación** que, al completarse, **genera el
nombramiento resultante** (cerrando el vigente) con su **número de acción de personal**. Hoy un
nombramiento se crea/cierra como acción directa de RH (`personas.editar`), sin solicitud ni
aprobación. Este incremento agrega el ciclo solicitud → aprobación (en cadena, configurable) → efecto.

Decisiones del usuario (las cuatro que guían el diseño):
1. **Conjunto tipado de movimientos con reglas por tipo.**
2. **Aprobación parametrizable:** cada *tipo de acción* se asocia a un *tipo de aprobación*; un tipo de
   aprobación define **uno o más aprobadores (personas) en un orden** (cadena secuencial por niveles).
3. **La jefatura propone, RH aprueba** (la jefatura propone sobre su población; quién aprueba lo define
   la cadena configurada — típicamente RH).
4. **Auto-aplica al aprobar** el último nivel: cierra el nombramiento vigente y crea el resultante, en
   una sola transacción.

## 2. Objetivos

- **Catálogo de tipos de acción** (`TipoAccionPersonal`): nombre + **clase de movimiento** (enum con
  reglas) + **tipo de aprobación** asociado. Parametrizable por institución.
- **Catálogo de tipos de aprobación** (`TipoAprobacion`) con **pasos ordenados**; cada paso referencia
  una o más **personas aprobadoras**; el nivel se satisface cuando **cualquiera** de las personas de
  ese nivel aprueba (los niveles se recorren **en orden**).
- **Solicitud de acción de personal:** la jefatura (sobre su población) la crea eligiendo un tipo de
  acción y capturando el nombramiento destino + fecha efectiva + número de acción de personal +
  justificación. Al crearse se **congela** (snapshot) la cadena de aprobación vigente del tipo.
- **Aprobación en cadena:** cada aprobador del **nivel actual** aprueba o rechaza desde su bandeja;
  aprobar avanza al siguiente nivel; aprobar el **último** nivel **auto-aplica**; rechazar en cualquier
  nivel corta el flujo (Rechazada). Separación de deberes: el proponente no puede aprobar.
- **Efecto (auto-aplica):** en una transacción — cierra el nombramiento vigente (fija `VigenciaHasta` =
  fecha efectiva, patrón de `CesarAsync`) e inserta el nuevo `Nombramiento` (el constraint EXCLUDE
  rechaza solapes) con el número de acción de personal; + bitácora. Espeja el patrón transaccional de
  Permisos (`ResolverAsync` crea su artefacto al aprobar).

## 3. No-objetivos (explícitos)

- **No es el motor de flujos no-code completo de MOD-FLU** (RF-FLU). v1 = cadena **ordenada de
  aprobadores-persona**, solo para acciones de personal. Sin condiciones/ramas, sin diseño visual.
- **Sin escalamiento por plazos vencidos** (RF-FLU-04) ni **delegación** (RF-AUT-06) en v1 — follow-ups.
- **Sin PDF/resolución membretada** de la acción (RF-DOC-09) — follow-up (el módulo de Oficios/plantillas
  no está en Gente 360 aún).
- **Sin reversa del nombramiento** una vez aplicado (si se aprobó por error, se corrige con otra acción
  o por el flujo de cese/alta de RH). La solicitud aplicada queda inmutable.
- **La cadena se congela al crear la solicitud**: cambiar el tipo de aprobación después no afecta
  solicitudes en curso.

## 4. Restricciones (heredadas)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL + RLS; Angular 22 standalone + signals.
- Multiinstitución: toda consulta filtra `InstitucionId == inst` + RLS. Tablas nuevas con el patrón
  RLS (ENABLE ROW LEVEL SECURITY + POLICY aislamiento_institucion + GRANT) y **clave alterna compuesta
  `(id, institucion_id)` + FKs compuestas** (las FK no respetan RLS).
- Enums como string en DTOs. `IReloj.HoyCR()` para fechas. Encoding: en `.cs`/`.ts` nunca acentos/ñ
  literales (`\u00XX`), verificar sobre el blob commiteado (y sin backslash caído: `grep -nE "00(e1|..)"`
  todo con `\u`).
- Reutilizar: `INombramientoRepositorio` (el cierre del vigente = patrón `CesarAsync`; el alta = patrón
  `CrearAsync` con el EXCLUDE), el patrón `ResolverAsync` transaccional de Permisos, el patrón
  bandeja/aprobar de Vacaciones/Permisos, `AlcancePoblacion`/`AlcanceHelper` (para que la jefatura
  proponga solo sobre su población), bitácora.

## 5. Modelo (entidades nuevas)

```
enum ClaseMovimiento { Traslado, Ascenso, Reasignacion, CambioJornada, CambioCondicion, Prorroga }
enum EstadoSolicitudAccion { Solicitada, EnAprobacion, Aprobada, Rechazada, Cancelada }
enum EstadoPasoAprobacion  { Pendiente, Aprobado, Rechazado, Omitido }

// Config
TipoAprobacion     { Id, InstitucionId, Nombre, Activo }
PasoAprobacionTipo { Id, InstitucionId, TipoAprobacionId, Orden (int), AprobadorPersonaId }  // >1 por Orden = nivel con varias personas
TipoAccionPersonal { Id, InstitucionId, Nombre, Codigo, Clase (ClaseMovimiento), TipoAprobacionId, Activo }

// Transaccional
SolicitudAccionPersonal {
  Id, InstitucionId, PersonaId, TipoAccionPersonalId,
  // nombramiento destino (lo que el movimiento produce):
  Puesto, Clase, Especialidad?, UnidadId?, Jornada, Condicion,
  FechaEfectiva (DateOnly), NumeroAccionPersonal?, Justificacion?,
  Estado (EstadoSolicitudAccion), NivelActual (int),
  SolicitadoPor (usuarioId), FechaCreacion,
  ResueltoPor?, FechaResolucion?, MotivoRechazo?,
  NombramientoResultanteId?  // se llena al auto-aplicar
}
AprobacionAccion {  // snapshot de la cadena, por solicitud
  Id, InstitucionId, SolicitudId, Orden, AprobadorPersonaId,
  Estado (EstadoPasoAprobacion), ResueltoPor?, Fecha?, Motivo?
}
```

## 6. Reglas por clase de movimiento (v1)

Todas producen un nombramiento destino; la **regla** dice qué debe cambiar respecto del vigente (se
valida al crear la solicitud, comparando contra el nombramiento vigente de la persona):
- **Traslado:** `UnidadId` distinta del vigente (el resto puede mantenerse).
- **Ascenso / Reasignación:** `Puesto`/`Clase` distintos (ascenso y reasignación comparten validación en
  v1; la diferencia es semántica/etiqueta). *Ruling: no validamos "ascenso = clase superior" porque no
  hay escalafón/orden de clases en el catálogo; queda como follow-up.*
- **CambioJornada:** `Jornada` distinta.
- **CambioCondicion:** `Condicion` distinta.
- **Prorroga:** mismos datos del vigente, solo extiende la vigencia (nueva `FechaEfectiva` y, para plazo
  fijo, nueva `VigenciaHasta`); exige que el vigente sea `PlazoFijo`.
Común: `FechaEfectiva > vigente.VigenciaDesde` (si no, el rango quedaría vacío). Si la persona no tiene
nombramiento vigente → 409 (una acción de personal modifica un nombramiento existente; el ingreso
inicial sigue siendo el alta directa de RH).

## 7. Flujo y autorización

- **Proponer** `POST /acciones-personal` (la jefatura): el actor debe tener a la persona en su
  **población** (`AlcanceHelper`/`AlcancePoblacion`) — reusa el mismo criterio que la bandeja de
  vacaciones usa para "mis unidades". (Admin institución: bypass.) Valida la clase. Crea la solicitud
  `EnAprobacion` (o `Aprobada`+auto-aplica si el tipo de aprobación no tiene pasos), `NivelActual=1`, y
  **snapshotea** los pasos del `TipoAprobacion` en filas `AprobacionAccion`.
- **Bandeja** `GET /acciones-personal/bandeja`: devuelve las solicitudes cuyo **nivel actual** incluye
  (como `AprobadorPersonaId`) a la **persona ligada** del actor (vía `usuario.PersonaId`), en estado
  `EnAprobacion`. (Admin institución ve todas las de su institución.)
- **Aprobar/Rechazar** `POST /acciones-personal/{id}/aprobar|rechazar`: el actor debe ser un aprobador
  del **nivel actual** (su `PersonaId` figura en un `AprobacionAccion` del `NivelActual`, Pendiente) y
  **no ser el proponente** (separación de deberes). Aprobar marca su paso Aprobado; si el nivel queda
  satisfecho (cualquiera aprobó), avanza `NivelActual`; si era el último, **auto-aplica**. Rechazar →
  solicitud `Rechazada` (con motivo), se detiene.
- **Auto-aplicar** (una transacción, patrón `ResolverAsync` + `CesarAsync`): cerrar el nombramiento
  vigente a la `FechaEfectiva` (conditional `ExecuteUpdate` de `VigenciaHasta`, como el cese), insertar
  el nuevo `Nombramiento` (con `NumeroAccionPersonal`; el EXCLUDE valida el no-solape → si choca, la
  aprobación falla con 409 y la solicitud NO queda aprobada), enlazar `NombramientoResultanteId`, marcar
  `Aprobada`, + bitácora. (No cambia `Persona.Estado`: sigue Activo; esto NO es un cese.)
- **Cancelar** `POST /acciones-personal/{id}/cancelar`: el proponente (o admin) cancela mientras esté
  `EnAprobacion`.
- **Config** `GET/POST/PUT /acciones-personal/config/tipos-aprobacion` (+ pasos) y
  `.../tipos-accion`: gated **`acciones-personal.configurar`** (RH/admin).

### Permisos nuevos (seed en migración)
- `('acciones-personal','configurar')` — parametrizar tipos de acción y de aprobación.
- (El **proponer** no usa permiso: se gatea por población, como la jefatura. El **aprobar** no usa
  permiso: se gatea por ser aprobador-persona del nivel. El **admin institución** entra por bypass.)

## 8. API (resumen)

- Config (gated `acciones-personal.configurar`): `GET/POST/PUT /acciones-personal/config/tipos-aprobacion`,
  `.../tipos-aprobacion/{id}/pasos` (definir la cadena ordenada), `GET/POST/PUT
  /acciones-personal/config/tipos-accion`.
- Flujo: `POST /acciones-personal` (proponer), `GET /acciones-personal/bandeja` (mis pendientes de
  aprobar), `GET /acciones-personal` (listar/seguimiento — proponente ve las suyas; admin las de la
  institución), `GET /acciones-personal/{id}` (detalle + cadena), `POST /acciones-personal/{id}/aprobar`,
  `/rechazar` (motivo), `/cancelar`.
- `GET /acciones-personal/tipos-accion` (activos, para el formulario de proponer) — auth + población.

## 9. Frontend (Angular 22)

- `core/api/acciones-personal.api.ts`.
- **Configuración** (`features/acciones-personal/configuracion-*`): pantallas para tipos de aprobación
  (con editor de pasos ordenados: agregar persona, subir/bajar orden) y tipos de acción (nombre, clase,
  tipo de aprobación). Ruta gated `permisoGuard('acciones-personal.configurar')`.
- **Proponer** (dentro del Expediente 360 como panel/pestaña, o una pantalla propia): elegir tipo de
  acción, capturar el nombramiento destino + fecha efectiva + N° de acción + justificación.
- **Bandeja** (`features/acciones-personal/bandeja`): mis solicitudes por aprobar (nivel actual),
  aprobar/rechazar (reusa `MotivoFormComponent`), mirror de `bandeja-vacaciones`. Ruta sin permiso
  (la API filtra). Ítem de menú en **Gestión Humana**.
- **Seguimiento**: la jefatura ve el estado de las que propuso (nivel actual, quién falta).

## 10. Rulings y notas (a confirmar con IFAM)

1. **Cadena = niveles ordenados; un nivel con varias personas se satisface con que CUALQUIERA apruebe**
   (no "todas"). *Si IFAM quiere "todas en el nivel", es un cambio acotado en la condición de avance.*
2. **La cadena se congela al crear la solicitud** (reconfigurar no afecta las en curso).
3. **Separación de deberes:** el proponente no puede aprobar aunque figure en la cadena.
4. **Aprobador sin usuario ligado** (su persona no tiene `usuario.persona_id`): no podrá aprobar desde
   su bandeja → la solicitud se traba en ese nivel. El **admin institución** puede aprobar (bypass) para
   destrabar. *La config debería advertir; validarlo es follow-up.*
5. **Ascenso vs reasignación** no se distinguen por regla (no hay escalafón); misma validación, etiqueta
   distinta.
6. **Auto-aplicar NO cambia `Persona.Estado`** (no es cese). Si el EXCLUDE rechaza el nuevo nombramiento
   (solape), la aprobación final devuelve 409 y la solicitud queda `EnAprobacion` (el aprobador corrige
   la fecha efectiva con el proponente, o se cancela).
7. **Una migración** nueva (tablas + RLS + composite AK/FK) que además siembra
   `('acciones-personal','configurar')`.

## 11. Despliegue

- Una migración `*_AccionesPersonal` (tablas config + transaccional con RLS; siembra el permiso).
- Otorgar `acciones-personal.configurar` a RH; **parametrizar** al menos un tipo de aprobación (con sus
  pasos) y los tipos de acción antes de usar el flujo. Runbook `docs/despliegue-inc9.md`.
