# Incremento 4 — Vacaciones · Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gestionar vacaciones de funcionarios: saldo parametrizable (programas con tramos por antigüedad), solicitudes en días hábiles (sin feriados) y un flujo de aprobación jerárquico y parametrizable por unidad, con autoservicio del funcionario.

**Architecture:** Entidades nuevas bajo `Gente360.Dominio.Vacaciones`, una sola migración EF (tablas + RLS/GRANT + columna `persona.programa_vacaciones_id` + siembra de permisos). Motor de cálculo PURO (días hábiles + devengo) con pruebas unitarias; repos e endpoints que espejan los patrones de Catálogos y Atestados (aislamiento por institución + alcance por población + bitácora). Aprobación jerárquica resuelta en el endpoint con el organigrama (`Unidad.Padre`/`Hijos`). Autoservicio por endpoints `/me/vacaciones/*` que resuelven la persona ligada desde el `sub` del token. Frontend Angular 22 standalone + signals espejando Catálogos (CRUD), Expediente (pestañas + panel) y Bandeja/motivo-form.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql + PostgreSQL 16 (migraciones, NO EnsureCreated), RLS con rol `gente360_app`, xUnit + Testcontainers; Angular 22 (zoneless, OnPush, signals), Vitest.

**Spec:** `docs/superpowers/specs/2026-11-30-gente360-inc4-vacaciones-design.md`

## Global Constraints

- **Sin acentos/ñ literales en C# ni en `.ts`/plantillas backtick de Angular**: usar escapes `\u00XX` (`ó`=ó, `ñ`=ñ, `á`=á, `é`=é, `í`=í, `ú`=ú, `ü`=ü, `Ó`=Ó). En `.md`/`.json` y en plantillas `.html` de Angular sí van acentos reales (consistente con los archivos existentes). **Trampa conocida del editor:** al escribir `\u00XX` puede caerse la barra invertida y quedar `v00e1lido`. Verificar en el BLOB commiteado (`git show <commit>:<ruta>`): ASCII limpio (`LC_ALL=C grep -nP "[^\x00-\x7f]"`, ignorando el BOM de archivos EF) **y** balance de conteo (`grep -oE "00(e1|e9|ed|f3|fa|f1|fc|d3)" <f>|wc -l` == `grep -oE '\u00(e1|e9|ed|f3|fa|f1|fc|d3)' <f>|wc -l`).
- **Multi-institución:** toda tabla nueva lleva `institucion_id`; el PRINCIPAL declara `HasAlternateKey(x=>new{x.Id,x.InstitucionId})`; el DEPENDIENTE usa FK compuesta `HasForeignKey(new{FkId,InstitucionId}).HasPrincipalKey(new{Id,InstitucionId}).OnDelete(Restrict)` + la FK simple a `institucion(id)`. Todas con RLS `ENABLE ROW LEVEL SECURITY` + política `aislamiento_institucion` (USING `institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true),'')::bigint`) + `GRANT SELECT,INSERT,UPDATE,DELETE ON <tabla> TO gente360_app`.
- **Aislamiento SIEMPRE por `InstitucionId` explícito** además de RLS; **alcance por población** (`AlcanceHelper`/`IAlcancePoblacion`) donde aplique, que **falla cerrado** (sin alcance → 404/bandeja vacía).
- **Permisos nuevos sembrados por migración** con `INSERT ... ON CONFLICT (recurso,accion) DO NOTHING` (el rol app no inserta en `permiso`): `vacaciones.aprobar`, `vacaciones.configurar`. El `Down()` limpia `rol_permiso` y luego `permiso`.
- **Nunca borrado en duro** de programas/solicitudes: desactivar (programas/feriados) o estado terminal (solicitudes). Bitácora en toda escritura con efecto (`vacaciones_solicitud_alta`, `_aprobada`, `_rechazada`, `_cancelada`, `programa_vacaciones_*`, etc.).
- **Separación de deberes:** nadie aprueba/rechaza su propia solicitud (409).
- **Contar días hábiles** = lunes-viernes excluyendo feriados activos de la institución; ambos extremos inclusive.

## Review Focus

- **Devengo con 0 tramos o sin programa asignado** → saldo 0 y no se puede solicitar (no excepción). Cubierto en Task 2 (unit) y Task 5/6 (409 al solicitar sin programa).
- **Solicitud que cae enteramente en fin de semana/feriados** → `DiasHabiles == 0` ⇒ rechazar con 400 (no tiene sentido una solicitud de 0 días). Cubierto en Task 6.
- **Aprobador jerárquico cruzando instituciones** → un aprobador designado en la institución A nunca ve ni aprueba solicitudes de B (RLS + filtro explícito). Cubierto en Task 6 (prueba de aislamiento).
- **Solape de fechas** entre una solicitud nueva y otra `Solicitada`/`Aprobada` de la misma persona → 409. Cubierto en Task 5 (repo) y Task 6 (endpoint).
- **Reserva liberada al cancelar/rechazar** → el saldo disponible vuelve a subir (solo `Solicitada`+`Aprobada` reservan). Cubierto en Task 5 (servicio de saldo) y Task 6/7 (flujo).

---

## Estructura de archivos

**Backend — dominio** (`backend/src/Gente360.Dominio/Vacaciones/`):
- `ProgramaVacaciones.cs`, `TramoVacaciones.cs`, `Feriado.cs`, `AprobadorVacaciones.cs`, `SolicitudVacaciones.cs`, `EstadoSolicitud.cs`.
- `CalendarioHabil.cs` (días hábiles), `CalculadoraDevengo.cs` (devengo), `SaldoVacaciones.cs` (record), `ISaldoVacacionesServicio.cs`.
- Interfaces repo: `IProgramaVacacionesRepositorio.cs`, `IFeriadoRepositorio.cs`, `IAprobadorVacacionesRepositorio.cs`, `ISolicitudVacacionesRepositorio.cs`.
- Modificar `Gente360.Dominio/Expediente/Persona.cs` (+`ProgramaVacacionesId`), `Gente360.Dominio/Catalogos/Unidad.cs` (+`Ancestros()`).

