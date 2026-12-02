# Gente 360 — Incremento 10: Vista de jefatura / Mi equipo — diseño

**Fecha:** 2026-12-01
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan (`docs/superpowers/plans/2026-12-01-gente360-inc10-vista-jefatura.md`)

## 1. Intención y por qué

Darle a una **jefatura** un tablero **"Mi equipo"**: ver a su gente (su unidad + descendientes, por el
motor de población ya construido, RF-SEG-02), con indicadores, próximos vencimientos, una **bandeja
consolidada** de aprobaciones pendientes, y drill a cada expediente en **solo lectura**. Complementa el
autoservicio (Inc 8, "lo mío") con la vista "lo de mi equipo". Es **analítica y composición de solo
lectura**: no agrega dominio transaccional ni tablas; las aprobaciones delegan a los flujos existentes.

Decisiones del usuario: (1) **tablero completo** (roster + indicadores + vencimientos + drill); (2)
alcance **por población** (`personas.ver` + nombramiento vigente → unidad + descendientes); (3) **bandeja
consolidada**; (4) **indicadores/agregados** acotados por población.

## 2. Objetivos

- **Mi equipo = mi población.** El equipo del actor son las personas en su `AlcanceVisible.UnidadIds`
  (unidad del nombramiento vigente + descendientes; admin con `personas.ver.todas` → total). Resuelto
  con `IAlcancePoblacion.ResolverAsync` (ya existe).
- **Roster** del equipo (reusa `IPersonaRepositorio.BuscarAsync` con `FiltroPersonas.UnidadesPermitidas`
  = `alcance.UnidadIds`, exactamente como `GET /personas` hoy).
- **Indicadores acotados**: dotación de mi población (por estado/unidad/condición) y vacaciones del
  equipo (devengado/reservado/disponible/consumido por unidad), con un `IEquipoConsulta` **nuevo**
  acotado por población (los reportes de Inc 7 son institución-completa y gated `reportes.ver`, que una
  jefatura no tiene).
- **Próximos vencimientos** (en N días, N configurable, default 30): nombramientos a **plazo fijo** que
  expiran y **incapacidades** que terminan, acotados a la población.
- **Bandeja consolidada** de pendientes de aprobación: fusiona (lectura) las 3 bandejas existentes
  (vacaciones, permisos, acciones de personal) en una sola lista etiquetada por tipo. **Las aprobaciones
  siguen usando los endpoints por tipo** (ver §5, ruling).
- **Drill read-only** a cada miembro: reusa los endpoints por persona ya gated `personas.ver` + población
  (`/personas/{id}/expediente|nombramientos|antiguedad|atestados|documentos|vacaciones/saldo|permisos|
  incapacidades`) y la pantalla `ExpedienteComponent` (ruta `personas/:id`).

## 3. No-objetivos (explícitos)

- **Sin tablas nuevas, sin migración, sin permiso nuevo.** Se gatea con `personas.ver` + la población
  del actor; `Vacío` (sin nombramiento, no admin) → 403.
- **La bandeja consolidada NO unifica la autoridad de aprobación.** Un jefe que es aprobador designado
  de vacaciones/permisos NO es automáticamente aprobador de la cadena de acciones de personal (ni
  viceversa): cada bandeja aplica su propia elegibilidad; el consolidado solo las muestra juntas. Las
  acciones de aprobar/rechazar delegan a los endpoints existentes de cada tipo.
- **Sin edición desde la vista de jefatura.** Todo el drill es lectura; registrar atestados, nombrar,
  etc. sigue en los módulos de RH/autoservicio.
- **Sin escalamiento/plazos/notificaciones** (eso es el módulo de Alertas, otro incremento).

## 4. Restricciones (heredadas)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL + RLS; Angular 22 standalone + signals.
- Multiinstitución: toda consulta filtra `InstitucionId == inst` + RLS; además se acota por
  `UnidadId ∈ alcance.UnidadIds` (cuando el alcance no es total).
