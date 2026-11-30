# Gente 360 — Incremento 5: Permisos y licencias (diseño)

**Fecha:** 2026-11-30
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan de implementación (`docs/superpowers/plans/2026-11-30-gente360-inc5-permisos-licencias.md`)

## 1. Intención y por qué

Dar a cada funcionario, jefatura y RH el ciclo completo de **permisos y licencias** sobre
el Core HR ya construido: solicitar, aprobar jerárquicamente y controlar cuotas, con el
mismo rigor y la misma estética que el módulo de Vacaciones (Inc 4). Es el vecino directo
de Vacaciones y reutiliza su maquinaria; cierra, además, la pieza que ya estaba "esperando"
en el cálculo de antigüedad (hoy el descuento por licencia sin goce existe pero no hay
flujo que lo alimente).

## 2. Objetivos

- **Tipos parametrizables por institución:** el administrador (RH) define cada tipo de
  permiso/licencia con sus reglas (con/sin goce, unidad de medida, tope anual, si afecta
  antigüedad, si exige justificación, cómo cuenta los días). Cada institución modela su
  propio reglamento, igual que los programas de Vacaciones.
- **Dos unidades de medida:** tipos por **días** (rango de fechas, conteo en días hábiles
  sin feriados) y tipos por **horas** (una fecha + hora inicio/fin), para permisos cortos
  (cita médica, diligencia).
- **Topes con saldo:** cada tipo puede tener un tope anual; el sistema lleva el saldo por
  (persona, tipo, año) y bloquea al excederlo. Tipos sin tope quedan ilimitados.
- **Aprobación jerárquica reutilizada:** mismos aprobadores por unidad + escalado por el
  organigrama (ancestras) + respaldo central con permiso, separación de deberes y bandeja
  — extrayendo el motor de Vacaciones a un servicio compartido.
- **Autoservicio + gestión por RH:** el funcionario solicita y cancela lo suyo en Mi
  portal; RH/jefatura gestiona por el funcionario desde el expediente. Validación común
  compartida.
- **Integración con antigüedad:** al aprobar una licencia **sin goce por días**, se
  materializa el periodo no computable para que el cálculo de antigüedad lo descuente.

## 3. No-objetivos (explícitos)

- **Adjuntar un archivo a una solicitud concreta.** Hoy `Documento` se liga solo a la
  persona y no existe mecanismo polimórfico `EntidadTipo/EntidadId` (los atestados mismos
  solo guardan una referencia textual). Añadirlo toca la entidad compartida `Documento` y
  es útil transversalmente (atestados también). En este incremento el requisito de respaldo
  se cumple con **justificación en texto** (campo obligatorio cuando el tipo lo exige); el
  archivo se sube, si hace falta, al expediente de la persona por el flujo documental ya
  existente. *Adjunto por-solicitud queda como follow-up acotado (ver §10).*
- **Control de solape entre módulos** (un permiso que se traslape con vacaciones
  aprobadas): se valida el solape **dentro** de permisos, no contra Vacaciones, igual que
  Vacaciones no valida contra permisos. Limitación conocida y documentada.
- **Efecto en planilla:** no hay módulo de planilla aún; `ConGoce` se registra como dato.
- **Permisos por horas y antigüedad:** un permiso por horas no afecta antigüedad (fracción
  de día; coincide con la realidad). Solo los tipos **por días sin goce** la descuentan.
- Reportes/IA/federación: fuera de alcance (incrementos posteriores).

## 4. Restricciones (heredadas del proyecto)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL; Angular 22 standalone + signals
  (zoneless, OnPush). Pruebas xUnit + Testcontainers (backend) y Vitest (frontend).
- **Multiinstitución:** toda tabla nueva lleva `institucion_id`, FKs compuestas
  `(x, institucion_id)`, RLS nativa (`CREATE POLICY aislamiento_institucion`) + GRANT a
  `gente360_app`, en el mismo patrón de la migración `20261130045010_Vacaciones`.
- **Autorización:** `IAutorizacion.Puede(usuario, recurso, accion)` (con bypass admin);
  alcance de población con `AlcanceHelper` (403 por permiso, **404 fuera de alcance**, falla
  cerrada).
- Migraciones EF (no EnsureCreated). Permisos sembrados con `INSERT ... ON CONFLICT DO
  NOTHING`.
- Encoding: en `.ts`/`.cs` nunca acentos literales (usar `\u00XX`); en `.md`/`.json` sí.
  Verificar los escapes sobre el **blob commiteado**.

## 5. Enfoques considerados

### 5.1 Reutilización del motor de aprobación (elegido: extraer servicio compartido)