**Backend — infraestructura** (`backend/src/Gente360.Infraestructura/`):
- `Vacaciones/{ProgramaVacacionesRepositorio,FeriadoRepositorio,AprobadorVacacionesRepositorio,SolicitudVacacionesRepositorio,SaldoVacacionesServicio}.cs`.
- Modificar `Persistencia/Gente360DbContext.cs` (DbSets + `ConfigurarVacaciones`).
- `Migraciones/<timestamp>_Vacaciones.cs` (generada por EF).
- Modificar `Semilla/Sembrador.cs` (datos demo: un programa + feriados CR + un aprobador — solo Development).

**Backend — API** (`backend/src/Gente360.Api/Endpoints/`):
- `VacacionesConfigEndpoints.cs` (configurar), `VacacionesEndpoints.cs` (solicitudes RH/jefatura + saldo + bandeja), `MisVacacionesEndpoints.cs` (`/me/vacaciones/*`).
- Modificar `Program.cs` (DI de repos/servicio + `app.MapVacacionesConfig()/MapVacaciones()/MapMisVacaciones()`).

**Frontend** (`frontend/src/app/`):
- `core/api/vacaciones.api.ts` (cliente config + solicitudes + saldo).
- `features/vacaciones/` : `configuracion-vacaciones.ts` (programas+tramos+feriados+aprobadores), `bandeja-vacaciones.ts`, `mis-vacaciones.ts`.
- Modificar `features/expediente/expediente.ts` (+pestaña 'vacaciones' con saldo/solicitudes + asignar programa), `features/portal/portal.ts` (+Mis vacaciones), `app.routes.ts` (rutas), `core/shell/shell.ts` (flip `pronto`).

---

## Task 1: Dominio + esquema + migración

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/{ProgramaVacaciones,TramoVacaciones,Feriado,AprobadorVacaciones,SolicitudVacaciones,EstadoSolicitud}.cs`
- Modify: `backend/src/Gente360.Dominio/Expediente/Persona.cs` (+ `long? ProgramaVacacionesId`)
- Modify: `backend/src/Gente360.Dominio/Catalogos/Unidad.cs` (+ `Ancestros()`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (DbSets + `ConfigurarVacaciones(modelBuilder)` llamado junto a `ConfigurarCatalogos`/`ConfigurarExpediente`)
- Create (EF genera): `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_Vacaciones.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/UnidadAncestrosTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/VacacionesEsquemaTests.cs`

**Interfaces:**
- Consumes: `Unidad` (campos `Id,InstitucionId,PadreId,Padre,Hijos`), convención alternate-key/FK compuesta del DbContext.
- Produces (firmas que las tareas siguientes consumen):
  - `ProgramaVacaciones { long Id; long InstitucionId; string Nombre; bool Activo; List<TramoVacaciones> Tramos; }`
  - `TramoVacaciones { long Id; long ProgramaId; long InstitucionId; int DesdeMeses; decimal DiasHabilesPorAnio; }`
  - `Feriado { long Id; long InstitucionId; DateOnly Fecha; string Nombre; bool Activo; }`
  - `AprobadorVacaciones { long Id; long InstitucionId; long UnidadId; long PersonaId; }`
  - `SolicitudVacaciones { long Id; long InstitucionId; long PersonaId; DateOnly FechaDesde; DateOnly FechaHasta; int DiasHabiles; EstadoSolicitud Estado; string? Observacion; long SolicitadoPor; long? AprobadoPor; DateTimeOffset? FechaResolucion; DateTimeOffset FechaCreacion; }`
  - `enum EstadoSolicitud { Solicitada, Aprobada, Rechazada, Cancelada }`
  - `Persona.ProgramaVacacionesId` (`long?`)
  - `Unidad.Ancestros() → IReadOnlyList<Unidad>` (sube por `Padre`, excluye self, tolerante a ciclos como `Descendientes()`)
  - Tablas: `programa_vacaciones`, `tramo_vacaciones`, `feriado`, `aprobador_vacaciones`, `solicitud_vacaciones` (snake_case); columna `persona.programa_vacaciones_id`; permisos `vacaciones.aprobar`, `vacaciones.configurar`.

**Decisiones fijadas:**
- `tramo_vacaciones` lleva `institucion_id` (para RLS y FK compuesta al programa). Índice único `(programa_id, desde_meses)`. FK compuesta a `programa_vacaciones(id,institucion_id)` `OnDelete(Cascade)` (borrar programa borra sus tramos) — único caso Cascade; el resto `Restrict`.
- `feriado`: índice único `(institucion_id, fecha)`.
- `aprobador_vacaciones`: índice único `(unidad_id, persona_id)`; FK compuestas a `unidad` y `persona` `Restrict`.
- `solicitud_vacaciones`: `estado` se mapea como `int` (conversión de enum); índice `(institucion_id, persona_id)`. FK compuesta a `persona` `Restrict`.
- `persona.programa_vacaciones_id`: `AddColumn<long>(nullable:true)` + índice `(programa_vacaciones_id, institucion_id)` + FK compuesta a `programa_vacaciones(id,institucion_id)` `Restrict` (espejo exacto de `usuario.persona_id` en la migración `UsuarioPersonaAlcance`).
- La migración incluye el bucle RLS/GRANT sobre las 5 tablas (ver Global Constraints) y `INSERT INTO permiso (recurso,accion) VALUES ('vacaciones','aprobar'),('vacaciones','configurar') ON CONFLICT (recurso,accion) DO NOTHING;`. `Down()` revierte columnas/tablas y borra de `rol_permiso`+`permiso`.

- [ ] **Step 1: Escribir el test unitario de `Ancestros()`**

En `UnidadAncestrosTests.cs`: construir en memoria R→A→B (B.Padre=A, A.Padre=R), enlazando `Padre`. Asertar:

```csharp
[Fact] public void Ancestros_sube_hasta_la_raiz_excluyendo_self() {
    var r = new Unidad{Id=1}; var a = new Unidad{Id=2,Padre=r}; var b = new Unidad{Id=3,Padre=a};
    var anc = b.Ancestros();
    Assert.Equal(new long[]{2,1}, anc.Select(u=>u.Id).ToArray()); // orden: inmediato -> raiz
}
[Fact] public void Ancestros_tolera_ciclos() {
    var x = new Unidad{Id=1}; var y = new Unidad{Id=2,Padre=x}; x.Padre = y; // ciclo
    Assert.True(x.Ancestros().Count <= 1); // no cuelga, no repite
}
[Fact] public void Ancestros_raiz_sin_padre_es_vacio() {
    Assert.Empty(new Unidad{Id=1}.Ancestros());
}
```

- [ ] **Step 2: Correr y ver fallar** — `dotnet test backend/tests/Gente360.Pruebas --filter UnidadAncestrosTests` → FAIL (no existe `Ancestros`).

- [ ] **Step 3: Crear entidades + `EstadoSolicitud` + `Persona.ProgramaVacacionesId` + `Unidad.Ancestros()`**

`Ancestros()`: espejo de `Descendientes()` pero subiendo por `Padre`; `HashSet<Unidad>(ReferenceEqualityComparer.Instance)` sembrado con `this`; agregar cada `Padre` no visto; devolver lista (inmediato→raíz). Entidades con los campos exactos del bloque Interfaces.

- [ ] **Step 4: Correr y ver pasar** el test de Ancestros.

- [ ] **Step 5: DbSets + `ConfigurarVacaciones`** en `Gente360DbContext.cs` (alternate keys, FKs compuestas, índices únicos, conversión de `EstadoSolicitud`, columnas snake_case) + la FK/columna de `Persona`. Registrar la llamada en `OnModelCreating`.

- [ ] **Step 6: Generar la migración**

```bash
cd backend && dotnet ef migrations add Vacaciones --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura
```
Editar el cuerpo generado para añadir el bucle RLS/GRANT sobre las 5 tablas y el `INSERT`/`DELETE` de permisos en `Up()`/`Down()` (el bucle RLS va DESPUÉS de crear las tablas). Verificar que `persona.programa_vacaciones_id` quedó como AddColumn+Index+FK compuesta.

- [ ] **Step 7: Escribir el test de esquema/RLS** (`VacacionesEsquemaTests.cs`, `IClassFixture<PostgresFixture>`, usando `DatosTenant`): con `d.Admin()` sembrar dos instituciones; insertar un `ProgramaVacaciones`+tramos y un `Feriado` en la institución A; con un `CrearContextoApp(ContextoPrueba{InstitucionId=B})` **no ver** las filas de A (RLS); con `=A` sí verlas. Asertar que los permisos `vacaciones.aprobar` y `vacaciones.configurar` existen en `permiso`.

- [ ] **Step 8: Aplicar la migración al contenedor de pruebas y correr** — el harness migra con `CadenaAdmin`. `dotnet test backend/tests/Gente360.Pruebas --filter VacacionesEsquemaTests` → PASS. Verificar encoding en el blob antes de commitear.

- [ ] **Step 9: Commit** — `feat(vacaciones): esquema, entidades, organigrama Ancestros y migracion`

---

## Task 2: Motor de cálculo puro (días hábiles + devengo)

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/CalendarioHabil.cs`, `backend/src/Gente360.Dominio/Vacaciones/CalculadoraDevengo.cs`
- Test: `backend/tests/Gente360.Pruebas/Unidad/CalendarioHabilTests.cs`, `backend/tests/Gente360.Pruebas/Unidad/CalculadoraDevengoTests.cs`

