# Manual de Puestos Etapa 2 (Inc 30) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Activar en el Manual de Puestos las pestañas "Estructura organizacional" y "Puestos específicos" (RQ 08-05, 08-07, 08-10) como vista sobre plazas y nombramientos, con ausencia del titular, cobertura interina, pluses por puesto y manual específico.

**Architecture:** El puesto es la `plaza`; estado y titular se calculan desde `nombramiento` + una tabla nueva de ausencias. La exclusión de ocupación se parte en dos (ordinarios / sustituciones) con una columna derivada `es_sustitucion`. Pluses por puesto viven en el esquema `planilla`; el manual específico en `public`. No hay código de sincronización con acciones de personal.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql, PostgreSQL 17 con RLS, xUnit + Testcontainers, Angular 22 (standalone + signals), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-28-manual-puestos-etapa2-design.md` — la §12 manda sobre el resto cuando difieren.

## Global Constraints

- Multi-tenant por RLS nativa: toda tabla nueva lleva `institucion_id`, `ENABLE` + `FORCE ROW LEVEL SECURITY`, política `aislamiento_institucion` (`institucion_id = current_setting('app.institucion_id')::bigint`, mismo texto que las migraciones vecinas) y GRANT a `gente360_app`, todo dentro de la migración con `migrationBuilder.Sql`.
- Dos contextos. `Gente360DbContext` (`public`, migraciones en `Migraciones/`). `PlanillasDbContext` (`planilla`, migraciones en `Migraciones/Planillas/`): todo `dotnet ef` lleva `--context PlanillasDbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura`. Compilar antes de `dotnet ef`.
- Nombres de migración: `Inc30ManualEtapa2` (principal) e `Inc30PlusPuesto` (planillas). Columnas y tablas en snake_case como las vecinas.
- Strings de C# y de `.ts` (incluidos templates en backticks): sin tildes ni ñ literales, usar `\uXXXX`. Archivos `.html`: entidades HTML. Comentarios XML-doc y `.md` sí llevan tildes.
- Angular 22: `@if` / `@for`, signals, nunca `[(ngModel)]`.
- Bitácora con `IBitacoraServicio.Registrar(...)` después del commit (o el patrón del repositorio que se toca, si ya escribe `db.Bitacora` dentro de la transacción); el detalle lleva ids, nunca nombres de personas ni montos.
- Sin permisos nuevos. `manual-puestos.ver` lee; `manual-puestos.gestionar` asigna pluses y edita el manual específico; `plazas.gestionar` registra ausencias y reintegros. Endpoints bajo `/manual-puestos` sin gate de módulo (como los existentes).
- Pruebas backend: `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~<Clase>" -- xUnit.MaxParallelThreads=2`. Nunca dos suites a la vez en esta máquina. Patrón `class X(PostgresFixture pg) : IClassFixture<PostgresFixture>`.
- Pruebas frontend: `npx ng test --no-watch --isolate --include <spec>` desde `frontend/`.
- Commits sin tildes, terminados en `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`. No commitear `appsettings.Development*`, `*.bak*`, `*.broken*`.
- No agregar MFA. No tocar el flujo de aprobación del manual de la Etapa 1.

## Review Focus

1. Dato existente: tras la migración, todo nombramiento previo queda `es_sustitucion = false` y la exclusión de ordinarios se comporta idéntico a la anterior (T1 lo prueba con dos ordinarios traslapados).
2. El propietario ausente que recibe una acción sobre su misma plaza no debe ser tratado como sustituto ni perder su ausencia (T2).
3. Carrera entre reintegro y alta del sustituto: ambos bloquean la fila de la plaza (T2, prueba concurrente o, si el pool de la fixture lo serializa, verificación por lectura de código anotada en el reporte).
4. Pantalla de Plazas con ordinario + sustituto: `OcupantesEnAsync` no revienta y muestra al ordinario (T2).
5. Usuario con solo `manual-puestos.ver`: ve estructura y manual específico, no ve botones de cambio, y los `PUT`/`POST` le responden 403 (T3–T7).

---

