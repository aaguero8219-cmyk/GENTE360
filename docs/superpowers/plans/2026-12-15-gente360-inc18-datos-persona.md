# Incremento 18 — Ampliación de datos de la persona · Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Incorporar al expediente datos de la persona hoy ausentes (estado civil, nacionalidad, sexo, foto, dependientes/carga familiar y condición de discapacidad Ley 7600), como datos de primera clase, consultables, con la discapacidad tratada como dato sensible.

**Architecture:** Backend .NET 10 Minimal API + EF Core (Postgres + RLS por institución). Se agregan 3 columnas a `persona`, dos tablas nuevas (`dependiente_familiar`, `condicion_discapacidad`), se reusa el módulo de Documentos para la foto (tipo asegurado en runtime) y se cierra una fuga de confidencialidad en la descarga genérica de documentos. Los campos simples y los dependientes se editan por el autoservicio existente (solicitud → bandeja RRHH → `ActualizarDatosAsync`); la discapacidad se gestiona solo por RRHH con permisos propios. Frontend Angular standalone + signals + OnPush.

**Tech Stack:** C# .NET 10, EF Core/Npgsql, Postgres 17, xUnit + Testcontainers; Angular 22 standalone/signals.

**Spec:** `docs/superpowers/specs/2026-12-14-gente360-inc18-datos-persona-design.md`

## Global Constraints
- EF Core **migraciones** (no EnsureCreated). Un cambio de esquema = una migración. Para este incremento: una sola migración `Inc18DatosPersona`.
- Toda tabla nueva: `institucion_id bigint`, política RLS `aislamiento_institucion`, `GRANT SELECT,INSERT,UPDATE,DELETE ... TO gente360_app`, AK `(id, institucion_id)`, FK compuesta a `persona (id, institucion_id)` con `onDelete: Restrict`. Patrón exacto en `20261213021334_VacacionesPeriodos.cs` (RLS block líneas 302-308).
- Permisos nuevos sembrados en la migración: `INSERT INTO permiso (recurso, accion) VALUES ('discapacidad','ver'),('discapacidad','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;` y `Down` los borra (de `rol_permiso` y `permiso`).
- Strings de C# y templates Angular: **entidades Unicode** (`\u00f3`, `\u00f1`), no tildes directas. Los `.md` sí llevan tildes.
- Autorización `IAutorizacion.Puede(actor, recurso, accion)` (admin hace bypass); **alcance de población** con falla cerrada (fuera de alcance = 404) vía `AlcanceHelper.PersonaVisibleAsync`/`EnAlcanceAsync`; separación de deberes en aprobación (no aprobar la propia solicitud).
- Escrituras a la **bitácora** en la misma transacción que el cambio (patrón de `PersonaRepositorio`).
- Frontend: signals + `ChangeDetectionStrategy.OnPush`; binding `[ngModel]="x()" (ngModelChange)="x.set($event)"`, **nunca** `[(ngModel)]`. Tope duro **12KB de CSS por componente** en build de producción.
- Valores cerrados simples como **constantes validadas en servidor** (patrón `NivelConfidencialidad`), no catálogos de BD.

## Review Focus
- **Fuga del dictamen de discapacidad por la ruta genérica de documentos:** `GET /personas/{id}/documentos` y `/documentos/{docId}` hoy NO filtran por confidencialidad; sin el gate, cualquier `personas.ver` baja el dictamen. Cubierto en Task 6 (actor con `personas.ver` sin `discapacidad.ver` recibe 404 para un doc confidencial).
- **Materialización de dependientes:** aprobar una solicitud debe reemplazar el conjunto activo por **baja lógica** (no borrar, no duplicar); aprobar dos veces o con lista vacía no debe perder historial ni dejar filas colgadas. Cubierto en Task 2.
- **Validación de constantes:** `estado_civil`/`sexo`/`parentesco`/`tipo` de discapacidad fuera del conjunto válido → 422, no se persiste. Cubierto en Tasks 3 y 5.
- **Snapshot de valores anteriores:** `ValoresAnterioresJson` debe incluir los campos nuevos y los dependientes, o el comparativo de la bandeja RRHH miente. Cubierto en Task 3.
- **Aislamiento RLS de las tablas nuevas:** una persona de otra institución no es visible (404) y las filas no cruzan institución. Cubierto en Task 1.