**Interfaces:**
- Consumes: `TramoVacaciones`, `Antiguedad` (record `(int Anios,int Meses,int Semanas,int Dias,int DiasTotales,int DiasNoComputables)`).
- Produces:
  - `static int CalendarioHabil.DiasHabiles(DateOnly desde, DateOnly hasta, IReadOnlySet<DateOnly> feriados)` — cuenta lun-vie en `[desde,hasta]` (ambos inclusive) que no sean feriado; `hasta < desde` ⇒ 0.
  - `static decimal CalculadoraDevengo.Devengado(IReadOnlyList<TramoVacaciones> tramos, Antiguedad antiguedad)` — ver RULING.
  - `static decimal CalculadoraDevengo.DiasPorAnioEn(IReadOnlyList<TramoVacaciones> tramos, int meses)` — tramo aplicable = mayor `DesdeMeses <= meses`; si ninguno ⇒ 0.

**RULING del devengo (decisión; confirmable con el usuario):**
- Sea `M` = antigüedad total en meses (`antiguedad.Anios*12 + antiguedad.Meses`) y `A = antiguedad.Anios` años completos.
- **Por cada año completo `i` (1-based, i=1..A):** el tramo de ese año se determina por la antigüedad en meses al INICIO del año = `12*(i-1)`. Se suma `DiasPorAnioEn(tramos, 12*(i-1))`.
- **Fracción del año en curso:** `DiasPorAnioEn(tramos, 12*A) * antiguedad.Meses / 12m`, redondeado a 2 decimales (`Math.Round(x, 2, MidpointRounding.AwayFromZero)`).
- `Devengado = suma_años_completos + fracción`. Tramos vacíos ⇒ 0.

- [ ] **Step 1: Tests de `CalendarioHabil`**