### Task 1: Esquema principal y RLS

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/Nombramiento.cs` (propiedad `bool EsSustitucion`)
- Create: `backend/src/Gente360.Dominio/ManualPuestos/Etapa2.cs` (entidades y enums de abajo)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (o el archivo de configuración donde vive `Nombramiento`/`Plaza`; seguir el patrón existente)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Inc30ManualEtapa2.cs`
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/Etapa2EsquemaTests.cs`

**Interfaces — Produces:**

```csharp
namespace Gente360.Dominio.ManualPuestos;
public class AusenciaTitularPlaza { long Id; long InstitucionId; long PlazaId; long PersonaId;
    DateOnly Desde; DateOnly? Hasta; string Motivo; string? Observacion;
    long? RegistradaPor; DateTimeOffset FechaRegistro; long? CerradaPor; DateTimeOffset? FechaCierre; }
public class ManualPuestoEspecifico { long Id; long InstitucionId; long PlazaId; bool ColegioProfesional;
    bool Finalizado; long? FinalizadoPor; DateTimeOffset? FechaFinalizado; DateTimeOffset FechaActualizacion; }
public enum TipoRequisitoEspecifico { Academico, Experiencia, Capacitacion, Legal, Otro }
public class RequisitoPuestoEspecifico { long Id; long InstitucionId; long ManualPuestoEspecificoId;
    TipoRequisitoEspecifico Tipo; long? GradoAcademicoId; string Texto; int Orden; }
```

DbSets: `AusenciasTitularPlaza`, `ManualesPuestoEspecifico`, `RequisitosPuestoEspecifico`.

Esquema (SQL en la migración):
- `nombramiento.es_sustitucion boolean NOT NULL DEFAULT false`.
- `DROP CONSTRAINT ex_nombramiento_plaza_ocupacion` y recrearla igual pero `WHERE (plaza_id IS NOT NULL AND NOT es_sustitucion)`.
- Nueva `ex_nombramiento_plaza_sustitucion`: misma definición, `WHERE (plaza_id IS NOT NULL AND es_sustitucion)`.
- `ausencia_titular_plaza`: FK compuesta a `plaza (id, institucion_id)` y a `persona`; CHECK `hasta IS NULL OR hasta >= desde`; `motivo` 1..120; `observacion` ≤ 1000; índice único parcial `(institucion_id, plaza_id) WHERE hasta IS NULL`. GRANT SELECT, INSERT, UPDATE.
- `manual_puesto_especifico`: único `(institucion_id, plaza_id)`. GRANT SELECT, INSERT, UPDATE.
- `requisito_puesto_especifico`: FK al manual con `ON DELETE CASCADE`; `texto` ≤ 1000; CHECK `tipo = 'Academico' OR grado_academico_id IS NULL` (ajustar al modo en que el contexto persiste enums). GRANT SELECT, INSERT, UPDATE, DELETE.
- `Down` revierte todo y restaura la exclusión original.

- [ ] **Step 1: Pruebas que fallan** en `Etapa2EsquemaTests`:
  - `dos_ordinarios_traslapados_en_una_plaza_se_rechazan` → `PostgresException` con `ConstraintName == "ex_nombramiento_plaza_ocupacion"`.
  - `ordinario_y_sustituto_traslapados_se_aceptan`.
  - `dos_sustitutos_traslapados_se_rechazan` → `"ex_nombramiento_plaza_sustitucion"`.
  - `rls_aisla_lectura_en_las_tres_tablas_nuevas` y `rls_rechaza_escritura_cruzada` (SQLSTATE `42501`) para cada tabla.
  - `una_sola_ausencia_abierta_por_plaza` → violación de único.
- [ ] **Step 2:** correr `--filter "FullyQualifiedName~Etapa2EsquemaTests"`; esperado: no compila / falla.
- [ ] **Step 3:** entidades, configuración EF, `dotnet build`, `dotnet ef migrations add Inc30ManualEtapa2 --context Gente360DbContext --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura` (desde `backend/`), completar el SQL manual.
- [ ] **Step 4:** correr el filtro; esperado: todo verde.
- [ ] **Step 5:** commit `feat(manual-puestos): esquema de la Etapa 2 (ausencias, sustitucion, manual especifico)`.

### Task 2: Reglas de sustitución, ausencia y consumidores de ocupante

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/IAusenciaTitular.cs`
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/AusenciaTitular.cs` (+ registro DI donde se registran los repositorios vecinos)
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/ReglaSustitucion.cs`
- Modify: `backend/src/Gente360.Infraestructura/Expediente/NombramientoRepositorio.cs` (`CrearAsync`)
- Modify: `backend/src/Gente360.Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs` (`AplicarAsync`)
- Modify: enums `ResultadoNombramiento` y `ResultadoResolucionAccion` y sus mapeos a HTTP en los endpoints que los traducen
- Modify: `backend/src/Gente360.Infraestructura/Plazas/PlazaRepositorio.cs` (`OcupantesEnAsync`), `PlazaOcupante`/DTOs si hace falta
- Modify: `backend/src/Gente360.Infraestructura/Reclutamiento/SincronizadorReclutamiento.cs` (preferir ordinario)
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/SustitucionTests.cs`

**Interfaces — Consumes:** entidades de T1.

**Interfaces — Produces:**

```csharp
public enum ResultadoAusencia { Ok, PlazaInexistente, SinTitularEnPropiedad, YaHayAusenciaAbierta,
    FechaInvalida, AusenciaInexistente, AusenciaCerrada, SustitutoVigente }