---

## Task 1: Esquema — columnas de persona, entidades nuevas, constantes y migración

**Files:**
- Modify: `backend/src/Gente360.Dominio/Expediente/Persona.cs` (add `EstadoCivil`, `Nacionalidad`, `Sexo`)
- Create: `backend/src/Gente360.Dominio/Expediente/CatalogosPersona.cs` (constantes `EstadoCivil`, `Sexo`, `Parentesco`, `TipoDiscapacidad`)
- Create: `backend/src/Gente360.Dominio/Expediente/DependienteFamiliar.cs`
- Create: `backend/src/Gente360.Dominio/Expediente/CondicionDiscapacidad.cs`
- Modify: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs` (mapeo de las 3 columnas + 2 tablas, en `ConfigurarExpediente`)
- Create: `backend/src/Gente360.Infraestructura/Migraciones/<ts>_Inc18DatosPersona.cs` (vía `dotnet ef migrations add`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DatosPersonaEsquemaTests.cs`

**Interfaces:**
- Produces: `Persona.EstadoCivil/Nacionalidad/Sexo : string?`; entidades `DependienteFamiliar { long Id; long InstitucionId; long PersonaId; string Nombre; string TipoIdentificacion; string NumeroIdentificacion; string Parentesco; DateOnly? FechaNacimiento; bool EsCargaFamiliar; bool TieneDiscapacidad; bool Activo; DateTimeOffset? FechaBaja; long? CreadoPor; DateTimeOffset FechaCreacion; }` y `CondicionDiscapacidad { long Id; long InstitucionId; long PersonaId; bool TieneDiscapacidad; string? Tipo; string? Descripcion; string? AjustesRazonables; long? DocumentoDictamenId; string Confidencialidad; long? RegistradoPor; DateTimeOffset FechaRegistro; long? ActualizadoPor; DateTimeOffset FechaActualizacion; }`; constantes con `Validos` list (patrón `NivelConfidencialidad`): `EstadoCivil` = soltero|casado|union_libre|divorciado|viudo|separado; `Sexo` = femenino|masculino|no_indica; `Parentesco` = hijo|conyuge|padre|madre|otro; `TipoDiscapacidad` = fisica|visual|auditiva|cognitiva|psicosocial|multiple|otra.

- [ ] **Step 1: Write the failing test** `DatosPersonaEsquemaTests.cs` (clase `(PostgresFixture pg) : IClassFixture<PostgresFixture>`), con tres `[Fact]`:
  - `Persona_persiste_estado_civil_nacionalidad_sexo`: con `DatosTenant.Admin()` crea inst+persona, setea los 3 campos, guarda, relee → iguales.
  - `Dependiente_y_condicion_se_insertan_y_leen_bajo_rls`: inserta un `DependienteFamiliar` y una `CondicionDiscapacidad` para la persona (contexto app con institución fijada), relee por institución.
  - `Tablas_nuevas_aisladas_por_institucion`: fila creada en inst A no aparece al consultar con el contexto de inst B.
- [ ] **Step 2: Run to verify it fails** — `cd backend && dotnet test --filter DatosPersonaEsquemaTests`. Expected: FAIL (tipos/tablas no existen).
- [ ] **Step 3: Implement** entidades + constantes + columnas en `Persona` + mapeo en `Gente360DbContext.ConfigurarExpediente` (jsonb no aplica; `estado_civil varchar(20)`, `nacionalidad varchar(100)`, `sexo varchar(20)`; tablas `dependiente_familiar` y `condicion_discapacidad` con `UseIdentityAlwaysColumn`, AK `(Id,InstitucionId)`, FK compuesta a persona, índice `(InstitucionId,PersonaId)`; `condicion_discapacidad` índice único `(InstitucionId,PersonaId)`).
- [ ] **Step 4: Generate migration** — `dotnet ef migrations add Inc18DatosPersona -p src/Gente360.Infraestructura -s src/Gente360.Api` (ver `docs/despliegue-*.md` para la invocación exacta). Editar el `Up` para añadir el bloque RLS/GRANT (copiar de `VacacionesPeriodos.cs` 302-308) sobre ambas tablas y el `INSERT ... permiso ... ON CONFLICT`. `Down` revierte columnas, tablas y permisos. Regenerar snapshot (lo hace `ef migrations add`).
- [ ] **Step 5: Run to verify pass** — `dotnet test --filter DatosPersonaEsquemaTests`. Expected: PASS (la migración corre en `PostgresFixture.MigrateAsync`).
- [ ] **Step 6: Commit** — `feat(inc18): esquema de datos de persona (columnas + dependientes + discapacidad)`