```csharp
// lun 2026-01-05 .. vie 2026-01-09 = 5 habiles; incluyendo fin de semana 2026-01-05..01-11 = 5
[Fact] void Semana_completa_son_cinco();
// con feriado 2026-01-07 dentro del rango -> 4
[Fact] void Excluye_feriados();
// desde==hasta en sabado -> 0 ; hasta<desde -> 0
[Fact] void Un_solo_dia_no_habil_es_cero();
[Fact] void Rango_invertido_es_cero();
```
(Usar `IReadOnlySet<DateOnly>` vacío o con las fechas; aserciones con valores exactos.)

- [ ] **Step 2: Tests de `CalculadoraDevengo`**

```csharp
// tramos {0:10, 60:12, 120:15}
[Fact] void Sin_tramos_es_cero();                 // []  -> 0
[Fact] void Primer_anio_usa_primer_tramo();       // A=1,Meses=0 -> 10
[Fact] void Cambio_de_tramo_en_sexto_anio();      // A=6,Meses=0 -> 10*5 + 12*1 = 62
[Fact] void Prorratea_meses_en_curso();           // A=5,Meses=6 -> 10*5 + 12*6/12 = 56 (tramo del anio en curso=mes 60 ->12)
[Fact] void DiasPorAnioEn_toma_el_mayor_desde_bajo_el_umbral();
```

- [ ] **Step 3: Correr y ver fallar.**

- [ ] **Step 4: Implementar** `CalendarioHabil.DiasHabiles` (iterar `DayNumber`; `DayOfWeek` != Sat/Sun; `!feriados.Contains`) y `CalculadoraDevengo` según el RULING.

- [ ] **Step 5: Correr y ver pasar** ambos archivos de test.

- [ ] **Step 6: Commit** — `feat(vacaciones): motor de calculo de dias habiles y devengo`

---

## Task 3: Repos de configuración (programas+tramos, feriados, aprobadores)

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/{IProgramaVacacionesRepositorio,IFeriadoRepositorio,IAprobadorVacacionesRepositorio}.cs`
- Create: `backend/src/Gente360.Infraestructura/Vacaciones/{ProgramaVacacionesRepositorio,FeriadoRepositorio,AprobadorVacacionesRepositorio}.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (`AddScoped` de los 3 repos)
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesConfigRepoTests.cs`

**Interfaces:**
- Consumes: entidades de Task 1; `Gente360DbContext`; patrón de bitácora de `AtestadoRepositorio` (transacción + `db.Bitacora.Add` + commit).
- Produces:
  - `IProgramaVacacionesRepositorio`: `Task<long> CrearAsync(ProgramaVacaciones p, long usuarioId, ct)`; `Task<ProgramaVacaciones?> ObtenerAsync(long inst, long id, ct)` (incluye `Tramos`); `Task<IReadOnlyList<ProgramaVacaciones>> ListarAsync(long inst, ct)` (incluye tramos, orden por `Nombre`); `Task ActualizarAsync(ProgramaVacaciones p, long usuarioId, ct)` (reemplaza el conjunto de tramos); `Task DesactivarAsync(long inst, long id, long usuarioId, ct)`.
  - `IFeriadoRepositorio`: `Task<long> CrearAsync(Feriado f, long usuarioId, ct)`; `Task<Feriado?> ObtenerAsync(long inst, long id, ct)`; `Task<IReadOnlyList<Feriado>> ListarAsync(long inst, int? anio, ct)` (si `anio` dado, filtra por año de `Fecha`; orden por `Fecha`); `Task ActualizarAsync(Feriado f, long usuarioId, ct)`; `Task DesactivarAsync(long inst, long id, long usuarioId, ct)`; `Task<IReadOnlySet<DateOnly>> FechasActivasAsync(long inst, int anioDesde, int anioHasta, ct)`.
  - `IAprobadorVacacionesRepositorio`: `Task<IReadOnlyList<AprobadorVacaciones>> ListarPorUnidadAsync(long inst, long unidadId, ct)`; `Task<long> AgregarAsync(AprobadorVacaciones a, long usuarioId, ct)`; `Task EliminarAsync(long inst, long id, long usuarioId, ct)`; `Task<IReadOnlySet<long>> UnidadesDePersonaAsync(long inst, long personaId, ct)` (unidades donde la persona es aprobadora).

**Decisiones:** escrituras con bitácora (`programa_vacaciones_alta/cambio/baja`, `feriado_*`, `aprobador_vacaciones_alta/baja`). `ActualizarAsync` de programa: cargar tramos existentes, removerlos y agregar los nuevos del objeto (en la misma transacción). Lecturas `AsNoTracking`. Errores de unicidad → se dejan burbujear como excepción Npgsql (el endpoint los traduce a 409 con el helper `Guardar`).

- [ ] **Step 1: Test de integración** (`VacacionesConfigRepoTests`, `DatosTenant`): crear programa con 2 tramos → `ObtenerAsync` los trae ordenados; `ActualizarAsync` con 1 tramo distinto → queda 1; `DesactivarAsync` → `Activo=false`. Feriado: crear 3 (2 de 2026, 1 de 2027) → `ListarAsync(inst,2026)` trae 2; `FechasActivasAsync(inst,2026,2026)` trae el set de 2 fechas; desactivar uno → `FechasActivas` lo excluye. Aprobador: agregar persona a unidad → `UnidadesDePersonaAsync` la trae; `ListarPorUnidadAsync` también; eliminar → vacío. **Aislamiento:** repetir una lectura con institución B → vacío.

- [ ] **Step 2: Correr y ver fallar.**

- [ ] **Step 3: Implementar** las interfaces (Dominio) y los 3 repos (Infraestructura); registrar en `Program.cs`.

- [ ] **Step 4: Correr y ver pasar.** Verificar encoding en el blob.

- [ ] **Step 5: Commit** — `feat(vacaciones): repos de programas, feriados y aprobadores`

---

## Task 4: Endpoints de configuración (`vacaciones.configurar`)

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/VacacionesConfigEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (`app.MapVacacionesConfig();`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesConfigEndpointsTests.cs`