public interface IAusenciaTitular {
    Task<(ResultadoAusencia, AusenciaTitularPlaza?)> RegistrarAsync(long inst, long? usuarioId, long plazaId,
        DateOnly desde, string motivo, string? observacion, CancellationToken ct = default);
    Task<ResultadoAusencia> EditarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        string motivo, string? observacion, CancellationToken ct = default);
    Task<ResultadoAusencia> ReintegrarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        DateOnly fecha, CancellationToken ct = default);
}
// ReglaSustitucion (interno a Infraestructura), llamado DENTRO de la transaccion del alta:
public enum VeredictoSustitucion { Ordinario, Sustitucion, CondicionNoInterina, SustitutoSinRespaldo }
static Task<VeredictoSustitucion> EvaluarAsync(Gente360DbContext db, long inst, long plazaId, long personaId,
    DateOnly desde, Condicion condicion, CancellationToken ct);
```

Reglas (spec §6.3, §6.4, §12.1–12.6):
- `EvaluarAsync` primero bloquea la plaza (`SELECT id FROM plaza WHERE id = {plazaId} AND institucion_id = {inst} FOR UPDATE`). Luego: si existe ordinario vigente en `desde` de **otra** persona y esa persona tiene ausencia activa en `desde` sobre la plaza → `Sustitucion` si `condicion == Interino`, si no `CondicionNoInterina`. Si no hay tal ordinario pero hay un sustituto vigente en `desde` (de otra persona) → `SustitutoSinRespaldo`. En otro caso `Ordinario`.
- Ausencia activa en fecha F: `desde <= F`, `hasta` nulo o `F <= hasta`, y la persona tiene ordinario vigente en F sobre esa plaza.
- `CrearAsync` y `AplicarAsync` llaman `EvaluarAsync` antes del `Add`, asignan `EsSustitucion`, y devuelven resultados nuevos: `ResultadoNombramiento.{SustitutoNoInterino, PlazaConSustituto, SustitutoTraslapado}` y `ResultadoResolucionAccion.{SustitutoNoInterinoAlAplicar, PlazaConSustitutoAlAplicar, SustitutoTraslapadoAlAplicar}`; todos se traducen a **409** con mensaje propio. `ex_nombramiento_plaza_sustitucion` mapea al `...Traslapado`. En `AplicarAsync` la evaluación va después de cerrar el vigente de la propia persona (así su propio nombramiento no cuenta) y el llamador revierte como hoy.
- `RegistrarAsync`: bloquea la plaza; exige ordinario vigente en `desde` con `Condicion.Propiedad` (`SinTitularEnPropiedad`); una sola abierta (`YaHayAusenciaAbierta`); `motivo` obligatorio.
- `ReintegrarAsync`: bloquea la plaza; `fecha >= desde` (`FechaInvalida`); si hay sustituto con `VigenciaHasta == null` o `> fecha` → `SustitutoVigente`; pone `hasta = fecha`.
- Bitácora: `plaza_ausencia_registrada`, `plaza_ausencia_editada`, `plaza_reintegro_registrado` (plazaId, ausenciaId, fechas).
- `OcupantesEnAsync`: agrupar por plaza; ocupante = ordinario si existe, si no el sustituto. Agregar a `PlazaOcupante` un campo opcional con el sustituto cuando coexisten. Plaza con propietario ausente sigue contando como ocupada (no cambiar `OcupadaEnAsync` ni `DotacionAsync`).
- `SincronizadorReclutamiento`: al elegir ocupante, preferir `!EsSustitucion`.

- [ ] **Step 1: Pruebas que fallan** en `SustitucionTests` (por repositorio real contra Postgres):
  - `sin_ausencia_la_plaza_ocupada_sigue_rechazando` (resultado `PlazaOcupada`).
  - `con_ausencia_un_interino_entra_como_sustitucion` (`EsSustitucion == true`).
  - `con_ausencia_un_no_interino_se_rechaza` (`SustitutoNoInterino`).
  - `segundo_sustituto_traslapado_se_rechaza` (`SustitutoTraslapado`).
  - `accion_sobre_el_propietario_ausente_en_su_misma_plaza_queda_ordinaria_y_la_ausencia_sigue_activa`.
  - `accion_de_personal_hacia_plaza_con_ausencia_aplica_como_sustitucion` (vía `AplicarAsync` por el camino público de aprobación).
  - `ordinario_nuevo_con_sustituto_sin_respaldo_se_rechaza` (propietario cesado, sustituto vigente → `PlazaConSustituto`).
  - `ausencia_solo_sobre_titular_en_propiedad`, `no_dos_ausencias_abiertas`.
  - `reintegro_con_sustituto_vigente_se_rechaza`, `reintegro_cierra_la_ausencia`.
  - `listado_de_plazas_con_ordinario_y_sustituto_no_falla_y_muestra_al_ordinario`.
  - `plaza_con_propietario_ausente_no_es_vacante_en_el_filtro`.
- [ ] **Step 2:** correr el filtro; esperado: falla.
- [ ] **Step 3:** implementar.
- [ ] **Step 4:** correr `SustitucionTests`, y además los filtros `Plazas`, `AccionesPersonal`, `Nombramiento` y `Reclutamiento` (uno tras otro); esperado: verdes.
- [ ] **Step 5:** commit `feat(manual-puestos): cobertura interina de plaza con titular ausente`.

### Task 3: API de estructura, titulares y ausencias

**Files:**
- Create: `backend/src/Gente360.Dominio/ManualPuestos/IEstructuraPuestos.cs`
- Create: `backend/src/Gente360.Infraestructura/ManualPuestos/EstructuraPuestos.cs` (+ DI)
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosEstructuraEndpoints.cs` (+ registro junto a los otros `MapManualPuestos*`)
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/EstructuraTests.cs`

**Interfaces — Produces:**

```csharp
public enum EstadoPuesto { VacanteEnPropiedad, VacanteInterina, Propiedad, Interino }
public record PersonaRef(long Id, string Nombre);
public record AusenciaVista(long Id, DateOnly Desde, DateOnly? Hasta, string Motivo, string? Observacion);
public record PuestoFila(long PlazaId, string Puesto, long? DependenciaId, string? Dependencia,
    long? UnidadId, string? Unidad, EstadoPuesto Estado, bool Congelada, PersonaRef? Titular,
    string? CondicionTitular, PersonaRef? PropietarioAusente, AusenciaVista? AusenciaActiva);
