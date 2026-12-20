# Inc 23 — Formación + respaldos — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Agregar fecha de reconocimiento/vencimiento a cursos reconocidos, amarrar documentos de respaldo a la fila específica del expediente, y avisar vencimientos de capacitaciones — reutilizando atestados, Documentos y el worker de notificaciones ya existentes.

**Architecture:** .NET 10 Minimal API + EF Core (migraciones) + Npgsql + PostgreSQL RLS por `institucion_id`; Angular 22 signals/OnPush. Se extienden entidades y endpoints existentes; sin infraestructura nueva.

**Tech Stack:** C# .NET 10, EF Core, xUnit + Testcontainers (Postgres), Angular 22 + Vitest.

**Spec:** `docs/superpowers/specs/2026-12-20-gente360-inc23-formacion-respaldos-design.md`

## Global Constraints
- Migraciones EF (no EnsureCreated). Columna nueva = `migrationBuilder.AddColumn<DateOnly>(name, table, type:"date", nullable:true)`; regenerar `Gente360DbContextModelSnapshot.cs`. La tabla `documento` ya tiene RLS: NO re-crear política al agregar columnas.
- C# strings con `\uXXXX` (sin tildes literales). `.md`/`.json` con tildes reales.
- Angular 22: `@if`/`@for`, signals, `[ngModel]="x()" (ngModelChange)="x.set($event)"`, nunca `[(ngModel)]`. OnPush.
- Backend tests xUnit + Testcontainers; **una sola suite Testcontainers a la vez** — correr con `--filter` por clase.
- RLS: toda entidad nueva/consulta respeta `institucion_id`.
- Commits terminan con `Co-Authored-By: Claude Opus 4.8 <noreply@anthropic.com>`.

## Review Focus
- **Par `entidadTipo`/`entidadId` a medias:** subir un documento con solo uno de los dos debe rechazarse (400), no persistir un amarre inconsistente. (T2)
- **Aislamiento RLS del listado por fila:** `GET /personas/{id}/documentos?entidadTipo=&entidadId=` nunca devuelve documentos de otra institución ni de otra persona. (T2)
- **Vencimiento sin fecha:** una capacitación con `FechaVencimiento` null jamás genera aviso ni aparece como vencida. (T1/T3)
- **Dedup del aviso:** no reenviar el mismo aviso de vencimiento dos veces el mismo día/umbral (clave `venc:capacitacion:{id}:{umbral}:{uid}`). (T3)
- **Fechas incoherentes:** `FechaVencimiento` anterior a `FechaInicio`/`FechaReconocimiento` de la capacitación debe rechazarse en alta/edición. (T1)

---

