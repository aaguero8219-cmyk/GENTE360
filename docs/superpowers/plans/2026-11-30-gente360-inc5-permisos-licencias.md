# Permisos y licencias (Incremento 5) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dar el ciclo completo de permisos y licencias (tipos parametrizables por institución, días y horas, topes con saldo, aprobación jerárquica reutilizada y autoservicio) sobre el Core HR de Gente 360.

**Architecture:** Dominio `Gente360.Dominio.Permisos` con dos tablas nuevas (`tipo_permiso`, `solicitud_permiso`); se reutilizan `feriado`, `aprobador_vacaciones` y `periodo_no_computable`. El motor de aprobación jerárquica de Vacaciones (Inc 4) se extrae a un servicio inyectable compartido `IServicioAprobacionJerarquica` que ambos módulos consumen. Autoservicio y gestión por RH comparten el helper `CrearSolicitudPermisoAsync`. Frontend Angular 22 espejo del módulo de Vacaciones.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL, xUnit + Testcontainers; Angular 22 standalone + signals (zoneless, OnPush), Vitest.

**Spec:** `docs/superpowers/specs/2026-11-30-gente360-inc5-permisos-licencias-design.md`

## Global Constraints

- Multiinstitución: toda tabla nueva lleva `institucion_id`, FKs compuestas `(x, institucion_id)` a `persona`/`unidad`/`tipo_permiso`, columnas snake_case.
- RLS: cada tabla nueva `ENABLE ROW LEVEL SECURITY` + `CREATE POLICY aislamiento_institucion ON <t> USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` + `GRANT SELECT, INSERT, UPDATE, DELETE ON <t> TO gente360_app` (patrón exacto de `20261130045010_Vacaciones.cs`).
- Permisos sembrados con `INSERT INTO permiso (recurso, accion) VALUES ('permisos','configurar'),('permisos','aprobar') ON CONFLICT (recurso, accion) DO NOTHING;`. `Down()` revierte `rol_permiso` → `permiso`.
- Autorización vía `IAutorizacion.Puede(usuario, recurso, accion)` (bypass admin). Alcance de población con `AlcanceHelper` (403 por permiso, **404 fuera de alcance**, falla cerrada).
- Recurso de autorización del módulo: `"permisos"`. Permiso central de aprobación: `("permisos","aprobar")`. Configuración: `("permisos","configurar")`.
- Endpoints: una extensión `MapXxx(this IEndpointRouteBuilder)` por grupo, registrada en `Program.cs`; `.RequireAuthorization()`; tenant vía `ctx.InstitucionId`. DI `AddScoped<Interfaz, Impl>()`.
- Encoding: en `.cs`/`.ts` **nunca** acentos ni ñ literales — usar `\u00XX`. En `.md`/`.json`/SQL-en-migración, acentos reales OK. **Verificar los escapes sobre el blob commiteado** (`git show <commit>:<ruta> | LC_ALL=C grep -nP "[^\x00-\x7f]"` vacío) tras cada tarea con strings.
- Enums serializan como string (converter global `JsonStringEnumConverter(allowIntegerValues:false)`); exponer `.ToString()` en DTOs.

## Review Focus

- **Invariante `AfectaAntiguedad`**: debe ser imposible crear/editar un tipo con `AfectaAntiguedad=true` si no es `UnidadMedida=Dias` **y** `ConGoce=false` (400). Prueba en Task 4.
- **Elegibilidad de aprobador tras la extracción**: un aprobador designado de una unidad **descendiente** NO debe poder aprobar la solicitud de una unidad ancestra (la autoridad baja, no sube); y la vía central exige permiso **y** población. Prueba de dirección (R→H→N) en Task 2 y Task 6.
- **Reserva/liberación de saldo**: cancelar o rechazar debe liberar el consumo y, si había periodo no computable, eliminarlo; aprobar un tipo `AfectaAntiguedad` debe crear exactamente un `periodo_no_computable`. Pruebas en Task 6.
- **Coherencia días/horas**: una solicitud de tipo-horas con `HoraFin ≤ HoraInicio` → 400; una de tipo-días con 0 días hábiles (fin de semana/feriado) → 400; campos del tipo equivocado ignorados/rechazados. Pruebas en Task 5.
- **Aislamiento entre instituciones**: ningún endpoint de permisos (tipos, solicitudes, bandeja, saldos) revela ni toca datos de otra institución. Suite dedicada en Task 8.

---

## File Structure