public record EstructuraClase(IReadOnlyList<PuestoFila> Puestos, int PlazasSinClase);
public record TitularHistorico(long NombramientoId, PersonaRef Persona, DateOnly Desde, DateOnly? Hasta,
    string? NumeroAccionPersonal, bool Sustitucion, string Condicion, long? SolicitudId,
    string? TipoMovimiento, string? Observacion);
public interface IEstructuraPuestos {
    Task<EstructuraClase?> PorClaseAsync(long inst, long claseId, DateOnly corte, CancellationToken ct = default); // null = clase inexistente
    Task<PuestoFila?> PuestoAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default);        // null = no existe o sin clase
    Task<IReadOnlyList<TitularHistorico>?> TitularesAsync(long inst, long plazaId, CancellationToken ct = default);
}
```

Reglas: tabla de estado del spec §6.2; `Puesto` = `"{Numero} {Nombre de la clase}"`; dependencia = unidad con id `Unidad.PadreId` de la unidad de la plaza; plazas `Eliminada` fuera; `PlazasSinClase` cuenta plazas no eliminadas con `ClaseDePuestoId == null`. `TitularesAsync` ordena por `VigenciaDesde` descendente; `SolicitudId`/`TipoMovimiento`/`Observacion` salen de la `SolicitudAccionPersonal` cuyo `NombramientoResultanteId` es ese nombramiento (el campo de observación/justificación que la entidad tenga; `null` si no hay).

Endpoints (JSON camelCase, enums como texto según la convención del proyecto):
- `GET /manual-puestos/clases/{claseId}/estructura?corte=yyyy-MM-dd` → `EstructuraClase` (permiso `manual-puestos.ver`; 404 si la clase no existe).
- `GET /manual-puestos/puestos/{plazaId}/titulares` → lista (`ver`; 404).
- `POST /manual-puestos/puestos/{plazaId}/ausencias` `{desde, motivo, observacion}` → 201 (`plazas.gestionar`).
- `PUT /manual-puestos/puestos/{plazaId}/ausencias/{id}` `{motivo, observacion}` → 204.
- `POST /manual-puestos/puestos/{plazaId}/ausencias/{id}/reintegro` `{fecha}` → 204.
- Mapeo `ResultadoAusencia`: inexistentes → 404; `FechaInvalida` y motivo vacío → 400; el resto → 409 con `mensaje`.

- [ ] **Step 1: Pruebas que fallan** en `EstructuraTests` (HTTP, patrón de los tests de ManualPuestos):
  - una por renglón de §6.2 (`plaza_sin_titular_es_vacante_en_propiedad`, `titular_en_propiedad`, `titular_interino_ordinario`, `confianza_y_plazo_fijo_se_muestran_interino`, `propietario_ausente_sin_sustituto_es_vacante_interina`, `con_sustituto_es_interino_y_muestra_propietario_ausente`).
  - las seis transiciones de §6.8 en un test secuencial `transiciones_por_acciones_de_personal`.
  - `corte_en_el_pasado_devuelve_el_estado_de_esa_fecha`.
  - `plazas_eliminadas_no_aparecen_y_congeladas_van_marcadas`, `cuenta_plazas_sin_clase`.
  - `titulares_lista_todos_los_nombramientos_con_su_accion`.
  - `otra_institucion_recibe_404`, `sin_permiso_ver_403`, `ausencia_sin_plazas_gestionar_403`, `con_solo_ver_no_puede_registrar_ausencia`.
- [ ] **Step 2–4:** rojo, implementar, verde.
- [ ] **Step 5:** commit `feat(manual-puestos): API de estructura organizacional e historial de titulares`.

### Task 4: Pluses por puesto (Resolución legal)

**Files:**
- Create: `backend/src/Gente360.Dominio/Planillas/PlusPuesto.cs` (junto a `PlusSalarial`; seguir su carpeta real)
- Modify: `PlanillasDbContext` (DbSet `PlusesPuesto` + configuración)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/Planillas/<ts>_Inc30PlusPuesto.cs`
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosResolucionesEndpoints.cs`
- Modify: `EstructuraPuestos` / `PuestoFila` para incluir `IReadOnlyList<PlusRef> Pluses` (`record PlusRef(long PlusId, string Codigo, string Nombre)`)
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/ResolucionesTests.cs`