- Reutilizar: `IAlcancePoblacion`/`AlcanceVisible` (expone `UnidadIds`), `IPersonaRepositorio.BuscarAsync`
  (acepta `UnidadesPermitidas`), las 3 `BandejaAsync` con sus contextos (vacaciones/permisos vía
  `IServicioAprobacionJerarquica`; acciones vía persona-aprobadora de la cadena), `ISaldoVacacionesServicio`
  + `CalculadoraDevengo`/`CalculadoraAntiguedad` (motor puro) para el agregado de vacaciones, los
  endpoints read-only por persona (§6 del reporte de exploración), y `ExpedienteComponent`.
- Enums como string en DTOs. `IReloj.HoyCR()` para cortes/vencimientos. Encoding: en `.cs`/`.ts` nunca
  acentos/ñ literales (`\u00XX`), verificar sobre el blob commiteado con ambos greps (no-ASCII y
  `00xx`-sin-backslash).

## 5. Enfoques y rulings

### 5.1 Alcance (elegido: resolver la población del PROPIO actor)
Todos los `/equipo/*` resuelven `alcance = IAlcancePoblacion.ResolverAsync(actor, inst)` y acotan por
`alcance.UnidadIds`. **No reciben** un id de unidad/persona del cliente (el equipo es el del actor). Si
`alcance` es `Vacío` → 403 ("no tienes un equipo asignado"). Admin (`ver.todas`) → total (ve toda la
institución como su "equipo"; aceptable).

### 5.2 Agregados (elegido: `IEquipoConsulta` nuevo, acotado — NO tocar `IReportesConsulta`)
Los reportes de Inc 7 son institución-completa y gated `reportes.ver`. Para no acoplar ni degradar ese
módulo, se crea `IEquipoConsulta` con métodos acotados por `UnidadIds`, reusando el **motor puro** y el
patrón batch (como `ReportesConsulta.FilasVacaciones`). *Ruling: se acepta alguna duplicación de las
consultas GROUP BY para dejar Inc 7 intacto; si el implementador ve una extracción limpia a un helper
compartido sin cambiar el comportamiento de Inc 7, puede hacerla.*

### 5.3 Bandeja consolidada (elegido: fusión de lectura de las 3 bandejas con sus propios contextos)
`GET /equipo/pendientes` llama a las 3 `BandejaAsync` con **sus** contextos (vacaciones/permisos:
`UnidadesAprobablesAsync` + respaldo central por población; acciones: `actor.PersonaId` en la cadena),
fusiona los items en un DTO común con un discriminador `tipo` + un `resumen` legible + `rutaAprobacion`
(el endpoint existente por tipo), ordenados por `fechaCreacion`. *Ruling: el consolidado es una vista;
la autoridad y el aprobar/rechazar quedan en cada tipo (un jefe ve en su consolidado solo lo que cada
bandeja ya le mostraría — no se amplía ni unifica la elegibilidad).* Las acciones de aprobar/rechazar en
el frontend delegan al API del tipo correspondiente.

### 5.4 Vencimientos (elegido: 2 consultas nuevas acotadas)
No existen consultas "vence pronto". Se agregan (en los repos o en `IEquipoConsulta`): nombramientos
`Condicion==PlazoFijo && VigenciaHasta in [hoy, hoy+N]`, acotados por `UnidadId ∈ UnidadIds`; e
incapacidades `Estado==Registrada && FechaFin in [hoy, hoy+N]`, acotadas por la `UnidadId` de la persona.
N default 30 (parámetro `dias`).

## 6. API (endpoints nuevos — grupo `/equipo`, auth + `personas.ver` + población propia)

- `GET /equipo/resumen` → `EquipoResumen`: dotación de mi población (totales + por estado/unidad/
  condición) + vacaciones del equipo (totales + por unidad) + conteos de pendientes (por tipo) +
  conteo de vencimientos próximos. (Una sola llamada para las tarjetas de cabecera; o el front hace
  varias — ver §7.)