- `backend/src/Gente360.Dominio/Permisos/` — `TipoPermiso.cs`, `SolicitudPermiso.cs`, `Enums.cs` (`UnidadMedidaPermiso`, `EstadoSolicitudPermiso`), `SaldoPermiso.cs`, `ISaldoPermisosServicio.cs`, `ITipoPermisoRepositorio.cs`, `ISolicitudPermisoRepositorio.cs`.
- `backend/src/Gente360.Dominio/Seguridad/IServicioAprobacionJerarquica.cs` — nuevo servicio compartido.
- `backend/src/Gente360.Infraestructura/Seguridad/ServicioAprobacionJerarquica.cs` — impl extraída de VacacionesEndpoints.
- `backend/src/Gente360.Infraestructura/Permisos/` — `TipoPermisoRepositorio.cs`, `SolicitudPermisoRepositorio.cs`, `SaldoPermisosServicio.cs`.
- `backend/src/Gente360.Infraestructura/Migraciones/*_Permisos.cs` + `Gente360DbContextModelSnapshot` regenerado; `ConfigurarPermisos(...)` en `Gente360DbContext.cs`.
- `backend/src/Gente360.Api/Endpoints/` — `PermisosConfigEndpoints.cs`, `PermisosEndpoints.cs`, `MisPermisosEndpoints.cs`. `Program.cs` registra DI + `MapPermisosConfig/MapPermisos/MapMisPermisos`.
- `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs` — refactor para delegar en `IServicioAprobacionJerarquica`.
- `backend/tests/...` — espejo de los tests de Vacaciones.
- `frontend/src/app/core/api/permisos.api.ts`; `frontend/src/app/features/permisos/{configuracion-permisos,mis-permisos,bandeja-permisos}.{ts,html,spec.ts}`; modificaciones a `expediente/expediente.ts(+html)`, `portal/portal.ts`, `app.routes.ts`, `shared/layout/shell.ts`.
- `docs/despliegue-inc5.md`.

---

### Task 1: Dominio de permisos

**Files:**
- Create: `backend/src/Gente360.Dominio/Permisos/{TipoPermiso,SolicitudPermiso,Enums,SaldoPermiso,ISaldoPermisosServicio,ITipoPermisoRepositorio,ISolicitudPermisoRepositorio}.cs`
- Test: `backend/tests/.../Permisos/CalculoCantidadTests.cs`

**Interfaces:**
- Produces: `TipoPermiso`, `SolicitudPermiso`, `UnidadMedidaPermiso { Dias, Horas }`, `EstadoSolicitudPermiso { Solicitada, Aprobada, Rechazada, Cancelada }`, `record SaldoPermiso(decimal? Tope, decimal Consumido, decimal? Disponible, UnidadMedidaPermiso Unidad, bool TieneTope)`, y las interfaces de repositorio/servicio con las firmas del diseño §6.4/§6.3.

- [ ] **Step 1:** Escribir el test `HorasEntre_devuelve_decimal_de_horas` para un helper puro `CalculoPermiso.HorasEntre(TimeOnly inicio, TimeOnly fin)`: `HorasEntre(08:00, 10:30) == 2.5m`, `HorasEntre(09:00, 09:00)`/`fin<inicio` → lanza/`<=0` según contrato (afirmar `ArgumentException` si `fin <= inicio`).
- [ ] **Step 2:** Correr el test → FALLA (no existe).
- [ ] **Step 3:** Definir las entidades, enums, el record `SaldoPermiso` y las interfaces (campos y firmas exactas del diseño §6.1–6.4). Implementar `CalculoPermiso.HorasEntre`. Sin acentos literales (`\u00XX`).
- [ ] **Step 4:** Correr el test → PASA. Compilar la solución.
- [ ] **Step 5:** Commit `feat(permisos): dominio de permisos y licencias`.

### Task 2: Extraer `IServicioAprobacionJerarquica` y refactorizar Vacaciones

**Files:**
- Create: `backend/src/Gente360.Dominio/Seguridad/IServicioAprobacionJerarquica.cs`, `backend/src/Gente360.Infraestructura/Seguridad/ServicioAprobacionJerarquica.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs` (delegar en el servicio), `Program.cs` (DI)
- Test: `backend/tests/.../Seguridad/ServicioAprobacionJerarquicaTests.cs` (+ los tests existentes de Vacaciones deben seguir verdes)