**Interfaces — Produces:**

```csharp
public class PlusPuesto { long Id; long InstitucionId; long PlazaId; long PlusId;
    DateTimeOffset AsignadoEn; long? AsignadoPor; string ObservacionAsignacion;
    DateTimeOffset? RetiradoEn; long? RetiradoPor; string? ObservacionRetiro; }
```

Esquema `planilla.plus_puesto`: FK a `planilla.plus_salarial`; FK por SQL a `public.plaza (id, institucion_id)`; observaciones 1..1000; único parcial `(institucion_id, plaza_id, plus_id) WHERE retirado_en IS NULL`; RLS; GRANT SELECT, INSERT, UPDATE.

Endpoints:
- `GET /manual-puestos/puestos/{plazaId}/resoluciones` (`ver`) → `{vigentes:[{plusId,codigo,nombre,asignadoEn,observacion}], historial:[{plusId,codigo,nombre,accion:"asignado"|"retirado",fecha,usuarioId,observacion}], disponibles:[{plusId,codigo,nombre}]}` — `disponibles` = pluses activos no vigentes en el puesto; historial descendente por fecha. Nunca montos ni estructura del plus.
- `PUT /manual-puestos/puestos/{plazaId}/resoluciones` (`gestionar`) `{asignar:[{plusId,observacion}], quitar:[{plusId,observacion}]}` → 204. Una transacción con bloqueo de la plaza. 400: ambas listas vacías, observación vacía o > 1000, un plus en ambas listas, repetido. 404: plaza inexistente/sin clase. 409: plus inexistente o inactivo al asignar, ya vigente, o no vigente al quitar. Bitácora `puesto_plus_asignado` / `puesto_plus_retirado` por cada cambio (plazaId, plusId).

