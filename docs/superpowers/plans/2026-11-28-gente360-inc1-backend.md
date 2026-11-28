# Gente 360 — Incremento 1 · Plan de implementación del BACKEND

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Entregar la API .NET 10 de la columna vertebral de Gente 360 — multiinstitución con aislamiento verificado, kernel de seguridad (auth local + MFA, roles/permisos, bitácora), y el Expediente electrónico (personas, nombramientos con vigencia, atestados, antigüedad, documento mínimo) — probada de punta a punta.

**Architecture:** Monorepo nuevo en `C:\PROYECTO\GENTE360`, solución .NET 10 en `backend/` con cuatro proyectos (Api · Dominio · Infraestructura · Pruebas). EF Core 10 sobre **Npgsql**; esquema por migraciones. Aislamiento multiinstitución en tres capas: claim de institución en el JWT → **RLS nativa de Postgres** (variable de sesión `app.institucion_id` fijada por un interceptor de conexión) → alcance explícito en repositorios (sin *global query filter* de EF). Dominio puro en `Dominio`; EF y servicios externos en `Infraestructura`; endpoints Minimal API en `Api`.

**Tech Stack:** .NET 10 (net10.0, implicit usings, nullable enabled) · EF Core 10 + Npgsql · PostgreSQL 16 · Minimal API · JwtBearer · BCrypt.Net-Next · Otp.NET (TOTP) · FluentValidation · xUnit + Testcontainers.PostgreSql (pruebas de integración contra un Postgres real, obligatorio para probar RLS) · Swashbuckle (OpenAPI 3).

**Spec:** `docs/spec/requerimientos-historias-usuario.md` (autoridad de campos/estados/criterios) y `docs/superpowers/specs/2026-11-28-gente360-fundacion-design.md` (este incremento, decisiones §11). Estructura y convenciones del kernel IFAM: tomar como referencia `C:\PROYECTO\GESPRO` (mismo stack IFAM, pero SqlServer; aquí se porta a Npgsql).

## Global Constraints

- **Plataforma:** net10.0, `ImplicitUsings=enable`, `Nullable=enable`. EF Core y Npgsql 10.x.
- **Encoding:** en strings de C# **no** usar tildes ni ñ directas; usar entidades Unicode (`\u00f3`, `\u00f1`, etc.). En `.json`/`.md`, tildes reales.
- **Seguridad:** consultas parametrizadas exclusivamente (EF/Npgsql ya lo hace; nunca SQL por concatenación). Secretos en **user-secrets**/variables de entorno, nunca en el repo. Contraseñas con BCrypt. TLS/`SSL Mode` en la cadena de conexión productiva.
- **Aislamiento:** toda tabla con datos de institución lleva `institucion_id` y una `POLICY` de RLS; la app se conecta con un rol **no-propietario, sin `BYPASSRLS`** (decisión §11-G). Ningún endpoint confía solo en la RLS: filtra también explícitamente por institución.
- **Effective dating:** toda entidad histórica (nombramiento, asignaciones) con `vigencia_desde`/`vigencia_hasta`; ninguna actualización destruye el valor anterior (RNF-DAT-02).
- **Naming BD:** `snake_case` para tablas y columnas; claves técnicas `bigint` (identidad) salvo donde el dominio pida clave natural.
- **Identidad de persona:** `numero_identificacion` único **por institución** (decisión §11-A). El reingreso reabre el mismo expediente, nunca duplica.
- **Nombramientos:** uno vigente a la vez por persona, sin solapamiento (decisión §11-F).
- **Commits:** frecuentes, uno por tarea como mínimo; mensaje en español, estilo `feat(area): ...` / `test(area): ...`.

## Review Focus

Entradas/condiciones que el spec implica y que ninguna prueba de tarea ejercita por defecto, las cinco más peligrosas primero. Cada una tiene su prueba añadida en la tarea dueña.

1. **Fuga entre instituciones** con un endpoint que *olvida* filtrar: la RLS debe seguir impidiéndola. → Suite de no-fuga, Tarea 12 (y prueba de RLS cruda en Tarea 2).
2. **Conexión del pool con la variable de sesión de una petición anterior:** al reutilizar una conexión del pool, `app.institucion_id` debe resetearse, o una institución vería datos de otra. → Tarea 2, prueba que reutiliza conexión entre dos tenants.
3. **Identificación duplicada por reingreso:** registrar a una persona cuya identificación ya existe (activa o pasiva) en la institución debe reabrir/rechazar, nunca crear un segundo expediente. → Tarea 7.
4. **Nombramiento solapado:** insertar un nombramiento cuya vigencia se cruza con otro de la misma persona debe rechazarse. → Tarea 8.
5. **Antigüedad con licencia sin goce:** el cálculo debe descontar los días no computables; sin la licencia da un valor y con ella otro. → Tarea 10.