**Interfaces:**
- Produces: `IServicioAprobacionJerarquica.EsElegibleAsync(Usuario actor, long inst, Persona persona, string recursoCentral, CancellationToken ct) -> Task<bool>` y `UnidadesAprobablesAsync(Usuario actor, long inst, CancellationToken ct) -> Task<IReadOnlyCollection<long>>`.
- Consumes: `IAprobadorVacacionesRepositorio` (designaciones compartidas), el acceso al árbol de unidades (portar `ArbolUnidadesAsync` a una dependencia sin `HttpContext`, p. ej. `IUnidadRepositorio.ListarAsync(inst, ct)`), `IAutorizacion`, `IAlcancePoblacion`/`AlcanceHelper`, `IPersonaRepositorio`.

- [ ] **Step 1:** Escribir `ServicioAprobacionJerarquicaTests` con fakes/semillas: (a) **designado directo** aprueba su unidad; (b) **ancestro** aprueba unidad descendiente; (c) **dirección inversa** — un aprobador de una unidad descendiente NO es elegible para una persona de la unidad ancestra (`EsElegibleAsync == false`); (d) **respaldo central** elegible solo con permiso `("permisos","aprobar")` **y** población, no sin población; (e) `UnidadesAprobablesAsync` = designadas ∪ descendientes.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar `ServicioAprobacionJerarquica` moviendo la lógica de `EsElegibleAsync`/`UnidadesAprobablesAsync`/`ArbolUnidadesAsync` desde `VacacionesEndpoints`, sin `HttpContext` (recibe `Usuario` y resuelve dependencias por constructor). Registrar `AddScoped<IServicioAprobacionJerarquica, ServicioAprobacionJerarquica>()`.
- [ ] **Step 4:** Refactorizar `VacacionesEndpoints` (bandeja, aprobar, rechazar) para delegar en el servicio con `recursoCentral:"vacaciones"`; borrar los helpers privados ya migrados.
- [ ] **Step 5:** Correr el test nuevo **y toda la suite de Vacaciones** → todo PASA (regresión controlada).
- [ ] **Step 6:** Commit `refactor(aprobacion): extraer servicio jerarquico compartido y reusar en vacaciones`.

### Task 3: Migración, DbContext y repositorios de permisos

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Permisos/{TipoPermisoRepositorio,SolicitudPermisoRepositorio,SaldoPermisosServicio}.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (`DbSet`s + `ConfigurarPermisos`), nueva migración `*_Permisos` + snapshot
- Test: `backend/tests/.../Permisos/PermisosRepositorioTests.cs` (Testcontainers)

**Interfaces:**
- Consumes: Task 1 (entidades, interfaces).
- Produces: impl de `ITipoPermisoRepositorio`, `ISolicitudPermisoRepositorio`, `ISaldoPermisosServicio`.

- [ ] **Step 1:** Tests de integración (Testcontainers): (a) CRUD de tipo (desactivar no borra); (b) `ConsumoAnualAsync` suma Solicitada+Aprobada del año e ignora Rechazada/Cancelada y otros años; (c) `SolapaAsync` detecta traslape de fechas (tipo-días) y mismo día (tipo-horas) con Solicitada/Aprobada, excluyendo `excluirId`; (d) `BandejaAsync` filtra `Estado==Solicitada` y por unidades; (e) **aislamiento**: un `tipo_permiso`/`solicitud_permiso` de otra institución no es visible (RLS).
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Mapear en `ConfigurarPermisos` (claves, FKs compuestas, enums como string, snapshot). Crear la migración con `dotnet ef migrations add Permisos --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`; **editar el `Up()`** para añadir el loop RLS + GRANT sobre `tipo_permiso` y `solicitud_permiso` y la siembra de permisos (patrón Global Constraints); `Down()` revierte permisos y tablas. Implementar los tres repositorios; `SaldoPermisosServicio.CalcularAsync` = `Tope` del tipo − `ConsumoAnualAsync` (null→sin tope).
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Commit `feat(permisos): migracion, esquema RLS y repositorios`.

### Task 4: Endpoints de configuración de tipos

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PermisosConfigEndpoints.cs`; Modify `Program.cs` (`MapPermisosConfig` + DI)
- Test: `backend/tests/.../Permisos/PermisosConfigEndpointsTests.cs`

**Interfaces:** Consumes Task 1/3. Produces `GET/POST/PUT /permisos/config/tipos` gated `("permisos","configurar")`.

- [ ] **Step 1:** Tests: (a) crear tipo válido → 201; (b) **invariante** `AfectaAntiguedad=true` con `Horas` o `ConGoce=true` → **400**; (c) nombre/código duplicado por institución → 409; (d) `PUT` desactiva; (e) sin permiso → 403; (f) tipo de otra institución en `PUT` → 404.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar los endpoints con validación de la invariante y unicidad; DTOs exponen el enum como string. Registrar `MapPermisosConfig`.
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Verificar escapes `\u00XX` sobre el blob a commitear. Commit `feat(permisos): configuracion de tipos`.

### Task 5: Solicitud y saldo por RH + helper compartido

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/PermisosEndpoints.cs` (parte de RH + `internal static CrearSolicitudPermisoAsync`); Modify `Program.cs` (`MapPermisos` + DI)
- Test: `backend/tests/.../Permisos/PermisosSolicitudTests.cs`