- [ ] **Step 1: Pruebas que fallan** en `ResolucionesTests`: `asignar_exige_observacion`, `asignar_plus_inactivo_409`, `asignar_dos_veces_409`, `quitar_deja_historial_y_permite_reasignar`, `varios_cambios_son_atomicos` (uno inválido → nada cambia), `estructura_incluye_pluses_vigentes`, `respuesta_no_trae_montos_ni_estructura`, `rls_lectura_y_escritura_cruzada_en_plus_puesto`, `otra_institucion_404`, `solo_ver_403_en_put`, `asignaciones_concurrentes_del_mismo_plus_dejan_una_sola_vigente`.
- [ ] **Step 2–4:** rojo; entidad + `dotnet build` + `dotnet ef migrations add Inc30PlusPuesto --context PlanillasDbContext ...` + SQL manual + endpoints; verde. Correr además el filtro `Planillas.PlusesTests`.
- [ ] **Step 5:** commit `feat(manual-puestos): resolucion legal - pluses por puesto con observaciones`.

### Task 5: Manual de puestos específico (API)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/ManualPuestosEspecificoEndpoints.cs`
- Create (si conviene separar): `backend/src/Gente360.Infraestructura/ManualPuestos/ManualEspecifico.cs`
- Test: `backend/tests/Gente360.Pruebas/ManualPuestos/ManualEspecificoTests.cs`

Endpoints:
- `GET /manual-puestos/puestos/{plazaId}/especifico` (`ver`) → `{puesto: PuestoFila, colegioProfesional, finalizado, requisitos:[{id,tipo,gradoAcademicoId,gradoAcademico,texto,orden}]}`. Sin fila guardada: `colegioProfesional=false`, `finalizado=false`, `requisitos=[]`.
- `PUT .../especifico` (`gestionar`) `{colegioProfesional, requisitos:[{id?,tipo,gradoAcademicoId?,texto}]}` → 204. El orden es el del arreglo, por tipo. Crea la fila del manual si no existe (upsert seguro ante concurrencia: bloqueo de la plaza). Diferencia por id: con `id` se actualiza, sin `id` se inserta, los ausentes se borran; un `id` que no pertenece a este manual → 400. Validaciones 400: `requisitos` ausente; texto vacío o > 1000 salvo en `Academico`, donde `texto` es el énfasis y puede ir vacío pero `gradoAcademicoId` es obligatorio y debe existir activo en el catálogo; `gradoAcademicoId` presente en otro tipo; más de 100 líneas por tipo. 409 si está finalizado.
- `POST .../especifico/finalizar` y `POST .../especifico/reabrir` (`gestionar`) → 204; 409 si ya está en ese estado. Finalizar sin fila la crea.
- Bitácora `manual_especifico_guardado`, `manual_especifico_finalizado`, `manual_especifico_reabierto` (plazaId).

- [ ] **Step 1: Pruebas que fallan**: `sin_guardar_devuelve_vacio_con_datos_del_puesto`, `guardar_crea_y_devuelve_en_orden`, `guardar_conserva_ids_de_lineas_existentes`, `linea_ausente_se_borra`, `id_ajeno_400`, `academico_exige_grado_valido`, `texto_vacio_400`, `finalizado_no_se_edita_409`, `reabrir_permite_editar`, `guardados_concurrentes_no_duplican_el_manual`, `rls_en_manual_y_requisitos`, `solo_ver_403`, `otra_institucion_404`.
- [ ] **Step 2–4:** rojo, implementar, verde.
- [ ] **Step 5:** commit `feat(manual-puestos): manual de puestos especifico por plaza`.

### Task 6: Frontend — pestaña Estructura organizacional