- **(A) Extraer `ServicioAprobacionJerarquica` inyectable** — mover `EsElegibleAsync`,
  `UnidadesAprobablesAsync` y `ArbolUnidadesAsync` fuera de `VacacionesEndpoints` a un
  servicio sin dependencia de `HttpContext`, parametrizado por (1) el proveedor de
  designaciones aprobador↔unidad y (2) el permiso central (`recurso/accion`). Vacaciones y
  Permisos lo consumen igual. **Elegido:** es DRY, mantiene una sola implementación de la
  regla de autoridad (crítica y sutil), y deja a Vacaciones mejor que antes. Costo: refactor
  de Inc 4 con re-verificación de sus pruebas (regresión controlada).
- (B) Duplicar la lógica para permisos — descartado: duplica la regla de seguridad más
  delicada del sistema; dos copias divergen.

### 5.2 Designaciones de aprobador (elegido: reutilizar las de Vacaciones)

- **(A) Reutilizar la tabla `aprobador_vacaciones`** como designación compartida: quien
  aprueba vacaciones de una unidad aprueba también sus permisos. **Elegido:** refleja la
  realidad (la jefatura es la misma), evita duplicar configuración, y la designación ya se
  administra en la pantalla de Config. de vacaciones. El nombre de la tabla queda como leve
  "misnomer" documentado; renombrarla a un concepto neutro (`aprobador_unidad`) es un
  follow-up opcional.
- (B) Tabla paralela `aprobador_permisos` — descartado: duplica config sin beneficio real
  pedido por el negocio.

> El **permiso central** sí es propio de cada módulo: `permisos.aprobar` (respaldo central
> de RH), distinto de `vacaciones.aprobar`.

### 5.3 Modelo de días vs horas (elegido: unidad por tipo, sin conversión cruzada)

- **(A) Cada tipo declara `UnidadMedida ∈ {Dias, Horas}`**; el tope y el saldo se llevan en
  esa unidad, sin conversión jornada↔días. Una solicitud de un tipo-días usa rango de
  fechas (conteo en días hábiles); una de tipo-horas usa una fecha + hora inicio/fin.
  **Elegido:** simple, sin suposiciones de jornada, cada tipo cerrado en su unidad.
- (B) Todo en horas con una jornada estándar configurable — descartado: introduce un
  parámetro de jornada y conversiones frágiles no pedidas.

## 6. Modelo de dominio

Namespace `Gente360.Dominio.Permisos`. Cuatro tablas nuevas (todas por institución, RLS +
GRANT); **reutiliza** `feriado` (de Vacaciones), `aprobador_vacaciones`, `periodo_no_computable`.

### 6.1 `TipoPermiso` (tabla `tipo_permiso`)
Catálogo parametrizable por institución.
- `long Id`, `long InstitucionId`
- `string Nombre` (único por institución, activo)
- `string Codigo` (corto, único por institución; para referencia estable)
- `bool ConGoce` — con/sin goce de salario
- `UnidadMedidaPermiso UnidadMedida` — enum `{ Dias, Horas }`
- `bool AfectaAntiguedad` — si al aprobar genera periodo no computable. **Invariante:** solo
  puede ser `true` cuando `UnidadMedida == Dias` **y** `ConGoce == false` (validado al
  crear/editar; 400 si no).
- `decimal? TopeAnual` — null = ilimitado; en días (tipo-días) u horas (tipo-horas)
- `bool RequiereJustificacion` — exige texto de justificación en la solicitud
- `bool Activo` — desactivar impide nuevas solicitudes/listado; no borra el historial

### 6.2 `SolicitudPermiso` (tabla `solicitud_permiso`)
- `long Id`, `long InstitucionId`, `long PersonaId`
- `long TipoPermisoId` (FK compuesta a `tipo_permiso(id, institucion_id)`)
- **Tipo-días:** `DateOnly FechaDesde`, `DateOnly FechaHasta` (inclusivos)
- **Tipo-horas:** `DateOnly Fecha`, `TimeOnly HoraInicio`, `TimeOnly HoraFin`
  *(se usan los campos según la `UnidadMedida` del tipo; los no aplicables quedan null)*
- `decimal Cantidad` — calculada y persistida al crear: días hábiles (tipo-días) u horas
  decimales `HoraFin−HoraInicio` (tipo-horas). Es la cantidad que reserva/consume.
- `string? Justificacion`
- `EstadoSolicitudPermiso Estado` — enum `{ Solicitada, Aprobada, Rechazada, Cancelada }`
- `long SolicitadoPor`, `DateTimeOffset FechaCreacion`
- `long? ResueltoPor`, `DateTimeOffset? FechaResolucion`, `string? MotivoResolucion`
- `long? PeriodoNoComputableId` — si la aprobación generó un periodo (para revertirlo al
  cancelar; ver §8.4)