**Interfaces:**
- Consumes: Task 1/3; `IFeriadoRepositorio`, `CalendarioHabil` (de Vacaciones), `AlcanceHelper`.
- Produces: `internal static CrearSolicitudPermisoAsync(...)` (firma del diseño §8.5); `GET /personas/{id}/permisos/saldos`, `GET /personas/{id}/permisos`, `POST /personas/{id}/permisos`, `POST /personas/{id}/permisos/{sid}/cancelar`.

- [ ] **Step 1:** Tests del helper vía el endpoint de RH: (a) tipo-días lun–vie → `Cantidad==5`, 201; (b) tipo-días con 0 hábiles (sáb-dom/feriado) → **400**; (c) tipo-horas 08:00–10:30 → `Cantidad==2.5`; (d) tipo-horas `HoraFin<=HoraInicio` → **400**; (e) `RequiereJustificacion` sin texto → **400**; (f) solape con otra vigente → **409**; (g) excede el tope → **409**; (h) tipo inactivo → **409**; (i) fuera de alcance de población → **404**; (j) `saldos` refleja el consumo.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar `CrearSolicitudPermisoAsync` (todas las validaciones, calcula/persiste `Cantidad` según `UnidadMedida`) y los endpoints de RH (gate `expediente.editar`/`personas.ver` + alcance). Cancelar por RH libera reserva (y periodo si lo hubiera — ver Task 6 para el efecto; aquí solo cambia estado si aún no hay periodo).
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Verificar escapes. Commit `feat(permisos): solicitud y saldo (RH) con helper compartido`.