**Interfaces:**
- Consumes: repos de Task 3; patrón de `CatalogosEndpoints` (`RequierePermisoEscritura(Recurso,Accion)`, helper `Guardar` para 409/400, `ContextoInstitucionPeticion ctx`); `IPersonaRepositorio` para asignar programa.
- Produces (rutas; `const Recurso="vacaciones"`, `Accion="configurar"`; grupo `MapGroup("/vacaciones/config").RequireAuthorization().RequierePermisoEscritura(Recurso,Accion)`):
  - `GET/POST /vacaciones/config/programas`, `GET/PUT /vacaciones/config/programas/{id:long}`, `DELETE /vacaciones/config/programas/{id:long}` (desactiva). DTO `ProgramaAlta(string? Nombre, bool? Activo, TramoDto[] Tramos)`, `TramoDto(int DesdeMeses, decimal DiasHabilesPorAnio)`, `ProgramaDto(long Id,string Nombre,bool Activo,TramoDto[] Tramos)`.
  - `GET/POST /vacaciones/config/feriados` (POST+`?anio=`), `PUT/DELETE /vacaciones/config/feriados/{id:long}`. DTO `FeriadoAlta(DateOnly? Fecha,string? Nombre,bool? Activo)`, `FeriadoDto`.
  - `GET /vacaciones/config/unidades/{unidadId:long}/aprobadores`, `POST` `{personaId}`, `DELETE /vacaciones/config/aprobadores/{id:long}`. DTO `AprobadorDto(long Id,long UnidadId,long PersonaId,string PersonaNombre)`.
  - `PUT /vacaciones/config/personas/{id:long}/programa` body `{long? programaId}` → asigna/limpia `persona.ProgramaVacacionesId` (valida que el programa sea de la misma institución; 400 si no existe/otra institución). GET para leer el actual.

**Decisiones:** validaciones: `Nombre` requerido ≤200; tramos: `DesdeMeses>=0`, sin duplicar `DesdeMeses`, `DiasHabilesPorAnio>=0`; feriado `Fecha` requerida. Unicidad (feriado por fecha, tramo por desde) → 409 vía `Guardar`. Asignar programa: gate `vacaciones.configurar` (sin población; es configuración central).

- [ ] **Step 1: Tests de endpoints** (cliente de `DatosTenant` con permiso `("vacaciones","configurar")`): crear programa con tramos (201) → GET lista lo trae; PUT cambia tramos; feriado duplicado misma fecha → 409; agregar aprobador a unidad → GET lo lista; asignar programa a persona → GET devuelve el id; asignar programa de otra institución → 400; sin el permiso → 403.

- [ ] **Step 2: Correr y ver fallar.**

- [ ] **Step 3: Implementar** `VacacionesConfigEndpoints` espejando `CatalogosEndpoints`; registrar en `Program.cs`.

- [ ] **Step 4: Correr y ver pasar.** Encoding en blob.

- [ ] **Step 5: Commit** — `feat(vacaciones): endpoints de configuracion (programas, feriados, aprobadores)`

---

## Task 5: Repo de solicitudes + servicio de saldo

**Files:**
- Create: `backend/src/Gente360.Dominio/Vacaciones/{ISolicitudVacacionesRepositorio,SaldoVacaciones,ISaldoVacacionesServicio}.cs`
- Create: `backend/src/Gente360.Infraestructura/Vacaciones/{SolicitudVacacionesRepositorio,SaldoVacacionesServicio}.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (DI)
- Test: `backend/tests/Gente360.Pruebas/Integracion/SolicitudVacacionesRepoTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/SaldoVacacionesServicioTests.cs`

**Interfaces:**
- Consumes: entidades Task 1; `CalculadoraDevengo` + `CalendarioHabil` (Task 2); `IProgramaVacacionesRepositorio`, `IFeriadoRepositorio` (Task 3); `CalculadoraAntiguedad` + `IPersonaRepositorio` + `IPeriodoNoComputableRepositorio` + `IReloj`.
- Produces:
  - `ISolicitudVacacionesRepositorio`: `Task<long> CrearAsync(SolicitudVacaciones s, long usuarioId, ct)`; `Task<SolicitudVacaciones?> ObtenerAsync(long inst, long id, ct)`; `Task<IReadOnlyList<SolicitudVacaciones>> ListarPorPersonaAsync(long inst, long personaId, ct)` (orden `FechaCreacion` desc); `Task ActualizarEstadoAsync(SolicitudVacaciones s, string accion, long usuarioId, ct)` (bitácora); `Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, long? excluyendoId, ct)` (contra `Solicitada`/`Aprobada`); `Task<int> ReservadoAsync(long inst, long personaId, ct)` (suma `DiasHabiles` de `Solicitada`+`Aprobada`); `Task<(IReadOnlyList<ItemBandejaVac> Items,int Total)> BandejaAsync(long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, ct)`.
  - `ItemBandejaVac(long Id, long PersonaId, string PersonaNombre, long? UnidadId, DateOnly FechaDesde, DateOnly FechaHasta, int DiasHabiles, DateTimeOffset FechaCreacion)`.
  - `record SaldoVacaciones(decimal Devengado, int Reservado, decimal Disponible, bool TienePrograma)`.
  - `ISaldoVacacionesServicio.CalcularAsync(long inst, long personaId, DateOnly corte, ct) → Task<SaldoVacaciones>`: carga la persona y su `ProgramaVacacionesId`. **Sin programa** ⇒ `Devengado=0, Reservado=ReservadoAsync(...), Disponible=0, TienePrograma=false` (Disponible se fija en 0 aunque haya reserva; no se permite solicitar). **Con programa** ⇒ `Devengado = CalculadoraDevengo.Devengado(tramos, CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, periodos))`; `Reservado = ReservadoAsync(...)`; `Disponible = Devengado - Reservado`; `TienePrograma=true`.

**Decisiones:** `BandejaAsync` filtra `Estado==Solicitada`, join a persona (nombre + unidad), incluye la fila si `persona.UnidadId ∈ unidadesDesignadas` **o** (`alcanceCentral!=null && alcanceCentral.Permite(persona.UnidadId)`). Si `unidadesDesignadas` vacío y `alcanceCentral==null` ⇒ `([],0)`. Orden `FechaCreacion` asc (más viejas primero), paginado.

- [ ] **Step 1: Tests del repo** (`SolicitudVacacionesRepoTests`): crear 2 solicitudes de una persona; `ReservadoAsync` suma sus `DiasHabiles`; una `Cancelada` no cuenta; `SolapaAsync` true para rango traslapado con una `Solicitada`, false excluyéndola por id; `BandejaAsync` con `unidadesDesignadas={U}` trae solo las de personas en U; con `alcanceCentral=Total` trae todas; aislamiento institución B vacío.

- [ ] **Step 2: Tests del servicio de saldo** (`SaldoVacacionesServicioTests`): persona con `FechaBaseAntiguedad` fija y programa {0:10,60:12} → `Devengado` esperado al corte; con una solicitud `Solicitada` de N días → `Reservado=N`, `Disponible=Devengado-N`; persona sin programa → `TienePrograma=false, Disponible=0`.

- [ ] **Step 3: Correr y ver fallar.**

- [ ] **Step 4: Implementar** repo + servicio; registrar DI.

- [ ] **Step 5: Correr y ver pasar.** Encoding en blob.

- [ ] **Step 6: Commit** — `feat(vacaciones): repo de solicitudes y servicio de saldo`

---

## Task 6: Endpoints de solicitud, saldo, bandeja y aprobación

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/VacacionesEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (`app.MapVacaciones();`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/VacacionesSolicitudTests.cs`, `backend/tests/Gente360.Pruebas/Integracion/VacacionesAprobacionTests.cs`