---

## File Structure

```
backend/
  Gente360.sln
  src/
    Gente360.Api/            # Minimal API: endpoints, auth, DI, Program.cs
    Gente360.Dominio/        # entidades, enums, reglas puras (antiguedad, estados), interfaces de repos/servicios
    Gente360.Infraestructura/# EF DbContext, migraciones, repositorios, RLS interceptor, almacenamiento objetos, correo
  tests/
    Gente360.Pruebas/        # xUnit: unitarias (Dominio) + integracion (Testcontainers Postgres)
database/
  seed/                      # script de semilla idempotente (catalogos + institucion demo)
```

Responsabilidades: `Dominio` no referencia EF ni Npgsql (reglas puras y contratos). `Infraestructura` implementa los contratos. `Api` solo orquesta (endpoints finos → servicios). Archivos enfocados: una entidad/servicio por archivo.

---

### Task 1: Scaffolding de la solución y arranque

**Files:**
- Create: `backend/Gente360.sln`, `backend/src/Gente360.Api/Gente360.Api.csproj` (+ `Program.cs`), `backend/src/Gente360.Dominio/Gente360.Dominio.csproj`, `backend/src/Gente360.Infraestructura/Gente360.Infraestructura.csproj`, `backend/tests/Gente360.Pruebas/Gente360.Pruebas.csproj`
- Create: `backend/src/Gente360.Api/appsettings.json` (solo placeholders), `.gitignore`, `backend/Directory.Build.props` (net10.0, Nullable, ImplicitUsings)
- Test: `backend/tests/Gente360.Pruebas/Arranque/SaludTests.cs`

**Interfaces:**
- Produces: endpoint `GET /salud` → `200 { "estado": "ok" }`. `WebApplicationFactory<Program>` utilizable por las pruebas (clase `Program` pública/partial).

- [ ] **Step 1: Write the failing test** — `SaludTests.Salud_responde_ok` usa `WebApplicationFactory<Program>`, hace `GET /salud`, afirma `200` y cuerpo con `estado == "ok"`.
- [ ] **Step 2: Run** `dotnet test --filter Salud_responde_ok` → FAIL (no compila / no existe Program).
- [ ] **Step 3:** Crear la solución y los 4 proyectos con sus referencias (`Api`→`Dominio`,`Infraestructura`; `Infraestructura`→`Dominio`; `Pruebas`→`Api`,`Dominio`,`Infraestructura`). Añadir paquetes base (EF Core, Npgsql, Swashbuckle, xUnit, Microsoft.AspNetCore.Mvc.Testing, Testcontainers.PostgreSql). En `Program.cs`, mapear `GET /salud`. Añadir `public partial class Program;`.
- [ ] **Step 4: Run** `dotnet build` y `dotnet test --filter Salud_responde_ok` → PASS.
- [ ] **Step 5: Commit** `feat(scaffolding): solucion .NET 10 con 4 proyectos y endpoint de salud`.

---