### Task 6: Bandeja, resolución y efecto en antigüedad

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/PermisosEndpoints.cs` (bandeja + aprobar/rechazar)
- Test: `backend/tests/.../Permisos/PermisosResolucionTests.cs`

**Interfaces:**
- Consumes: Task 2 (`IServicioAprobacionJerarquica` con `recursoCentral:"permisos"`), Task 5, `IPeriodoNoComputableRepositorio` (+ posible `EliminarAsync` nuevo).
- Produces: `GET /permisos/bandeja`, `POST /permisos/{id}/aprobar`, `POST /permisos/{id}/rechazar`.

- [ ] **Step 1:** Tests: (a) aprobador designado ve su pendiente en la bandeja y aprueba → 200, estado `Aprobada`; (b) **SoD**: aprobar la propia → **409**; (c) rechazar sin motivo → **400**, con motivo → 200 y libera consumo; (d) **antigüedad**: aprobar un tipo-días sin goce con `AfectaAntiguedad` crea exactamente **un** `periodo_no_computable` (`Tipo="licencia_sin_goce"`, rango correcto) y lo liga; (e) **cancelar** esa solicitud elimina el periodo y libera el saldo; (f) un tipo con goce aprobado **no** crea periodo; (g) dirección de autoridad (aprobador descendiente no resuelve ancestra) → 403/404.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar la bandeja (servicio compartido + alcance central), `aprobar` (SoD, en transacción crea el `PeriodoNoComputable` si `AfectaAntiguedad` y guarda su id) y `rechazar`. Ampliar cancelar (Task 5) y rechazar para eliminar el periodo ligado y limpiar el id. Añadir `IPeriodoNoComputableRepositorio.EliminarAsync` si no existe.
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Verificar escapes. Commit `feat(permisos): bandeja, resolucion y efecto en antiguedad`.

### Task 7: Autoservicio `/me/permisos/*`

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/MisPermisosEndpoints.cs`; Modify `Program.cs` (`MapMisPermisos`)
- Test: `backend/tests/.../Permisos/MisPermisosTests.cs`

**Interfaces:** Consumes Task 5 (`CrearSolicitudPermisoAsync`). Produces `GET /me/permisos/saldos`, `GET /me/permisos`, `POST /me/permisos`, `POST /me/permisos/{id}/cancelar`.

- [ ] **Step 1:** Tests: (a) usuario ligado a persona solicita → 201 (reusa el helper); (b) usuario **no ligado** → **409**; (c) solo ve/cancela lo suyo (no la solicitud de otra persona → 404); (d) `saldos` propios.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar resolviendo la persona del `sub`; sin persona ligada → 409. Registrar `MapMisPermisos`.
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Commit `feat(permisos): autoservicio de permisos`.

### Task 8: Suite de no-fuga entre instituciones

**Files:** Test `backend/tests/.../Permisos/PermisosNoFugaTests.cs`

**Interfaces:** Consumes todos los endpoints de permisos.

- [ ] **Step 1:** Tests (dos instituciones sembradas): un actor de A no ve ni resuelve tipos, solicitudes, saldos ni bandeja de B por ninguno de los endpoints (`/permisos/config/tipos`, `/personas/{id}/permisos*`, `/permisos/bandeja`, `/permisos/{id}/*`, `/me/permisos*`) → 404/empty; ningún `id` de B es alcanzable con token de A.
- [ ] **Step 2:** Correr → FALLA donde haya hueco; si todo pasa, confirmar que las aserciones realmente ejercen cross-tenant (ids de B reales).
- [ ] **Step 3:** Cerrar cualquier hueco encontrado en los endpoints.
- [ ] **Step 4:** Correr → PASA.
- [ ] **Step 5:** Commit `test(permisos): suite de no-fuga entre instituciones`.

### Task 9: Frontend — API y Config. de permisos

**Files:**
- Create: `frontend/src/app/core/api/permisos.api.ts`, `frontend/src/app/features/permisos/configuracion-permisos.{ts,html,spec.ts}`
- Modify: `frontend/src/app/app.routes.ts`, `frontend/src/app/shared/layout/shell.ts` (menú `Config. permisos` gateado)

**Interfaces:** Consumes los endpoints de config (Task 4). Produces `PermisosApi`.

- [ ] **Step 1:** Spec Vitest: el formulario de tipo **deshabilita/oculta `AfectaAntiguedad`** salvo cuando `UnidadMedida=Dias` y `ConGoce=false`; listar/crear/editar/desactivar llaman al API correcto.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar `PermisosApi` y la pantalla master-detail de tipos (signals, OnPush, `[ngModel]`+`(ngModelChange)`, nunca `[(ngModel)]`); ruta con `permisoGuard('permisos.configurar')`; ítem de menú. Sin acentos literales en `.ts` (`\u00XX`); en `.html` entidades HTML OK.
- [ ] **Step 4:** Correr spec → PASA; `ng build` OK (CSS por componente < 8kB).
- [ ] **Step 5:** Verificar escapes en `.ts`. Commit `feat(permisos): frontend de configuracion`.

### Task 10: Frontend — Expediente, Mis permisos y Bandeja

**Files:**
- Create: `frontend/src/app/features/permisos/{mis-permisos,bandeja-permisos}.{ts,html,spec.ts}`
- Modify: `frontend/src/app/features/expediente/expediente.{ts,html}` (pestaña Permisos), `frontend/src/app/features/portal/portal.ts`, `app.routes.ts`, `shell.ts` (menú Permisos + Bandeja)

**Interfaces:** Consumes Tasks 5/6/7 (saldos, solicitudes, acciones, bandeja).

- [ ] **Step 1:** Specs: (a) **Mis permisos** — el formulario alterna campos días↔horas según el tipo elegido; botón Cancelar visible solo en estado `Solicitada`; aviso si el usuario no está ligado a persona; (b) **Bandeja** — lista pendientes y aprobar/rechazar (rechazar pide motivo) llaman al API; (c) **pestaña Permisos** del expediente muestra saldos por tipo y acciones.
- [ ] **Step 2:** Correr → FALLA.
- [ ] **Step 3:** Implementar las tres vistas (espejo de Mis vacaciones / Bandeja de vacaciones / pestaña Vacaciones), rutas con los guards correctos, ítems de menú. `MotivoForm` reutilizado para el rechazo. Verificar que el estado para "puede cancelar" sea `'Solicitada'` (no `'Pendiente'`).
- [ ] **Step 4:** Correr specs → PASA; `ng build` OK.
- [ ] **Step 5:** Verificar escapes. Commit `feat(permisos): frontend de expediente, autoservicio y bandeja`.

---

## Cierre (tras las 10 tareas)

- Revisión de rama completa en el modelo más capaz; una ola de fix; re-review.
- Merge fast-forward a `main` + push; aplicar la migración `*_Permisos` a la BD dev y reiniciar el backend; demo en vivo (crear tipo-días y tipo-horas, solicitar, bandeja, aprobar, ver saldo y el descuento de antigüedad de una licencia sin goce).
- `docs/despliegue-inc5.md` (runbook) y actualizar la memoria del proyecto.