### Task 1: Fechas de reconocimiento/vencimiento en cursos reconocidos

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/Atestados/Capacitacion.cs` (agregar `FechaReconocimiento`, `FechaVencimiento`)
- Modify: `backend/src/Gente360.Dominio/Expediente/Atestados/GradoAcademico.cs` (agregar `FechaReconocimiento`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (mapas `capacitacion` ~L1621-1637 y `grado_academico` ~L1595-1611)
- Modify: `backend/src/Gente360.Api/Endpoints/AtestadosEndpoints.cs` (DTO `AtestadoAlta` L20-27; `Construir` capacitaciones L179-199 y grados; `Listado` L130-137; `Aplicar` L291-294)
- Create: migración `backend/src/Gente360.Infraestructura/Migraciones/<timestamp>_Inc23FechasCursos.cs` (+ Designer) y actualizar snapshot
- Test: `backend/tests/Gente360.Pruebas/Integracion/AtestadosFechasTests.cs` (nuevo)

**Interfaces:**
- Produces: `Capacitacion.FechaReconocimiento: DateOnly?`, `Capacitacion.FechaVencimiento: DateOnly?`, `GradoAcademico.FechaReconocimiento: DateOnly?`. Columnas `fecha_reconocimiento`/`fecha_vencimiento` (date, null). DTO `AtestadoAlta` gana `DateOnly? FechaReconocimiento` (el `FechaVencimiento` ya existe en el DTO, hoy usado por `Certificacion`; `Capacitacion` lo reusa).
- Consumes: nada de tareas previas.

- [ ] **Step 1: Escribir el test que falla** `AtestadosFechasTests.cs`: (a) crear una capacitación por `POST /personas/{id}/atestados/capacitaciones` con `fechaReconocimiento` y `fechaVencimiento`, releer por `GET .../atestados` y verificar que ambas vuelven; (b) crear un grado con `fechaReconocimiento` y verificar que vuelve; (c) `POST` capacitación con `fechaVencimiento` < `fechaInicio` → 400. Usar `NombramientosTests.Entorno(pg, codigo)` para persona+cliente y el helper `Cap(...)`/`Grado(...)` de `AtestadosTests.cs` extendido con las fechas nuevas.
- [ ] **Step 2: Correr el test y verificar que falla** `dotnet test backend/tests/Gente360.Pruebas --filter "FullyQualifiedName~AtestadosFechasTests"` → FAIL (campos/columnas inexistentes).
- [ ] **Step 3: Dominio** — agregar a `Capacitacion` `public DateOnly? FechaReconocimiento { get; set; }` y `public DateOnly? FechaVencimiento { get; set; }`; a `GradoAcademico` `public DateOnly? FechaReconocimiento { get; set; }`.
- [ ] **Step 4: EF map** — en `ConfigurarExpediente`, mapear `capacitacion.fecha_reconocimiento`/`fecha_vencimiento` (`.HasColumnType("date")`) y `grado_academico.fecha_reconocimiento`, siguiendo el estilo de `certificacion.fecha_emision/fecha_vencimiento`.
- [ ] **Step 5: DTO + handlers** — agregar `DateOnly? FechaReconocimiento` a `AtestadoAlta`; en `Construir` (caso capacitaciones) setear `FechaReconocimiento`/`FechaVencimiento` y validar `FechaVencimiento >= FechaInicio` y (si ambas) `>= FechaReconocimiento`, devolviendo 400 con mensaje en `\uXXXX`; en el caso grados setear `FechaReconocimiento`; en `Listado` proyectar las fechas nuevas; en `Aplicar` (edición) copiar las fechas nuevas.
- [ ] **Step 6: Migración** — `dotnet ef migrations add Inc23FechasCursos -p backend/src/Gente360.Infraestructura -s backend/src/Gente360.Api`; verificar que el Up use `AddColumn<DateOnly>(type:"date", nullable:true)` para las 3 columnas y que el snapshot se actualizó. (Sin cambios de RLS: tablas ya protegidas.)
- [ ] **Step 7: Correr el test y verificar que pasa** mismo `--filter`; además correr `--filter "FullyQualifiedName~AtestadosTests"` para no romper los existentes.
- [ ] **Step 8: Commit.**

### Task 2: Amarre polimórfico de Documento a una fila

**Files:**
- Modify: `backend/src/Gente360.Dominio/Documentos/Documento.cs` (agregar `EntidadTipo string?`, `EntidadId long?`)
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (mapa `documento` L1541-1572: columnas + índice `(institucion_id, entidad_tipo, entidad_id)`)
- Modify: `backend/src/Gente360.Dominio/Documentos/IDocumentoRepositorio.cs` y `backend/src/Gente360.Infraestructura/Documentos/DocumentoRepositorio.cs` (`ListarAsync` acepta filtro opcional `entidadTipo`/`entidadId`; `AgregarAsync`/entidad persiste el amarre)
- Modify: `backend/src/Gente360.Api/Endpoints/DocumentosEndpoints.cs` (upload L53: leer form fields `entidadTipo`/`entidadId`, validar par; GET L29: query opcional `entidadTipo`/`entidadId`; DTO meta agrega el amarre)
- Create: migración `<timestamp>_Inc23DocumentoEntidad.cs` (+ Designer) y snapshot
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentoEntidadTests.cs` (nuevo)