### Task 2: DbContext, primera migración y RLS (aislamiento de base)

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`, `.../Persistencia/InstitucionConnectionInterceptor.cs`, `.../Persistencia/IContextoInstitucion.cs` (en Dominio)
- Create: migración inicial `.../Migraciones/*_Inicial.cs` + SQL de RLS (rol de app, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY`) aplicado en la migración
- Test: `backend/tests/Gente360.Pruebas/Integracion/RlsTests.cs`, helper `Integracion/PostgresFixture.cs` (Testcontainers)

**Interfaces:**
- Consumes: nada.
- Produces: `IContextoInstitucion { long? InstitucionId { get; } }` (en `Dominio`), `Gente360DbContext`, y el interceptor que ejecuta `SET app.institucion_id = @id` (o `RESET`) al abrir cada conexión. `PostgresFixture` que arranca un contenedor Postgres, aplica migraciones y expone cadenas de conexión para el **rol de app** (sin BYPASSRLS).

- [ ] **Step 1: Write the failing tests** en `RlsTests`:
  - `Rls_oculta_filas_de_otra_institucion`: inserta una fila de prueba (tabla `institucion_demo_rls` con `institucion_id`) para A y otra para B; con contexto=A, la consulta devuelve solo la fila de A.
  - `Rls_resetea_variable_entre_conexiones_del_pool`: ejecuta como A, devuelve la conexión al pool, ejecuta como B y afirma que **no** aparecen filas de A (cubre Review Focus #2).
- [ ] **Step 2: Run** `dotnet test --filter RlsTests` → FAIL.
- [ ] **Step 3:** Implementar `Gente360DbContext` + el interceptor que fija/resetea `app.institucion_id` por conexión. Crear la migración inicial con una tabla mínima para la prueba, habilitar RLS y la `POLICY` `USING (institucion_id = current_setting('app.institucion_id')::bigint)`. Crear el **rol de app no-propietario sin BYPASSRLS** y conceder privilegios mínimos en la migración. `PostgresFixture` conecta con ese rol.
- [ ] **Step 4: Run** `dotnet test --filter RlsTests` → PASS.
- [ ] **Step 5: Commit** `feat(persistencia): DbContext Npgsql, migraciones y RLS por institucion con rol de minimo privilegio`.

---

### Task 3: Institución y resolución de tenant

**Files:**
- Create: `Dominio/Instituciones/Institucion.cs` (+ enum `TipoInstitucion { Publico, Privado }`), `Dominio/Instituciones/IInstitucionRepositorio.cs`
- Create: `Infraestructura/Instituciones/InstitucionRepositorio.cs`, `Api/Endpoints/InstitucionesEndpoints.cs`, `Api/Middleware/ResolucionInstitucionMiddleware.cs`
- Modify: migración para la tabla `institucion` (global, sin `institucion_id`; **sin** RLS)
- Test: `tests/.../Integracion/InstitucionesTests.cs`

**Interfaces:**
- Consumes: `Gente360DbContext`, `IContextoInstitucion` (T2).
- Produces: `Institucion { long Id; string Nombre; TipoInstitucion Tipo; string PaqueteNormativo; string TerminologiaJson; string MarcaJson; string ModulosJson; }`. Endpoints **solo para admin de plataforma**: `POST /plataforma/instituciones` (crea) y `GET /plataforma/instituciones` (lista). Middleware que lee el claim `institucion_id` del JWT y lo expone vía `IContextoInstitucion` (null para admin de plataforma).

- [ ] **Step 1: Write the failing tests:** `Admin_plataforma_crea_y_lista_instituciones` (crea IFAM demo, aparece en el listado); `Institucion_no_admin_plataforma_recibe_403` (un token de institución no accede a `/plataforma/instituciones`).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidad + repositorio + endpoints + middleware de resolución. (La autorización real de plataforma se afina en T4/T5; aquí basta el chequeo del claim.)
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(instituciones): alta/listado por admin de plataforma y resolucion de tenant`.

---

### Task 4: Kernel — usuarios, roles, permisos, bitácora

**Files:**
- Create en `Dominio/Seguridad/`: `Usuario.cs`, `Rol.cs`, `Permiso.cs`, `UsuarioRol.cs`, `RolPermiso.cs`, `Bitacora.cs`, `IBitacoraServicio.cs`, `IAutorizacion.cs`
- Create en `Infraestructura/Seguridad/`: `BitacoraServicio.cs` (solo INSERT), `AutorizacionServicio.cs`, `HashContrasena.cs` (BCrypt)
- Modify: migración para `usuario`, `rol`, `permiso`, `usuario_rol`, `rol_permiso`, `bitacora` (con RLS por institución salvo donde aplique a plataforma) + `GRANT` de solo INSERT sobre `bitacora` al rol de app
- Test: `tests/.../Integracion/BitacoraTests.cs`, `tests/.../Unidad/AutorizacionTests.cs`

**Interfaces:**
- Consumes: T2, T3.
- Produces: `IBitacoraServicio.Registrar(accion, entidad, entidadId, valorAnterior?)` → inserta; `IAutorizacion.Puede(usuario, recurso, accion)` con bypass de admin de institución (dentro de su institución) y admin de plataforma (global). `HashContrasena.Hash/Verificar`. Permiso identificado por `recurso.accion` (p. ej. `personas.ver`).

- [ ] **Step 1: Write the failing tests:**
  - `AutorizacionTests.Admin_institucion_tiene_bypass_en_su_institucion`; `Admin_plataforma_bypass_global`; `Usuario_sin_permiso_no_puede` (unitarias, con datos en memoria del dominio).
  - `BitacoraTests.Bitacora_solo_admite_insercion`: registrar una entrada funciona; intentar `UPDATE`/`DELETE` sobre `bitacora` con el rol de app falla.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidades + servicios. `BitacoraServicio` solo expone inserción; la inmutabilidad se refuerza con `GRANT` (sin UPDATE/DELETE para el rol de app).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(seguridad): kernel de usuarios, roles, permisos con bypass y bitacora inmutable`.

---

### Task 5: Autenticación local + MFA (TOTP) y JWT

**Files:**
- Create: `Api/Endpoints/AutenticacionEndpoints.cs`, `Infraestructura/Seguridad/JwtEmisor.cs`, `Infraestructura/Seguridad/TotpServicio.cs`, `Dominio/Seguridad/ISegregacionFunciones.cs` (+ impl en Infraestructura)
- Modify: `Program.cs` (JwtBearer, políticas de autorización), migración (`usuario`: `totp_secret`, `mfa_habilitado`)
- Test: `tests/.../Integracion/AutenticacionTests.cs`, `tests/.../Unidad/SegregacionFuncionesTests.cs`

**Interfaces:**
- Consumes: T4 (`HashContrasena`, usuario), T3 (institución).
- Produces: `POST /auth/login` (usuario+contraseña → reto MFA si habilitado) y `POST /auth/mfa` (código TOTP → JWT con claims `sub`, `institucion_id`, roles). `JwtEmisor.Emitir(usuario)`. `TotpServicio.Generar/Verificar`. `ISegregacionFunciones.MismoActor(registradorId, aprobadorId)` → `bool` (regla pura de SoD reutilizable).

- [ ] **Step 1: Write the failing tests:**
  - `Login_correcto_con_mfa_devuelve_jwt_con_institucion`; `Login_contrasena_incorrecta_401`; `Mfa_codigo_invalido_rechazado`.
  - `SegregacionFuncionesTests.Mismo_actor_no_puede_registrar_y_aprobar` (unitaria).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Endpoints + emisión JWT + TOTP (Otp.NET) + regla SoD. Configurar JwtBearer y las políticas en `Program.cs`. El secreto de firma JWT en user-secrets.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(auth): login local con MFA TOTP, emision JWT y regla de segregacion de funciones`.

---

### Task 6: Catálogos y parametrización de institución

**Files:**
- Create en `Dominio/Catalogos/`: `Unidad.cs` (jerárquica, `PadreId`, `JefaturaPersonaId?`), `ClasePuesto.cs`, `Pais.cs`, `NivelAcademico.cs`, `InstitucionEducativa.cs`, `TipoDocumental.cs`
- Create: `Api/Endpoints/CatalogosEndpoints.cs`, `Api/Endpoints/ParametrizacionEndpoints.cs`, `Infraestructura/Catalogos/CatalogoRepositorio.cs`
- Modify: migración para las tablas de catálogo (con `institucion_id` + RLS); `database/seed/semilla.sql` idempotente (catálogos base + institución IFAM demo)
- Test: `tests/.../Integracion/CatalogosTests.cs`, `ParametrizacionTests.cs`

**Interfaces:**
- Consumes: T2–T5.
- Produces: CRUD de catálogos bajo `/catalogos/*` (requiere permiso `catalogos.editar`); `GET/PUT /parametrizacion/terminologia`, `/parametrizacion/marca`, `/parametrizacion/modulos` (admin de institución). `Unidad` con árbol (método `Descendientes()` para el acceso por población).

- [ ] **Step 1: Write the failing tests:** `Unidad_jerarquica_lista_descendientes`; `Parametrizacion_marca_se_guarda_y_lee`; `Catalogo_requiere_permiso` (403 sin `catalogos.editar`); `Semilla_es_idempotente` (correr la semilla dos veces no duplica).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidades + endpoints + repositorio + script de semilla idempotente (`INSERT ... WHERE NOT EXISTS`).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(parametrizacion): catalogos jerarquicos, terminologia/marca/modulos y semilla idempotente`.

---

### Task 7: Persona y directorio

**Files:**
- Create: `Dominio/Expediente/Persona.cs` (+ enums `TipoIdentificacion`, `EstadoPersona { Preingreso, Activo, Pasivo }`), `Dominio/Expediente/IPersonaRepositorio.cs`
- Create: `Infraestructura/Expediente/PersonaRepositorio.cs`, `Api/Endpoints/PersonasEndpoints.cs`
- Modify: migración `persona` (con `institucion_id`+RLS; índice único `(institucion_id, tipo_identificacion, numero_identificacion)`)
- Test: `tests/.../Integracion/PersonasTests.cs`

**Interfaces:**
- Consumes: T2–T6.
- Produces: `Persona { Id; TipoIdentificacion; NumeroIdentificacion; Nombre...; EstadoPersona; FechaIngreso; FechaBaseAntiguedad; (contactos/beneficiarios/campos_adicionales como jsonb string) }`. Endpoints: `POST /personas` (crea; reabre si la identificación ya existe pasiva), `GET /personas` (búsqueda por nombre/identificación + filtros estado/unidad, paginado), `GET /personas/{id}`.

- [ ] **Step 1: Write the failing tests:**
  - `Crea_persona_y_aparece_en_directorio`; `Busca_por_identificacion`; `Filtra_por_estado`.
  - `Reingreso_reabre_mismo_expediente_sin_duplicar` (crea una persona, se marca pasiva en la preparación de la prueba, se vuelve a dar de alta con la misma identificación → mismo `Id`, estado Activo) — Review Focus #3. (El endpoint de cese llega en T8.)
  - `Identificacion_duplicada_activa_se_rechaza`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidad + repositorio (búsqueda parametrizada + paginación) + endpoints con la lógica de reingreso. Filtrado explícito por institución además de RLS.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(personas): expediente unico por institucion, directorio y reingreso sin duplicados`.

---

### Task 8: Nombramientos con vigencia (effective dating) y cese

**Files:**
- Create: `Dominio/Expediente/Nombramiento.cs` (+ enum `Condicion { Propiedad, Interino, Confianza, PlazoFijo }`), `Dominio/Expediente/INombramientoRepositorio.cs`, `Dominio/Expediente/Cese.cs`
- Create: `Infraestructura/Expediente/NombramientoRepositorio.cs`, `Api/Endpoints/NombramientosEndpoints.cs` (incluye el cese)
- Modify: migración `nombramiento` (con `institucion_id`+RLS; restricción de no-solapamiento por `persona_id` sobre el rango de vigencia — `EXCLUDE USING gist` con `daterange`) y migración `cese` (persona_id, motivo, fecha, numero_accion_personal)
- Test: `tests/.../Integracion/NombramientosTests.cs`, `tests/.../Integracion/CeseTests.cs`

**Interfaces:**
- Consumes: T7 (persona).
- Produces: `Nombramiento { Id; PersonaId; Puesto; Clase; Especialidad; UnidadId; Jornada; Condicion; NumeroAccionPersonal; VigenciaDesde; VigenciaHasta? }`. Endpoints `POST /personas/{id}/nombramientos`, `GET /personas/{id}/nombramientos`, `GET /personas/{id}/nombramientos/vigente?fecha=YYYY-MM-DD`. Repositorio: `VigenteEn(personaId, fecha)` → `Nombramiento?`. Cese: `POST /personas/{id}/cese` (motivo, fecha, acción) → cierra el nombramiento vigente (`VigenciaHasta = fecha`) y pasa la persona a `Pasivo` (RF-EXP-12). (La liquidación de vacaciones es del Incremento 2.)

- [ ] **Step 1: Write the failing tests:**
  - `Vigente_en_fecha_resuelve_un_unico_nombramiento`;
  - `Nombramiento_solapado_se_rechaza` (insertar con vigencia que cruza otra → error) — Review Focus #4;
  - `Historial_se_lista_ordenado_por_vigencia`;
  - `CeseTests.Cese_cierra_nombramiento_vigente_y_pasa_a_pasivo` (tras el cese: la persona queda `Pasivo` y el nombramiento antes vigente tiene `VigenciaHasta`); `Cese_registra_motivo_fecha_y_accion`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidad + migración con la restricción de exclusión GiST + repositorio + endpoints, incluido el cese. La consulta "a una fecha dada" resuelve el único vigente.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(nombramientos): historial con vigencia, sin solapamiento, consulta a una fecha dada y cese`.

---

### Task 9: Atestados (grados, certificaciones, capacitación, experiencia, idiomas)

**Files:**
- Create en `Dominio/Expediente/Atestados/`: `GradoAcademico.cs`, `Certificacion.cs`, `Capacitacion.cs` (+ enum `ModalidadCapacitacion`), `ExperienciaLaboral.cs`, `Idioma.cs` (+ enum `NivelMcer`), `EstadoVerificacion.cs` (enum: Pendiente, EnRevision, Verificado, Rechazado, RequiereSubsanacion)
- Create: `Infraestructura/Expediente/AtestadoRepositorio.cs`, `Api/Endpoints/AtestadosEndpoints.cs`
- Modify: migraciones para las 5 tablas (con `institucion_id`+RLS)
- Test: `tests/.../Integracion/AtestadosTests.cs`

**Interfaces:**
- Consumes: T7.
- Produces: cada atestado con `PersonaId`, sus campos propios (según spec §6.1) y `EstadoVerificacion` que **nace Pendiente**. Endpoints `POST /personas/{id}/atestados/{tipo}` y `GET /personas/{id}/atestados`. **Sin** transición de verificación en este incremento (decisión §11-E).

- [ ] **Step 1: Write the failing tests:**
  - `Atestado_nace_pendiente` (cada tipo);
  - `Capacitacion_rechaza_fecha_fin_anterior_a_inicio` (HU-EXP-03);
  - `Capacitacion_horas_debe_ser_positiva`;
  - `No_existe_endpoint_de_verificacion_en_inc1` (un `POST .../verificar` responde 404/405).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidades tipadas + repositorio + endpoints con validaciones (FluentValidation).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(atestados): grados, certificaciones, capacitacion, experiencia e idiomas en estado pendiente`.

---

### Task 10: Servicio de antigüedad

**Files:**
- Create: `Dominio/Expediente/Antiguedad/CalculadoraAntiguedad.cs`, `.../PeriodoNoComputable.cs`, `.../Antiguedad.cs` (resultado: años/meses/semanas/días)
- Create: `Api/Endpoints/AntiguedadEndpoints.cs` (o incluir en el expediente), `Infraestructura` solo si necesita leer licencias
- Modify: migración `periodo_no_computable` (persona_id, tipo=`licencia_sin_goce`, desde, hasta)
- Test: `tests/.../Unidad/CalculadoraAntiguedadTests.cs`

**Interfaces:**
- Consumes: T7 (persona: `FechaBaseAntiguedad`).
- Produces: `CalculadoraAntiguedad.Calcular(fechaBase, fechaCorte, IEnumerable<PeriodoNoComputable>) -> Antiguedad { int Anios; int Meses; int Semanas; int Dias }`. Cómputo en **días naturales**; las licencias sin goce desplazan efectivamente la fecha base (decisión §11-C). `GET /personas/{id}/antiguedad?fecha=`.

- [ ] **Step 1: Write the failing tests:**
  - `Antiguedad_exacta_sin_licencias` (caso con fechas conocidas → años/meses/semanas/días esperados);
  - `Licencia_sin_goce_descuenta_dias` (misma persona con y sin una licencia → el total baja por los días de la licencia) — Review Focus #5;
  - `Antiguedad_a_fecha_de_corte_pasada`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Regla pura en `Dominio` (sin EF) + endpoint. Descomposición: años y meses completos por diferencia de calendario, luego semanas y días del resto.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(antiguedad): calculo en dias naturales descontando licencias sin goce`.

---

### Task 11: Documento mínimo (carga, huella, almacenamiento de objetos)

**Files:**
- Create: `Dominio/Documentos/Documento.cs`, `Dominio/Documentos/IAlmacenObjetos.cs`, `Dominio/Documentos/CalculadoraHuella.cs`
- Create: `Infraestructura/Documentos/AlmacenObjetosLocal.cs` (dev; interfaz lista para S3/Azure Blob), `Infraestructura/Documentos/DocumentoRepositorio.cs`, `Api/Endpoints/DocumentosEndpoints.cs`
- Modify: migración `documento` (persona_id, tipo_documental_id, nombre, huella_sha256, referencia_objeto, confidencialidad, creado_por; `institucion_id`+RLS)
- Test: `tests/.../Integracion/DocumentosTests.cs`, `tests/.../Unidad/CalculadoraHuellaTests.cs`

**Interfaces:**
- Consumes: T6 (tipo documental), T7 (persona).
- Produces: `IAlmacenObjetos.Guardar(stream, nombre) -> string referencia` / `Abrir(referencia)`. `CalculadoraHuella.Sha256(stream) -> string`. Endpoints `POST /personas/{id}/documentos` (multipart; calcula SHA-256, guarda **fuera de la BD**, persiste metadatos) y `GET /personas/{id}/documentos`. **Sin** verificación de firma/versionado/QR (Incremento 2).

- [ ] **Step 1: Write the failing tests:** `CalculadoraHuellaTests.Sha256_de_contenido_conocido` (vector conocido); `Carga_documento_calcula_huella_y_lo_lista`; `Archivo_no_se_guarda_en_la_base` (la columna de la BD no contiene los bytes, solo la referencia).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Entidad + almacén local + cálculo de huella + endpoints.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(documentos): carga con huella SHA-256 y almacenamiento fuera de la base`.

---

### Task 12: Expediente 360 y línea de tiempo (lectura agregada)

**Files:**
- Create: `Dominio/Expediente/ExpedienteResumen.cs`, `Dominio/Expediente/EventoLineaTiempo.cs`, `Infraestructura/Expediente/ExpedienteConsulta.cs`, `Api/Endpoints/ExpedienteEndpoints.cs`
- Test: `tests/.../Integracion/ExpedienteTests.cs`

**Interfaces:**
- Consumes: T7 (persona), T8 (nombramientos, cese), T9 (atestados), T10 (antigüedad), T11 (documentos).
- Produces: `GET /personas/{id}/expediente` → `ExpedienteResumen` (datos de la persona + nombramiento vigente + antigüedad + conteos de atestados/documentos + saldos deshabilitados hasta Inc. 2) y `GET /personas/{id}/linea-tiempo` → `IReadOnlyList<EventoLineaTiempo>` (ingreso, nombramientos, grados/certificaciones, cese) **ordenada cronológicamente** (RF-EXP-13). Solo lectura; compone desde los repositorios existentes, sin tablas nuevas.

- [ ] **Step 1: Write the failing tests:**
  - `Expediente_agrega_persona_nombramiento_vigente_y_antiguedad`;
  - `Linea_tiempo_ordena_cronologicamente_e_incluye_ingreso_nombramientos_atestados_y_cese`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3:** Servicio de consulta que compone el resumen y arma los eventos ordenados por fecha.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(expediente): vista 360 agregada y linea de tiempo cronologica`.

---

### Task 13: Suite de no-fuga entre instituciones (RNF-MT-04)

**Files:**
- Create: `tests/.../Integracion/NoFugaTests.cs`, helper `tests/.../Integracion/DatosDosInstituciones.cs` (siembra A y B con personas, nombramientos, atestados, documentos)
- Test: la propia suite

**Interfaces:**
- Consumes: todos los endpoints de lectura (T3, T6–T12).
- Produces: garantía automatizada de aislamiento (parte de la Definición de Hecho).

- [ ] **Step 1: Write the failing/por-cubrir tests:** para cada recurso (personas, nombramientos, atestados, documentos, catálogos, parametrización): con el token de la institución A, `GET` de un recurso de B responde 404/403 y los listados **nunca** incluyen filas de B. Incluir un caso que simule un endpoint que *olvidó* el filtro explícito y comprobar que la RLS igual lo impide (Review Focus #1).
- [ ] **Step 2: Run** → FAIL donde haya fugas (o PASS si todo está bien aislado).
- [ ] **Step 3:** Corregir cualquier fuga encontrada (endpoint y/o política). No debe quedar ninguna.
- [ ] **Step 4: Run** `dotnet test` completo → PASS.
- [ ] **Step 5: Commit** `test(aislamiento): suite de no-fuga entre instituciones (RNF-MT-04)`.

---

## Notas de ejecución

- La cadena de conexión de desarrollo y el secreto JWT van en **user-secrets** del proyecto `Api`, nunca en el repo.
- Las pruebas de integración usan **Testcontainers**: requieren Docker disponible en la máquina de ejecución.
- Antes de recompilar, asegurarse de que no haya una instancia de la API bloqueando archivos (patrón IFAM).
- Orden de dependencias: T1→T2→T3→T4→T5 (base), luego T6, T7; T8–T11 dependen de T7; T12 (expediente agregado) depende de T8–T11; T13 (no-fuga) al final. T9, T10, T11 son en gran medida paralelizables una vez hechas T7 y T8.