**Files:**
- Modify: `frontend/src/app/core/api/` — cliente del manual de puestos existente (agregar métodos y tipos de T3 y T4; si no hay cliente dedicado, crear `manual-puestos-etapa2.api.ts`)
- Modify: `frontend/src/app/features/manual-puestos/manual-puestos-contenedor.component.ts:55-61` (activar `organizacional`) y el template/ruteo de pestañas
- Create: `frontend/src/app/features/manual-puestos/estructura-organizacional.ts|html|scss|spec.ts`

Comportamiento:
- Tabla con las columnas del spec §6.1. Estado como chip (cuatro textos: "Vacante en propiedad", "Vacante interina", "Propiedad", "Interino") más marca "Congelada". Bajo el titular, texto secundario con condición real o "Propietario ausente: nombre".
- Aviso con `plazasSinClase` y enlace a `/plazas` cuando es > 0. Estado vacío cuando la clase no tiene plazas.
- Resolución legal: chips con código + nombre; botón "Editar" abre un panel para marcar pluses a asignar/quitar; al guardar pide una observación por cada cambio (modal) y envía un solo `PUT`. Ícono que abre el historial de resoluciones (modal).
- Historial de titulares (ícono de ojo): modal con la tabla de §6.6; "Ver" abre el detalle de la acción en pestaña nueva solo si hay `solicitudId` (usar la ruta real del detalle de acciones de personal).
- Ausencia: con `plazas.gestionar`, acción "Registrar ausencia" (solo si estado es Propiedad) y "Registrar reintegro" (si hay ausencia activa); muestran el mensaje del 409 tal cual.
- Con solo `manual-puestos.ver`: sin botones de cambio.
- Estilo: reutilizar las clases y tokens del resto de `features/manual-puestos`; CSS del componente bajo el tope del presupuesto.

- [ ] **Step 1: Specs que fallan** (`estructura-organizacional.spec.ts`): `muestra_los_cuatro_estados`, `muestra_propietario_ausente`, `aviso_de_plazas_sin_clase`, `guardar_pluses_pide_observacion_por_cambio_y_envia_un_put`, `historial_de_titulares_abre_y_lista`, `con_solo_ver_no_hay_acciones`, `registrar_ausencia_solo_en_propiedad_y_con_plazas_gestionar`, `error_409_se_muestra`.
- [ ] **Step 2–4:** rojo, implementar, verde; además el spec del contenedor si existe.
- [ ] **Step 5:** commit `feat(manual-puestos): pestana Estructura organizacional`.

### Task 7: Frontend — pestaña Puestos específicos

**Files:**
- Modify: contenedor (activar `especificos`), cliente API (métodos de T5)
- Create: `frontend/src/app/features/manual-puestos/puestos-especificos.ts|html|scss|spec.ts` (índice + detalle/edición; partir en dos componentes si el archivo crece)

Comportamiento: índice Puesto / Estado / Titular / marca "Finalizado" con acciones Ver detalle y Editar (Editar oculto si finalizado o sin `gestionar`). Detalle: bloque de datos del puesto en solo lectura (incluye pluses); cinco tablas de requisitos con agregar, quitar, subir/bajar y buscador por tabla; en Académicos, selector de grado (catálogo existente) + énfasis; check Colegio profesional; Guardar / Cancelar; validación de líneas vacías antes de enviar; Finalizar y Reabrir con confirmación. Ver detalle: todo deshabilitado.

- [ ] **Step 1: Specs que fallan**: `indice_lista_puestos_con_estado_y_titular`, `ver_detalle_es_solo_lectura`, `editar_agrega_quita_y_reordena`, `academico_exige_grado`, `no_guarda_con_lineas_vacias`, `finalizado_oculta_editar_y_permite_reabrir`, `con_solo_ver_no_hay_edicion`.
- [ ] **Step 2–4:** rojo, implementar, verde. Al final: suite completa de frontend (`npx ng test --no-watch --isolate`) y `npm run build`.
- [ ] **Step 5:** commit `feat(manual-puestos): pestana Puestos especificos`.

---

## Verificación final (controlador)

Suite backend completa con `-- xUnit.MaxParallelThreads=2`, suite frontend y `npm run build`, en el árbol final. Revisión de rama completa en el modelo más capaz.