### 6.3 Reservado/consumo y saldo
- `ISaldoPermisosServicio.CalcularAsync(long inst, long personaId, long tipoPermisoId, int anio, ct) -> SaldoPermiso`
- `record SaldoPermiso(decimal? Tope, decimal Consumido, decimal? Disponible, UnidadMedidaPermiso Unidad, bool TieneTope)`
  - `Consumido` = Σ `Cantidad` de solicitudes **Solicitada + Aprobada** de ese tipo cuyo
    periodo cae en el año calendario `anio`.
  - `Disponible = Tope − Consumido` (null si sin tope).
  - El año de una solicitud tipo-días se determina por `FechaDesde`; tipo-horas por `Fecha`.
    (Ruling: una solicitud se imputa íntegra al año de su fecha de inicio; no se parte entre
    años. Ver §10.)

### 6.4 Repositorios (interfaces en Dominio, impl en Infraestructura)
- `ITipoPermisoRepositorio`: `ListarAsync(inst, soloActivos, ct)`, `ObtenerAsync(inst, id, ct)`,
  `CrearAsync`, `ActualizarAsync` (no se borra; se desactiva).
- `ISolicitudPermisoRepositorio`: `CrearAsync`, `ObtenerAsync(inst, id, ct)`,
  `ListarDePersonaAsync(inst, personaId, ct)`, `ActualizarAsync`,
  `SolapaAsync(inst, personaId, rango/fecha, excluirId?, ct)` (solape con Solicitada+Aprobada),
  `ConsumoAnualAsync(inst, personaId, tipoId, anio, ct)` para el saldo,
  `BandejaAsync(inst, unidadesDesignadas, alcanceCentral, pagina, tamano, ct)` (join a persona,
  solo `Estado == Solicitada`), espejo del de Vacaciones.

## 7. Servicio de aprobación compartido (refactor de Inc 4)

Nuevo `Gente360.Dominio.Seguridad.IServicioAprobacionJerarquica` (impl en Infraestructura),
inyectable (scoped), **sin `HttpContext`**:

```csharp
public interface IServicioAprobacionJerarquica
{
    // Elegibilidad para resolver la solicitud de una persona concreta.
    Task<bool> EsElegibleAsync(Usuario actor, long inst, Persona persona,
        string recursoCentral, CancellationToken ct);
    // Unidades cuyas solicitudes el actor puede ver en su bandeja (designadas ∪ descendientes).
    Task<IReadOnlyCollection<long>> UnidadesAprobablesAsync(Usuario actor, long inst, CancellationToken ct);
}
```

- Depende de `IAprobadorVacacionesRepositorio` (designaciones compartidas), del repositorio
  de unidades (para armar el árbol, hoy `ArbolUnidadesAsync`), de `IAutorizacion` y de
  `AlcanceHelper`/`IAlcancePoblacion`. El permiso central entra como parámetro
  (`"vacaciones"` o `"permisos"`, acción `"aprobar"`).
- **`VacacionesEndpoints` se refactoriza** para delegar en este servicio (sus pruebas de
  aprobación/bandeja deben seguir verdes — regresión controlada). `PermisosEndpoints` lo
  consume con `recursoCentral: "permisos"`.
- Reglas idénticas a Inc 4: vía designado jerárquico (unidad o ancestra, **sin** gate de
  población) **o** respaldo central (permiso + población); bandeja = designadas ∪
  descendientes + alcance central si tiene el permiso; separación de deberes al aprobar.

## 8. API (endpoints)

Patrón `MapPermisosConfig()`, `MapPermisos()`, `MapMisPermisos()` registrados en
`Program.cs`. Recurso de autorización `"permisos"`.

### 8.1 Configuración — `permisos.configurar`
- `GET /permisos/config/tipos` · `POST /permisos/config/tipos` · `PUT /permisos/config/tipos/{id}`
  (crear/editar valida la invariante `AfectaAntiguedad ⇒ Dias ∧ sin goce`, nombre/código
  únicos, tope ≥ 0).
- (Los **aprobadores por unidad** se siguen administrando en la pantalla de Config. de
  vacaciones, bajo `vacaciones.configurar`; son compartidos.)

### 8.2 Saldo y solicitud por RH — `expediente.editar`/`personas.ver` + alcance
- `GET /personas/{id}/permisos/saldos?anio=` → lista por tipo activo con su saldo.
- `GET /personas/{id}/permisos` → solicitudes de la persona.
- `POST /personas/{id}/permisos` → crea (helper compartido, ver §8.5).
- `POST /personas/{id}/permisos/{sid}/cancelar` (gestión por RH).

### 8.3 Bandeja y resolución — autoridad jerárquica
- `GET /permisos/bandeja` → pendientes que el actor puede aprobar (servicio compartido).
- `POST /permisos/{id}/aprobar` (SoD: no la propia → 409) · `POST /permisos/{id}/rechazar`
  (motivo obligatorio → 400) — `ActorVerificador` + `IServicioAprobacionJerarquica`.