**Interfaces:**
- Consumes: Task 5 (repo solicitudes + servicio saldo); `ActorHelper.CargarAsync` (`actor.PersonaId`, `actor.InstitucionId`), `AlcanceHelper.PersonaVisibleAsync`/`EnAlcanceAsync`, `IAlcancePoblacion`, `IAutorizacion`; `IFeriadoRepositorio.FechasActivasAsync`; `CalendarioHabil`; `IAprobadorVacacionesRepositorio.UnidadesDePersonaAsync`; `Unidad.Ancestros()`/`Descendientes()` vía `ICatalogoRepositorio`/consulta de unidades.
- Produces (rutas):
  - `GET /personas/{id:long}/vacaciones/saldo` — gate `expediente.ver` + `PersonaVisibleAsync` (404 fuera de alcance); `?fecha=` opcional (default `HoyCR()`). Devuelve `SaldoVacaciones` + lista de solicitudes de la persona.
  - `POST /personas/{id:long}/vacaciones` — crea para una persona (RH/jefatura): gate `expediente.editar` + alcance; body `SolicitudAlta(DateOnly FechaDesde, DateOnly FechaHasta)`. Reglas abajo. `SolicitadoPor=actor.Id`.
  - `GET /vacaciones/bandeja` — `?pagina=&tamano=`. Resuelve elegibilidad (abajo) y delega a `BandejaAsync`. Gate: autenticado con institución; actor debe ser aprobador designado de alguna unidad **o** tener `vacaciones.aprobar`.
  - `POST /vacaciones/{id:long}/aprobar` — elegibilidad (abajo) + separación de deberes (409 si `solicitud.PersonaId==actor.PersonaId`) + estado `Solicitada` (409 si no). Fija `Estado=Aprobada, AprobadoPor=actor.Id, FechaResolucion=now`. Bitácora `vacaciones_solicitud_aprobada`.
  - `POST /vacaciones/{id:long}/rechazar` — igual elegibilidad + **motivo obligatorio** (`Observacion`, ≤1000; 400 si falta). `Estado=Rechazada`. Bitácora `_rechazada`.
  - `POST /vacaciones/{id:long}/cancelar` — permitido al solicitante (`SolicitadoPor==actor.Id`) o a quien tenga `expediente.editar`+alcance sobre la persona; estado `Solicitada` (409 si no). `Estado=Cancelada`. Bitácora `_cancelada`.

**Reglas de creación (POST):** `FechaHasta >= FechaDesde` (400 si no); `feriados = FechasActivasAsync(inst, FechaDesde.Year, FechaHasta.Year)`; `dias = CalendarioHabil.DiasHabiles(...)`; `dias==0` → 400 ("el periodo no tiene dias habiles"); `SolapaAsync` → 409; `saldo = servicio.CalcularAsync(...)`; `!saldo.TienePrograma` → 409 ("sin programa de vacaciones asignado"); `dias > saldo.Disponible` → 409 ("excede el saldo disponible"). Crea `Estado=Solicitada`, `DiasHabiles=dias`.

**Elegibilidad para aprobar/rechazar una solicitud de persona P (unidad U=P.UnidadId):**
1. **Aprobador designado:** cargar `unidadesAprobador = UnidadesDePersonaAsync(inst, actor.PersonaId)` (si `actor.PersonaId!=null`); cargar el árbol de unidades de la institución (patrón `AlcancePoblacion`/`CatalogoRepositorio`: `db.Unidades.ToListAsync` enlazando `Padre`/`Hijos`); elegible si `{U} ∪ Ancestros(U)` intersecta `unidadesAprobador`. **No** gateado por población.
2. **Respaldo central:** `IAutorizacion.Puede(actor,"vacaciones","aprobar")` **y** `AlcanceHelper.EnAlcanceAsync(actor, inst, P.Id, ...)` (población).
- Elegible si (1) **o** (2); si no → 403.

**Bandeja — construcción de `unidadesDesignadas`:** para cada unidad W en `unidadesAprobador`, `unidadesDesignadas ∪= {W} ∪ Descendientes(W).Ids`. `alcanceCentral = Puede(vacaciones.aprobar) ? ResolverAsync(actor) : null`.