## Task 2: Dependientes — repositorio + materialización en el apply de datos

**Files:**
- Create: `backend/src/Gente360.Dominio/Expediente/IDependienteFamiliarRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Expediente/DependienteFamiliarRepositorio.cs`
- Modify: `backend/src/Gente360.Dominio/Expediente/Actualizaciones/CambiosDatos.cs` (añadir `EstadoCivil`, `Nacionalidad`, `Sexo`, `Dependientes` + record `DependienteDatos`)
- Modify: `backend/src/Gente360.Infraestructura/Expediente/PersonaRepositorio.cs` (apply block + `Instantanea`)
- Modify: `backend/src/Gente360.Api/Program.cs` o módulo de DI donde se registran repos (registrar el nuevo repo)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DependientesActualizacionTests.cs`

**Interfaces:**
- Consumes: `CambiosDatos` (Task 1 constantes).
- Produces: `IDependienteFamiliarRepositorio { Task<IReadOnlyList<DependienteFamiliar>> ListarActivosAsync(long inst, long personaId, CancellationToken ct=default); Task ReemplazarConjuntoAsync(long inst, long personaId, IReadOnlyList<DependienteFamiliar> nuevos, long actorId, CancellationToken ct=default); }`. `ReemplazarConjuntoAsync`: en transacción, marca los activos actuales `Activo=false, FechaBaja=now`, inserta los nuevos (`Activo=true`), escribe bitácora `"dependientes_actualizados"`. Record `DependienteDatos(string Nombre, string TipoIdentificacion, string NumeroIdentificacion, string Parentesco, DateOnly? FechaNacimiento, bool EsCargaFamiliar, bool TieneDiscapacidad)`. `CambiosDatos` suma `string? EstadoCivil, string? Nacionalidad, string? Sexo, IReadOnlyList<DependienteDatos>? Dependientes`.

- [ ] **Step 1: Write the failing test** `DependientesActualizacionTests.cs`:
  - `Aprobar_solicitud_aplica_campos_simples`: solicitud con EstadoCivil/Nacionalidad/Sexo nuevos → tras `ActualizarDatosAsync`, persona refleja los tres.
  - `Reemplazar_dependientes_hace_baja_logica`: persona con 2 dependientes activos; reemplazo con 1 → quedan 1 activo + 2 con `Activo=false` y `FechaBaja` no nula (historial conservado).
  - `Reemplazo_con_lista_vacia_da_de_baja_todos`.
- [ ] **Step 2: Run to verify it fails** — `dotnet test --filter DependientesActualizacionTests`. Expected: FAIL.
- [ ] **Step 3: Implement** el repo + extender `CambiosDatos`; en `PersonaRepositorio.ActualizarDatosAsync` aplicar los 3 campos simples (si `is not null`), extender `Instantanea` con ellos, y si `cambios.Dependientes is not null` llamar `ReemplazarConjuntoAsync` dentro de la misma operación. Registrar el repo en DI.
- [ ] **Step 4: Run to verify pass** — `dotnet test --filter DependientesActualizacionTests`. Expected: PASS.
- [ ] **Step 5: Commit** — `feat(inc18): dependientes con baja logica y apply de datos nuevos`

## Task 3: Autoservicio — validación, snapshot de valores anteriores y bandeja

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/MisActualizacionesEndpoints.cs` (`Validar`, snapshot `ValoresAnterioresJson`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/AutoservicioDatosNuevosTests.cs`

**Interfaces:**
- Consumes: `CambiosDatos` extendido (Task 2). Snapshot actual en líneas 43-48.

- [ ] **Step 1: Write the failing test** `AutoservicioDatosNuevosTests.cs` (vía HTTP con `DatosTenant.Cliente` para el funcionario dueño):
  - `Solicitud_valida_campos_nuevos`: POST `/me/actualizaciones` con `estadoCivil` inválido → 422; con válidos → 201/200.
  - `Snapshot_incluye_campos_nuevos_y_dependientes`: tras solicitar, el `valoresAnteriores` del Dto incluye estadoCivil/nacionalidad/sexo y los dependientes previos.
- [ ] **Step 2: Run to verify it fails** — `dotnet test --filter AutoservicioDatosNuevosTests`. Expected: FAIL.
- [ ] **Step 3: Implement** extender `Validar` (constantes válidas, límites de longitud; parentesco válido; identificación de dependiente no vacía) y el objeto snapshot (líneas 43-48) para incluir los 3 campos + los dependientes activos actuales (leídos del repo del Task 2).
- [ ] **Step 4: Run to verify pass** — Expected: PASS.
- [ ] **Step 5: Commit** — `feat(inc18): autoservicio valida y fotografia los datos nuevos`

## Task 4: DTOs de persona (ficha, expediente 360, mi-persona)

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/PersonasEndpoints.cs` (`PersonaDto`, `Dto`, `PersonaAlta`, `Validar`)
- Modify: `backend/src/Gente360.Dominio/Expediente/ExpedienteResumen.cs` (`ResumenPersona`)
- Modify: `backend/src/Gente360.Infraestructura/Expediente/ExpedienteConsulta.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/MiExpedienteEndpoints.cs` (`MiPersonaDto`)
- Test: `backend/tests/Gente360.Pruebas/Integracion/PersonaDtosDatosNuevosTests.cs`

**Interfaces:**
- Produces: `PersonaDto` + `ResumenPersona` + `MiPersonaDto` suman `estadoCivil`, `nacionalidad`, `sexo`; `PersonaAlta`/`Validar` aceptan y validan los 3 al crear.

- [ ] **Step 1: Write the failing test** `PersonaDtosDatosNuevosTests.cs`:
  - `Get_persona_devuelve_campos_nuevos`: alta con estadoCivil/nacionalidad/sexo → `GET /personas/{id}` los devuelve.
  - `Alta_rechaza_sexo_invalido` → 422.
  - `Expediente_resumen_incluye_campos_nuevos`.
- [ ] **Step 2: Run to verify it fails** — Expected: FAIL.
- [ ] **Step 3: Implement** extender los records DTO + proyecciones `Dto(Persona)` + `ExpedienteConsulta.ObtenerResumenAsync` + `Validar` de alta.
- [ ] **Step 4: Run to verify pass** — Expected: PASS.
- [ ] **Step 5: Commit** — `feat(inc18): DTOs de persona exponen los datos nuevos`

## Task 5: Condición de discapacidad — repositorio y endpoints protegidos

**Files:**
- Create: `backend/src/Gente360.Dominio/Expediente/ICondicionDiscapacidadRepositorio.cs`
- Create: `backend/src/Gente360.Infraestructura/Expediente/CondicionDiscapacidadRepositorio.cs`
- Create: `backend/src/Gente360.Api/Endpoints/DiscapacidadEndpoints.cs`
- Modify: `backend/src/Gente360.Api/Endpoints/MiExpedienteEndpoints.cs` (GET solo-lectura de la propia)
- Modify: registro de endpoints + DI
- Test: `backend/tests/Gente360.Pruebas/Integracion/DiscapacidadTests.cs`

**Interfaces:**
- Produces: `ICondicionDiscapacidadRepositorio { Task<CondicionDiscapacidad?> ObtenerDePersonaAsync(long inst, long personaId, CancellationToken ct=default); Task GuardarAsync(long inst, CondicionDiscapacidad c, long actorId, CancellationToken ct=default); }` (upsert de la única fila; bitácora `"discapacidad_actualizada"`). Endpoints: `GET /personas/{id}/discapacidad` (requiere `discapacidad.ver` + alcance), `PUT /personas/{id}/discapacidad` (requiere `discapacidad.gestionar` + alcance), `GET /me/discapacidad` (la propia, solo lectura). El `PUT` valida `Tipo` contra `TipoDiscapacidad.Validos`.

- [ ] **Step 1: Write the failing test** `DiscapacidadTests.cs`:
  - `Gestionar_guarda_y_ver_lee`: usuario con `discapacidad.gestionar` hace PUT; usuario con `discapacidad.ver` hace GET y lo ve.
  - `Sin_permiso_no_ve`: usuario con `personas.ver` pero sin `discapacidad.ver` → 403/404 en GET.
  - `Dueno_ve_la_suya`: el funcionario dueño (`/me/discapacidad`) la ve en lectura.
  - `Tipo_invalido_422`.
  - `Fuera_de_alcance_404` (persona de otra unidad/institución).
- [ ] **Step 2: Run to verify it fails** — Expected: FAIL.
- [ ] **Step 3: Implement** repo + endpoints con los gates (`IAutorizacion.Puede` + `AlcanceHelper`), DI y registro.
- [ ] **Step 4: Run to verify pass** — Expected: PASS.
- [ ] **Step 5: Commit** — `feat(inc18): condicion de discapacidad (Ley 7600) protegida`

## Task 6: Confidencialidad en la descarga genérica de documentos

**Files:**
- Modify: `backend/src/Gente360.Api/Endpoints/DocumentosEndpoints.cs` (list 29-37, download 39-47)
- Test: `backend/tests/Gente360.Pruebas/Integracion/DocumentosConfidencialidadTests.cs`

**Interfaces:**
- Consumes: `NivelConfidencialidad`, `IAutorizacion`. Regla: en la lista y la descarga genéricas, un documento con `Confidencialidad != Normal` solo se incluye/entrega si el actor tiene `discapacidad.ver` (única clearance de confidenciales en este incremento); sin ella, se excluye de la lista y la descarga responde 404.

- [ ] **Step 1: Write the failing test** `DocumentosConfidencialidadTests.cs`:
  - `Confidencial_oculto_sin_clearance`: doc `confidencial`; actor con `personas.ver` sin `discapacidad.ver` → no aparece en `GET /personas/{id}/documentos` y su descarga da 404.
  - `Confidencial_visible_con_clearance`: mismo doc, actor con `discapacidad.ver` → aparece y descarga 200.
  - `Normal_siempre_visible`.
- [ ] **Step 2: Run to verify it fails** — Expected: FAIL (hoy no filtra).
- [ ] **Step 3: Implement** el gate en list (filtrar) y download (404 si no-normal sin clearance).
- [ ] **Step 4: Run to verify pass** — Expected: PASS.
- [ ] **Step 5: Commit** — `fix(inc18): la descarga generica de documentos respeta la confidencialidad`

## Task 7: Foto — tipo documental asegurado y endpoints

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Expediente/TiposDocumentalesPersona.cs` (patrón `TiposDocumentalesFirma.AsegurarAsync`, código `"foto-persona"`)
- Create/Modify: `backend/src/Gente360.Api/Endpoints/FotoPersonaEndpoints.cs` (o dentro de PersonasEndpoints)
- Modify: `backend/src/Gente360.Api/Endpoints/PersonasEndpoints.cs` + `ExpedienteResumen`/`ExpedienteConsulta` (exponer `fotoUrl`/indicador de foto)
- Modify: `backend/src/Gente360.Infraestructura/Semilla/Sembrador.cs` (asegurar el tipo en la institución demo)
- Test: `backend/tests/Gente360.Pruebas/Integracion/FotoPersonaTests.cs`

**Interfaces:**
- Produces: `TiposDocumentalesPersona.AsegurarAsync(Gente360DbContext db, long inst, CancellationToken ct=default) -> Task<long>` (idéntico en forma a `TiposDocumentalesFirma.AsegurarAsync`). Endpoints `POST /personas/{id}/foto` (multipart, resuelve el tipoId server-side vía AsegurarAsync, guarda `Documento` confidencialidad `normal`), `GET /personas/{id}/foto` (stream autenticado del último activo), `GET /me/foto`. DTO de persona/expediente suma `fotoUrl` (ruta del endpoint, no URL pública).

- [ ] **Step 1: Write the failing test** `FotoPersonaTests.cs`:
  - `Subir_y_obtener_foto`: POST multipart → GET `/personas/{id}/foto` 200 con el contenido.
  - `Tipo_foto_se_asegura_una_sola_vez` (idempotente).
  - `Foto_es_normal_y_visible_para_el_dueno` (`/me/foto`).
- [ ] **Step 2: Run to verify it fails** — Expected: FAIL.
- [ ] **Step 3: Implement** helper AsegurarAsync + endpoints + `fotoUrl` en DTOs + seed demo.
- [ ] **Step 4: Run to verify pass** — Expected: PASS.
- [ ] **Step 5: Commit** — `feat(inc18): fotografia de la persona via documentos`

## Task 8: Frontend — ficha de persona (datos nuevos, foto, dependientes, discapacidad)

**Files:**
- Modify: `frontend/src/app/core/api/personas.api.ts` (interfaces `Persona`, `PersonaAlta`)
- Modify: `frontend/src/app/core/api/expediente.api.ts` (interfaces + `fotoUrl`, `dependientes`, `discapacidad`; acción subir foto)
- Modify: `frontend/src/app/features/personas/persona-form.ts` (+ `.html`)
- Modify: `frontend/src/app/features/expediente/expediente.ts` (+ `.html`) — foto en cabecera, sección Dependientes, sección Discapacidad (gated por `discapacidad.ver`)
- Create: componente de carga de foto (referencia: `features/expediente/documento-carga.ts`)

**Interfaces:** consume los endpoints de Tasks 4/5/7. Permisos client-side vía `inject(Autorizacion).tienePermiso('discapacidad.ver'/'discapacidad.gestionar')`.

- [ ] **Step 1: Implement** extensiones de interfaces + inputs del formulario (estado civil/nacionalidad/sexo con `[ngModel]`+`(ngModelChange)`), cabecera con foto, sección Dependientes (lista con alta/baja usando el patrón signal `agregar/quitar/editar`), sección Discapacidad visible solo con permiso y con distintivo "Confidencial".
- [ ] **Step 2: Verify** — `cd frontend && npx ng build` (debe pasar, incluido el tope de 12KB CSS/componente). Luego verificación en preview: la ficha muestra los campos, la foto, los dependientes; la sección Discapacidad no aparece sin permiso.
- [ ] **Step 3: Commit** — `feat(inc18): ficha de persona muestra datos nuevos, foto, dependientes y discapacidad`

## Task 9: Frontend — autoservicio (mis-datos) con campos nuevos y dependientes

**Files:**
- Modify: `frontend/src/app/core/api/actualizaciones.api.ts` (interface `CambiosDatos` + `camel()` para los campos nuevos del snapshot)
- Modify: `frontend/src/app/features/actualizaciones/mis-datos.ts` (+ `.html`) — `BorradorDatos` + `construirCambios`
- Modify: `frontend/src/app/features/actualizaciones/diff-actualizacion.ts` (filas del comparativo para los campos nuevos y dependientes)
- Modify: `frontend/src/app/features/mi-expediente/mi-expediente.ts` (ver discapacidad propia en lectura)

**Interfaces:** consume `/me/actualizaciones` (Task 3) y `/me/discapacidad` (Task 5).

- [ ] **Step 1: Implement** extender `BorradorDatos`/`construirCambios` con estado civil/nacionalidad/sexo y editor de dependientes (patrón signals de contactos/beneficiarios); `filasDiff` para los nuevos; normalización `camel()` de los campos nuevos del snapshot; discapacidad propia en solo lectura en mi-expediente.
- [ ] **Step 2: Verify** — `npx ng build` pasa; en preview: el funcionario propone cambios de los campos nuevos y sus dependientes; el comparativo (suyo y en la bandeja RRHH) los muestra; ve su discapacidad en lectura.
- [ ] **Step 3: Commit** — `feat(inc18): autoservicio edita datos nuevos y dependientes`

---

## Notas de ejecución
- Todo el backend en TDD con `dotnet test --filter <Clase>` desde `C:\PROYECTO\GENTE360\backend`; detener `IFAM.GRH.Api.exe`/el backend en ejecución no aplica aquí (proyecto distinto), pero sí liberar el puerto si el backend de QA está corriendo contra el mismo build.
- El frontend no tiene arnés de pruebas unitarias en el repo; su verificación es `ng build` (prod) + revisión en preview, no TDD.
- Una sola migración (`Inc18DatosPersona`, Task 1); las tareas siguientes no tocan el esquema.
- Rama/worktree: cortar desde el tip actual de `docs/estudio-expediente-electronico` para que el spec y este plan viajen con la implementación (se decide al elegir método de ejecución).