**Interfaces:**
- Consumes: nada de T1 (independiente).
- Produces: `Documento.EntidadTipo: string?` (<=60), `Documento.EntidadId: long?`; columnas `entidad_tipo varchar(60)`/`entidad_id bigint` null; índice `(institucion_id, entidad_tipo, entidad_id)`. `IDocumentoRepositorio.ListarAsync(institucionId, personaId, string? entidadTipo, long? entidadId, ct)`. Upload acepta form fields `entidadTipo`(string)/`entidadId`(long); ambos o ninguno.

- [ ] **Step 1: Escribir el test que falla** `DocumentoEntidadTests.cs`: (a) subir multipart a `POST /personas/{id}/documentos` con `entidadTipo=capacitaciones`+`entidadId=<capId>` y verificar `GET /personas/{id}/documentos?entidadTipo=capacitaciones&entidadId=<capId>` lo devuelve y que un `entidadId` distinto no; (b) subir con solo `entidadTipo` (sin `entidadId`) → 400; (c) RLS: un cliente de otra institución no ve ese documento. Reusar el patrón multipart de `DocumentosTests.cs`.
- [ ] **Step 2: Correr y verificar FAIL** `--filter "FullyQualifiedName~DocumentoEntidadTests"`.
- [ ] **Step 3: Dominio** — `Documento`: `public string? EntidadTipo { get; set; }` y `public long? EntidadId { get; set; }`.
- [ ] **Step 4: EF map** — `entidad_tipo` `character varying(60)` nullable, `entidad_id bigint` nullable, índice `(institucion_id, entidad_tipo, entidad_id)`, siguiendo el patrón `SolicitudFirma` (L458-472).
- [ ] **Step 5: Repo** — `ListarAsync` gana parámetros opcionales `string? entidadTipo=null, long? entidadId=null`; filtra por ellos cuando vienen. `AgregarAsync`/alta persiste el amarre.
- [ ] **Step 6: Endpoints** — upload lee `entidadTipo`/`entidadId` del form; si llega uno sin el otro → `Results.BadRequest` (mensaje `\uXXXX`); los pasa al alta. GET lee query `entidadTipo`/`entidadId` y los pasa a `ListarAsync`. El DTO meta incluye `entidadTipo`/`entidadId`.
- [ ] **Step 7: Migración** `Inc23DocumentoEntidad` (AddColumn x2 + CreateIndex); snapshot. Sin RLS nuevo.
- [ ] **Step 8: Correr y verificar PASS** + `--filter "FullyQualifiedName~DocumentosTests"` sin romper.
- [ ] **Step 9: Commit.**

### Task 3: Aviso de vencimiento de capacitaciones

**Files:**
- Modify: `backend/src/Gente360.Dominio/Notificaciones/CatalogoTiposNotificacion.cs` (agregar `venc_capacitacion`, espejo de `venc_certificacion` L32)
- Modify: `backend/src/Gente360.Infraestructura/Notificaciones/GeneradorVencimientos.cs` (bloque nuevo tras certificaciones L47-54; `Plantilla` case L167-189)
- Test: `backend/tests/Gente360.Pruebas/Integracion/CapacitacionVencimientoTests.cs` (nuevo, patrón `GeneradorVencimientosTests.cs`)

**Interfaces:**
- Consumes: `Capacitacion.FechaVencimiento` (T1).
- Produces: tipo de notificación `venc_capacitacion`; avisos con `EntidadTipo="capacitacion"`, `EntidadId=<id>.ToString()`, dedup `venc:capacitacion:{id}:{umbral}:{uid}`.