- [ ] **Step 1: Tests de solicitud** (`VacacionesSolicitudTests`): persona con programa+saldo; POST con rango válido → 201 y `DiasHabiles` correcto (excluye fin de semana/feriado); POST que excede saldo → 409; POST en fin de semana (0 hábiles) → 400; POST solapado → 409; persona sin programa → 409; GET saldo fuera de alcance → 404.

- [ ] **Step 2: Tests de aprobación** (`VacacionesAprobacionTests`): armar organigrama R→H, persona pHijo en H con solicitud; un aprobador designado en R (ancestro) puede aprobar (200) y aparece en su bandeja; un aprobador designado en una unidad hermana NO puede (403) ni la ve; con `vacaciones.aprobar`+alcance total, aprobar baja el saldo; **separación de deberes**: la persona no aprueba su propia solicitud (409); rechazar sin motivo → 400, con motivo → `Rechazada`+observación; cancelar libera la reserva; aislamiento: aprobador de institución A no ve ni aprueba de B (404/403).

- [ ] **Step 3: Correr y ver fallar.**

- [ ] **Step 4: Implementar** `VacacionesEndpoints` (helpers privados `ActorVacaciones`, `EsElegible`, `UnidadesAprobablesAsync` espejando `AtestadosEndpoints`/`AlcancePoblacion`); registrar en `Program.cs`.

- [ ] **Step 5: Correr y ver pasar.** Encoding en blob.

- [ ] **Step 6: Commit** — `feat(vacaciones): solicitud, saldo, bandeja y aprobacion jerarquica`

---

## Task 7: Autoservicio `/me/vacaciones/*`