- `GET /equipo/roster?texto=&estado=&unidadId=&pagina=&tamano=` → página de personas de mi población
  (reusa `BuscarAsync` con `UnidadesPermitidas = alcance.UnidadIds`).
- `GET /equipo/vencimientos?dias=30` → `{ nombramientos: [...], incapacidades: [...] }` próximos a
  vencer, acotados.
- `GET /equipo/pendientes?pagina=&tamano=` → bandeja consolidada: items `{ tipo, id, personaId,
  personaNombre, unidadId, resumen, fechaCreacion }` de las 3 bandejas fusionadas.
- (El drill read-only NO necesita endpoints nuevos: usa los `/personas/{id}/*` existentes.)

Si `alcance` es `Vacío` → 403 en todos. Admin → total.

## 7. Frontend (Angular 22)

- `core/api/equipo.api.ts`: `resumen()`, `roster(filtro)`, `vencimientos(dias?)`, `pendientes(pagina,
  tamano)`; para aprobar/rechazar desde el consolidado, reusa los API existentes
  (`VacacionesApi`/`PermisosApi`/`AccionesPersonalApi`) según el `tipo` del item.
- **Mi equipo** (`features/equipo/mi-equipo.{ts,html}`): tablero (mirror de `TableroComponent`):
  tarjetas KPI (activos, saldos de vacaciones del equipo, # pendientes, # vencimientos), tabla de
  **roster** (con enlace a `personas/:id` = expediente read-only), sección de **vencimientos**, y una
  sección/pestaña de **pendientes** (la bandeja consolidada) con botones aprobar/rechazar que delegan al
  API del tipo (reusa `MotivoFormComponent` para el rechazo). Signals, OnPush, `@if`/`@for`, nunca
  `[(ngModel)]`.
- Ruta `mi-equipo` (gated `permisoGuard('personas.ver')`). Nav: usar el placeholder existente del grupo
  **Trabajo** (`Mi bandeja`, `/bandeja`, `pronto:true`) → convertirlo en **"Mi equipo"** (`/mi-equipo`,
  `permiso:'personas.ver'`), o agregar un item nuevo en ese grupo. (La bandeja consolidada puede ser una
  pestaña del tablero o su propia ruta `/mi-equipo/pendientes`.)
- El drill reusa `ExpedienteComponent` (ya existe en `personas/:id`); desde el roster se enlaza ahí. La
  jefatura ya lo ve en solo lectura (los write panels del expediente están gated por sus permisos).

## 8. Rulings y notas (a confirmar con IFAM)

1. **Mi equipo = unidad del nombramiento vigente + descendientes** (admin → total). Una jefatura sin
   nombramiento vigente (o sin `personas.ver`) no tiene equipo → 403.
2. **La bandeja consolidada no unifica autoridad**: muestra juntas las 3 bandejas, cada una con su
   elegibilidad; aprobar/rechazar delega al flujo del tipo. (Un jefe puede ver pendientes de vacaciones
   de su unidad aunque no sea aprobador de la cadena de acciones de esa misma persona.)
3. **Indicadores acotados por población** en un `IEquipoConsulta` nuevo (no se tocan los reportes de Inc
   7 ni su permiso).
4. **Vencimientos** default 30 días (parámetro), plazo fijo + incapacidades; ampliable a otros tipos
   (atestados por vencer, etc.) como follow-up.
5. **Sin tabla/migración/permiso nuevo.** Todo sobre entidades y permisos existentes.
6. `Unidad.JefaturaPersonaId` ya existe pero **no** se usa para el alcance en v1 (el alcance sale del
   nombramiento del actor, consistente con el resto del sistema); usarlo para "jefe formal de la unidad"
   es un posible follow-up.

## 9. Despliegue
- **Sin migración.** Nada que sembrar. Prerrequisito: las jefaturas tienen `personas.ver` + un
  nombramiento vigente en su unidad (ya es el caso del rol jefatura demo). Runbook `docs/despliegue-inc10.md`.