- [ ] **Step 1: Test que falla** `CapacitacionVencimientoTests.cs`: sembrar una capacitación con `FechaVencimiento` dentro de la ventana (p.ej. hoy+15), correr `GeneradorVencimientos.GenerarVencimientosAsync(inst, hoy)` y verificar que se crea una `Notificacion` tipo `venc_capacitacion` para esa fila; y que una con `FechaVencimiento` null NO genera aviso. Seguir `GeneradorVencimientosTests.cs`.
- [ ] **Step 2: Correr y verificar FAIL** `--filter "FullyQualifiedName~CapacitacionVencimientoTests"`.
- [ ] **Step 3: Catálogo** — agregar `venc_capacitacion` a `_todos` (severidad/destinos/canales idénticos a `venc_certificacion`).
- [ ] **Step 4: Generador** — bloque que consulta capacitaciones con `FechaVencimiento` en ventana (umbrales 7/15/30) y emite el aviso con la clave de dedup; `Plantilla` case con título/cuerpo en español (tildes reales en el texto de plantilla si es `.cs` usar `\uXXXX`).
- [ ] **Step 5: Correr y verificar PASS** + `--filter "FullyQualifiedName~GeneradorVencimientosTests"` sin romper.
- [ ] **Step 6: Commit.**

### Task 4: Frontend — fechas en el formulario + adjuntar respaldo por fila

**Files:**
- Modify: `frontend/src/app/features/atestados/atestado-form.ts` (CAMPOS: capacitaciones L55+ agrega `fechaReconocimiento`/`fechaVencimiento` `kind:'date'`; grados agrega `fechaReconocimiento`)
- Modify: `frontend/src/app/core/api/expediente.api.ts` (pasar las fechas nuevas; `subirDocumento` acepta amarre; método `documentosDeEntidad(personaId, tipo, id)`)
- Modify: `frontend/src/app/features/expediente/documento-carga.ts` (+ `.html`) (inputs opcionales `entidadTipo`/`entidadId`, enviarlos en el FormData)
- Modify: la vista que lista atestados (donde se muestran las filas) para agregar acción "adjuntar respaldo" + lista de respaldos + mostrar vencimiento (seguir `documentos-ingreso.ts`)
- Test: specs Vitest junto a los componentes tocados

**Interfaces:**
- Consumes: endpoints de T1 (fechas en alta/listado) y T2 (upload con amarre + `GET ...?entidadTipo=&entidadId=`).

- [ ] **Step 1: Specs que fallan** — `atestado-form.spec.ts`: el formulario de capacitación incluye los controles de fecha nuevos y los envía. `documento-carga.spec.ts`: cuando recibe `entidadTipo`/`entidadId`, los agrega al FormData.
- [ ] **Step 2: Correr y verificar FAIL** (Vitest, archivos tocados).
- [ ] **Step 3: Implementar** los campos de fecha en `atestado-form.ts` (usando el estilo de `certificaciones`), el amarre en `documento-carga.ts`/`expediente.api.ts`, y la UI de respaldos por fila + indicador de vencimiento.
- [ ] **Step 4: Correr y verificar PASS** los specs tocados, uno por archivo.
- [ ] **Step 5:** `ng build --configuration development` (el build de producción requiere inlining de fuentes con internet).
- [ ] **Step 6: Commit.**

## Self-review
- Cobertura spec: goal 1→T1, goal 2→T2, goal 3→T3, goal 4→T4. ✓
- Tipos consistentes: `FechaReconocimiento`/`FechaVencimiento` (DateOnly?) y `EntidadTipo`(string?)/`EntidadId`(long?) iguales en dominio, DTO, EF, repo y tests. ✓
- Review Focus: par a medias→T2 s1(b)/s6; RLS→T2 s1(c); vencimiento sin fecha→T3 s1; dedup→T3; fechas incoherentes→T1 s1(c)/s5. ✓
- Proporción: plan más corto que el código; pasos deciden una cosa cada uno. ✓