### 8.4 Efecto de la resolución
- **Aprobar** un tipo con `AfectaAntiguedad`: inserta una fila `PeriodoNoComputable`
  (`Tipo="licencia_sin_goce"`, `Desde=FechaDesde`, `Hasta=FechaHasta`, persona/institución)
  **en la misma transacción** y guarda su id en `SolicitudPermiso.PeriodoNoComputableId`.
- **Cancelar/rechazar** una solicitud que tenía periodo: **elimina** ese
  `PeriodoNoComputable` y limpia el id (libera el descuento). Cancelar/rechazar siempre
  libera la reserva de saldo (deja de contar en Consumido).
- Nota de concurrencia (aceptada, igual que Inc 3/4): validar-estado-y-guardar no es
  atómico; dos resoluciones simultáneas de la misma solicitud → gana la última.

### 8.5 Autoservicio — `/me/permisos/*`
- `GET /me/permisos/saldos?anio=`, `GET /me/permisos`, `POST /me/permisos`,
  `POST /me/permisos/{id}/cancelar`. Resuelve la persona del `sub`; 409 si el usuario no
  está ligado a una persona. Comparte el helper de creación con los endpoints de RH:

```csharp
internal static Task<(SolicitudPermiso? Solicitud, IResult? Error)> CrearSolicitudPermisoAsync(
    long inst, long personaId, long solicitadoPor, SolicitudPermisoAlta a,
    ITipoPermisoRepositorio tipos, ISolicitudPermisoRepositorio solicitudes,
    ISaldoPermisosServicio saldos, IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct);
```
Valida: tipo existe y activo; según `UnidadMedida` los campos correctos y su coherencia
(tipo-días: `FechaHasta ≥ FechaDesde`, días hábiles > 0 → si no 400; tipo-horas:
`HoraFin > HoraInicio` → si no 400); justificación presente si `RequiereJustificacion`
(400); sin solape con otra Solicitada/Aprobada de la persona (409); dentro del saldo si el
tipo tiene tope (409). Calcula y persiste `Cantidad`.

## 9. Frontend (Angular 22)

Espejo del módulo de Vacaciones, misma estética:
- `core/api/permisos.api.ts`.
- **Config. de permisos** (`permisoGuard('permisos.configurar')`): tipos master-detail con
  sus banderas (con goce, unidad de medida, afecta antigüedad, tope, requiere
  justificación); la UI deshabilita `AfectaAntiguedad` salvo tipo-días sin goce.
- **Pestaña Permisos** en el Expediente 360: saldos por tipo (año), solicitudes, acciones
  (crear/cancelar; aprobar/rechazar si el usuario puede).
- **Mi portal → Mis permisos** (`/mis-permisos`): saldos, solicitar (el formulario cambia
  días↔horas según el tipo elegido), cancelar; aviso si el usuario no está ligado a persona.
- **Bandeja de permisos** (`/permisos/bandeja`, `permisoGuard('permisos.aprobar')` + la UI
  también la muestra a aprobadores designados): pendientes con nombre/unidad, aprobar/rechazar.
- Ítem de menú **Permisos** (gateado) y **Config. permisos** (gateado por `permisos.configurar`).

## 10. Rulings y decisiones a confirmar

Decisiones tomadas (parámetros derivados; sin pérdida de datos si cambian):
1. **Saldo por año calendario**, imputando la solicitud íntegra al año de su fecha de inicio
   (no se parte una solicitud a caballo de dos años). Reserva = Solicitada + Aprobada.
2. **Solo tipo-días sin goce afecta antigüedad** (materializa `periodo_no_computable`); horas
   no. `AfectaAntiguedad` es bandera del tipo con esa invariante.
3. **Designaciones de aprobador compartidas** con Vacaciones (tabla `aprobador_vacaciones`);
   permiso central propio `permisos.aprobar`.
4. **Adjuntos por-solicitud diferidos** (no-objetivo §3); el respaldo se cumple con
   justificación en texto. Follow-up acotado si el IFAM lo requiere: columnas opcionales
   `EntidadTipo/EntidadId` en `Documento` + variante del endpoint de carga, reutilizable por
   atestados.
5. **Solape solo intra-permisos** (no contra Vacaciones); limitación conocida.

## 11. Despliegue

- **Una migración** `*_Permisos` con 2 tablas (`tipo_permiso`, `solicitud_permiso`) + RLS +
  GRANT + siembra de permisos `('permisos','configurar'), ('permisos','aprobar')`.
- Otorgar `permisos.configurar` al rol de RH y `permisos.aprobar` al respaldo central (que
  necesita población). Los aprobadores designados por unidad ya existen (compartidos).
- Runbook `docs/despliegue-inc5.md`. Sin datos demo fuera de Development (posible extensión
  del Sembrador con un par de tipos, como follow-up).