**Files:**
- Create: `backend/src/Gente360.Api/Endpoints/MisVacacionesEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Program.cs` (`app.MapMisVacaciones();`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/MisVacacionesTests.cs`

**Interfaces:**
- Consumes: Task 5 (repo + servicio saldo); `ActorHelper.CargarAsync` → `actor.PersonaId` (resuelve la persona ligada desde el `sub`); `IFeriadoRepositorio`, `CalendarioHabil`; reglas de creación de Task 6 (idénticas).
- Produces (rutas; grupo `MapGroup("/me/vacaciones").RequireAuthorization()`):
  - `GET /me/vacaciones/saldo` — 409/404 si el usuario no tiene persona ligada; devuelve `SaldoVacaciones`.
  - `GET /me/vacaciones` — lista las solicitudes de la persona ligada.
  - `POST /me/vacaciones` — crea para la persona ligada (mismas validaciones que Task 6: rango, 0 hábiles, solape, programa, saldo); `SolicitadoPor=actor.Id`.
  - `POST /me/vacaciones/{id:long}/cancelar` — solo si la solicitud es de la persona ligada y está `Solicitada`.

**Decisiones:** sin permiso extra; la autoridad es el enlace usuario↔persona. Si `actor.PersonaId==null` → 409 ("tu usuario no esta ligado a un funcionario"). Reutilizar un helper común de creación con Task 6 si cabe (si no, duplicar la validación — pequeña).

- [ ] **Step 1: Tests** (`MisVacacionesTests`, con `UsuarioPoblacion(..., personaId, ...)`): GET saldo del propio; POST crea la propia solicitud → aparece en `GET /me/vacaciones` y en la bandeja del aprobador; cancelar la propia; usuario sin persona ligada → 409.

- [ ] **Step 2: Correr y ver fallar.**

- [ ] **Step 3: Implementar** `MisVacacionesEndpoints`; registrar.

- [ ] **Step 4: Correr y ver pasar.** Encoding en blob. Correr la suite backend completa.

- [ ] **Step 5: Commit** — `feat(vacaciones): autoservicio /me/vacaciones`

---

## Task 8: Frontend — cliente API + pantalla de configuración

**Files:**
- Create: `frontend/src/app/core/api/vacaciones.api.ts`
- Create: `frontend/src/app/features/vacaciones/configuracion-vacaciones.ts`
- Modify: `frontend/src/app/app.routes.ts` (ruta `/vacaciones/configuracion`, `permisoGuard('vacaciones','configurar')`), `frontend/src/app/core/shell/shell.ts` (sub-ítem de configuración si aplica)
- Test: `frontend/src/app/features/vacaciones/configuracion-vacaciones.spec.ts`

**Interfaces:**
- Consumes: endpoints Task 4; `ApiService` (`get/post/put/delete` Promises), `errores-api` (`mensajeAccion`), `autorizacion` (`tienePermiso`), patrón editable-form de `catalogos.ts` (`form=signal<Formulario|null>`, `cambiar<K>`, `peticion` race-counter, `puedeEditar()`).
- Produces: `VacacionesConfigApi` con métodos tipados (programas CRUD + tramos, feriados CRUD, aprobadores por unidad, asignar programa). Tipos `Programa`, `Tramo`, `Feriado`, `Aprobador`.

**Decisiones:** la pantalla tiene 3 secciones (tabs o acordeón): **Programas** (lista + editor maestro-detalle con tabla de tramos editable: agregar/quitar fila `{desdeMeses, diasHabilesPorAnio}`), **Feriados** (lista por año + alta/baja), **Aprobadores por unidad** (seleccionar unidad → lista de personas aprobadoras + agregar/quitar). Sin acentos en `.ts`; la plantilla puede ir en `.html` con acentos o inline con `\u00XX` (seguir el archivo vecino `catalogos.ts`). OnPush, signals, `@if`/`@for`.

- [ ] **Step 1: Specs Vitest** del componente: render de la lista de programas (mock `VacacionesConfigApi`), agregar/quitar fila de tramo actualiza el signal, guardar llama `api.crearPrograma`/`actualizarPrograma`, el botón guardar se deshabilita si la lista de dependencias (unidades/personas) no cargó (patrón `rolesListos` de Inc 2 para no pisar datos). 

- [ ] **Step 2: Correr y ver fallar** — `cd frontend && npx ng test --watch=false`.

- [ ] **Step 3: Implementar** `vacaciones.api.ts` + `configuracion-vacaciones.ts` + ruta.

- [ ] **Step 4: Correr y ver pasar.** Verificar build `npx ng build` (tope de 12KB de CSS por componente). Encoding en blob.

- [ ] **Step 5: Commit** — `feat(vacaciones): cliente API y pantalla de configuracion (front)`

---

## Task 9: Frontend — pestaña Vacaciones en el expediente + asignar programa

**Files:**
- Modify: `frontend/src/app/features/expediente/expediente.ts` (+pestaña `'vacaciones'` en `type Pestana`, `cargarPestana`, UI de saldo + solicitudes + acciones; selector de programa asignado)
- Modify: `frontend/src/app/core/api/vacaciones.api.ts` (métodos de saldo/solicitud por persona)
- Test: `frontend/src/app/features/expediente/expediente-vacaciones.spec.ts`

**Interfaces:**
- Consumes: endpoints Task 6 (`GET /personas/{id}/vacaciones/saldo`, `POST /personas/{id}/vacaciones`, aprobar/rechazar/cancelar) y Task 4 (asignar programa); `MotivoFormComponent` (para rechazar); `fecha(iso)` TZ-safe de expediente.
- Produces: en `vacaciones.api.ts` `saldoPersona(id,fecha?)`, `crearSolicitudPersona(id,{fechaDesde,fechaHasta})`, `aprobar(id)`, `rechazar(id,motivo)`, `cancelar(id)`.

**Decisiones:** la pestaña muestra: tarjeta de **saldo** (devengado/reservado/disponible, o "sin programa"), **selector de programa** (si tiene `vacaciones.configurar`), formulario de **nueva solicitud** (dos `<input type="date">` estilo nombramiento-form, visible si tiene `expediente.editar`+alcance), y **tabla de solicitudes** con estado + acciones (cancelar; aprobar/rechazar solo si el backend lo permite — se intenta y se maneja 403). Rechazar usa `MotivoFormComponent` por fila.

- [ ] **Step 1: Specs** de la pestaña: carga saldo (mock), muestra "sin programa" cuando `tienePrograma=false`, crear solicitud llama la API y refresca, rechazar abre motivo-form y envía el motivo.

- [ ] **Step 2: Correr y ver fallar.**

- [ ] **Step 3: Implementar.**

- [ ] **Step 4: Correr y ver pasar** + `ng build`. Encoding en blob.

- [ ] **Step 5: Commit** — `feat(vacaciones): pestana de vacaciones en el expediente (front)`

---

## Task 10: Frontend — Mi portal, bandeja de aprobación y navegación

**Files:**
- Create: `frontend/src/app/features/vacaciones/mis-vacaciones.ts`, `frontend/src/app/features/vacaciones/bandeja-vacaciones.ts`
- Modify: `frontend/src/app/features/portal/portal.ts` (sección "Mis vacaciones" enlazando a `/mis-vacaciones`, o embeber), `frontend/src/app/app.routes.ts` (rutas `/mis-vacaciones` y `/vacaciones/bandeja` con `permisoGuard` apropiado), `frontend/src/app/core/shell/shell.ts` (flip `pronto` del ítem `Vacaciones`; apuntar a la bandeja o a un índice)
- Modify: `frontend/src/app/core/api/vacaciones.api.ts` (métodos `/me/vacaciones/*` + bandeja)
- Test: `frontend/src/app/features/vacaciones/mis-vacaciones.spec.ts`, `frontend/src/app/features/vacaciones/bandeja-vacaciones.spec.ts`

**Interfaces:**
- Consumes: endpoints Task 7 (`/me/vacaciones/*`) y Task 6 (`/vacaciones/bandeja`, aprobar/rechazar); `MotivoFormComponent`; patrón de `bandeja-atestados.ts`.
- Produces: en `vacaciones.api.ts` `miSaldo()`, `misSolicitudes()`, `crearMia({...})`, `cancelarMia(id)`, `bandeja(pagina,tamano)`.

**Decisiones:** **Mis vacaciones** (`/mis-vacaciones`, cualquier usuario autenticado; si no tiene persona ligada, mensaje): saldo + nueva solicitud + lista con cancelar. **Bandeja** (`/vacaciones/bandeja`, visible si aprobador o `vacaciones.aprobar` — gatear con `permisoGuard('vacaciones','aprobar')` **o** permitir siempre y mostrar vacía si no elegible; elegir mostrar siempre y que el backend filtre, con nota si vacía). Flip del ítem `Vacaciones` en `shell.ts` (`pronto:false`) apuntando a la bandeja. Sección en `portal.ts` con un enlace a Mis vacaciones y el saldo resumido.

- [ ] **Step 1: Specs**: mis-vacaciones carga saldo y crea solicitud propia; bandeja lista pendientes (mock) y aprobar/rechazar invocan la API y refrescan.

- [ ] **Step 2: Correr y ver fallar.**

- [ ] **Step 3: Implementar** ambos componentes + rutas + nav + portal.

- [ ] **Step 4: Correr y ver pasar** + `ng build` + suite front completa. Encoding en blob.

- [ ] **Step 5: Commit** — `feat(vacaciones): mi portal, bandeja de aprobacion y navegacion (front)`

---

## Cierre (fuera de las tareas, tras la revisión final Opus)

- Runbook `docs/despliegue-inc4.md`: la migración `Vacaciones`, los permisos `vacaciones.aprobar`/`vacaciones.configurar` y el alcance (igual que Inc 3: un aprobador central necesita población; un aprobador designado por unidad no, pero debe estar ligado a una persona). Datos demo del sembrador (programa + feriados CR 2026 + un aprobador) solo en Development.
- Actualizar la memoria `gente360-sistema-real.md` con Inc 4.
