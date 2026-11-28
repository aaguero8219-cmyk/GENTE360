# Gente 360 — Diseño del Incremento 1 (Columna vertebral)

> Sistema de Gestión Humana y Expediente Electrónico del Funcionario · Core HR multiinstitución (sector público y privado de Costa Rica) · marca **Gente 360 · InnovaSoft.cr**.
> Documento de diseño del **primer incremento** construible. Fecha: 2026-11-28.

---

## 1. Intención y porqué

Convertir los 19 prototipos de alta fidelidad (Fase 0, validados) y la especificación
(`Requerimientos e Historias de Usuario`, 10 módulos, 108 RF, 43 HU) en un **producto real**
con backend .NET 10, frontend Angular 22 y base de datos **PostgreSQL**.

El sistema completo es demasiado grande para construirse de una sola vez. Se construye por
incrementos verticales (de punta a punta: BD → API → UI). Este documento define el **Incremento 1**,
elegido por el usuario entre tres alternativas (ver §5): **la columna vertebral**, el esqueleto del
que cuelga todo lo demás.

**Por qué empezar por la columna vertebral:** sin identidad de persona (expediente único),
multiinstitución, autenticación/roles y bitácora, ningún otro módulo puede existir. Vacaciones,
documentos, autoservicio y flujos **todos** cuelgan de la Persona y del aislamiento por institución.
Construir esto primero crea el terreno firme para los incrementos siguientes y entrega ya valor
demostrable: dar de alta instituciones y personas, y consultar el Expediente 360.

## 2. Alcance del Incremento 1 (metas)

Entregable de punta a punta, desplegable y demostrable:

1. **Fundación multiinstitución (MOD-PAR parcial):** crear y administrar instituciones con datos
   aislados; dos niveles de administración (plataforma / institución); terminología y marca por
   institución; catálogos base (unidades jerárquicas, clases de puesto, países, niveles académicos,
   instituciones educativas). RF-PAR-01, -07, -09, -10; RF-SEG-07.
2. **Seguridad y bitácora (MOD-SEG parcial):** autenticación con cuenta local + MFA (TOTP);
   control de acceso por rol y por población (unidad); bitácora inmutable (solo inserción) de toda
   consulta/creación/modificación/descarga; segregación de funciones (quien registra no aprueba).
   RF-SEG-02, -04, -05; bypass de administrador de plataforma. (Federación OIDC/SAML se **arquitecta**
   pero se implementa en un incremento posterior.)
3. **Expediente electrónico (MOD-EXP, núcleo):**
   - Persona con **identificador único** (tipo + número de identificación) que persiste entre
     nombramientos, ceses y reingresos. RF-EXP-01.
   - Datos personales completos. RF-EXP-02.
   - Historial de **nombramientos con vigencia** (*effective dating*). RF-EXP-03.
   - Atestados: grados académicos, certificaciones, capacitación, experiencia laboral, idiomas,
     cada uno con estado de verificación. RF-EXP-04, -06, -07, -08, -09.
   - Cálculo de **antigüedad** (años/meses/semanas/días) desde fecha base configurable, descontando
     períodos no computables. RF-EXP-05.
   - Cese y reingreso sobre el mismo expediente (estado pasivo). RF-EXP-12.
   - **Vista 360 y línea de tiempo**. RF-EXP-13.
   - **Campos adicionales** por sección: la BD y el Expediente **guardan y muestran** campos extra (jsonb). El motor de **definición dinámica** (el admin define nombre/tipo/validación por institución y la UI los renderiza y valida) se **difiere** a un incremento posterior. RF-EXP-15 (parcial, ver §11).
4. **Directorio de personas (prototipo `personas`):** listado con búsqueda por nombre/identificación,
   filtros por estado (activa/preingreso/pasiva) y por unidad/condición.
5. **Documento mínimo:** adjuntar un archivo a un atestado o a la persona, calcular su **huella
   SHA-256**, almacenarlo **fuera de la base** (almacenamiento de objetos) y listarlo. RF-DOC-07
   parcial, RNF-ARQ-02. (El flujo de verificación, la validación de firma digital, el versionado y el
   portal público QR son del Incremento 2.)
6. **Cascarón Angular** derivado del sistema de diseño de los prototipos (`is.css` + cascarón
   sidebar/topbar), responsivo (breakpoints 1024/860/640) y **parametrizable en vivo**
   (tema de marca, modo claro/oscuro, radio, densidad) persistido por institución y por usuario.
   RNF-USA-02, -03.

## 3. No-metas y anti-metas del Incremento 1

**No-metas** (son reales, pero de incrementos posteriores):

- Motor de **vacaciones** parametrizable (MOD-VAC) — Incremento 2 o 3; es el módulo más
  diferenciador y complejo, pero necesita que Persona/Nombramiento/Antigüedad ya existan.
- **Verificación documental**, validación de firma digital, versionado, portal público QR
  (MOD-DOC completo) — Incremento 2.
- **Autoservicio** móvil (MOD-AUT), **flujos** y bandeja (MOD-FLU), **IA** asistida (MOD-IA),
  **reportes/tablero** (MOD-REP), **integraciones** (MOD-INT).
- **Federación de identidad** (Entra ID / Google / Okta, OIDC/SAML) — se deja la autenticación
  abstraída para enchufarla luego, pero no se implementa.
- Almacenamiento de objetos productivo con cifrado por institución y contenedores separados
  (RNF-MT-02) — en el Incremento 1 el almacenamiento de objetos es local/MinIO para desarrollo,
  con la interfaz lista para S3/Azure Blob.

**Anti-metas** (harían fracasar el incremento aunque "funcione"):

- Que una institución pueda ver datos de otra (RNF-MT-04). El aislamiento es condición de
  aceptación, no una mejora.
- Que una actualización destruya el valor histórico anterior (RNF-DAT-02). Todo cambio con
  vigencia es aditivo.
- Reintroducir el patrón de *global query filter* de EF que ya nos costó fugas en FACTU
  (ver §6.3): el aislamiento se hace con RLS de Postgres **más** alcance explícito por institución.

## 4. Restricciones

- **Normativas (CR):** Ley Marco de Empleo Público (tope 20 días hábiles), Código de Trabajo,
  Ley 8454 (firma digital), Ley 7202 (archivos), Ley 8968 (protección de datos personales),
  ISO 27001. El paquete normativo (público / privado / Servicio Civil) se aplica por institución.
- **Encoding (de CLAUDE.md):** en strings de C# y en templates de Angular (backticks) **no** usar
  tildes ni ñ directas; usar entidades Unicode (`\u00f3`, `\u00f1`). En `.md`/`.json`, tildes reales.
- **Angular 22:** standalone + **signals**; nunca `[(ngModel)]`; usar
  `[ngModel]="x()" (ngModelChange)="x.set($event)"`.
- **Seguridad:** consultas parametrizadas exclusivamente (OWASP ASVS 2); secretos en user-secrets /
  variables de entorno, **nunca** en el repo; TLS en tránsito y cifrado en reposo.
- **Fuente única de verdad:** un expediente por persona, identificado por cédula/DIMEX/pasaporte.
- **Effective dating:** toda entidad histórica con vigencia desde–hasta.

## 5. Alternativas consideradas (de alcance) y decisión

Se sopesaron tres formas de arrancar un sistema de 10 módulos. El usuario eligió **A**.

- **A — Columna vertebral (elegida).** Multiinstitución + auth/roles/bitácora + Personas y
  Expediente 360 de punta a punta. *Ventaja:* construye el esqueleto del que cuelga todo; entrega
  valor demostrable ya; desbloquea todos los módulos siguientes. *Costo:* no entrega aún el módulo
  más vendedor (vacaciones).
- **B — Motor de vacaciones primero.** *Descartada:* es lo más diferenciador, pero no puede existir
  sin Persona, Nombramiento y Antigüedad; construirlo primero obliga a improvisar esas bases y a
  rehacerlas.
- **C — Esqueleto de todos los módulos como stubs.** *Descartada:* reparte el esfuerzo a lo ancho
  sin terminar nada; no entrega un vertical demostrable ni valida la arquitectura contra un caso real.

## 6. Decisiones de arquitectura

### 6.0 Decisión clave — PostgreSQL (desviación explícita del spec)

La especificación fija en **RNF-ARQ-01** el stack ".NET 10, Angular, **SQL Server**", y los
requisitos de multiinstitución (**RNF-MT-01**) y seguridad (**RNF-SEG-01**) están redactados sobre
SQL Server (seguridad a nivel de fila de SQL Server, `Encrypt=True`). El resto de sistemas IFAM
(p. ej. GESPRO, el kernel compartido) usan EF Core sobre **SqlServer**.

El usuario pide **PostgreSQL**. Se asume como **su decisión** y se registra aquí como desviación
deliberada del spec. Consecuencias que el builder debe tener presentes:

- El proveedor EF Core es **Npgsql** en vez de SqlServer. El kernel IFAM (auth/roles/bitácora) se
  **porta a Npgsql** (ver 6.4), no se reutiliza tal cual.
- El aislamiento a nivel de fila se implementa con **Row-Level Security nativa de Postgres**
  (`CREATE POLICY`), que es de primera clase y más robusta que el filtro global de EF (ver 6.3).
  Esto **cumple mejor** la intención de RNF-MT-01.
- CI/CD en **Azure DevOps** y despliegue en contenedores (RNF-ARQ-01, -03) siguen válidos: la imagen
  lleva Postgres o se conecta a un Postgres gestionado. El despliegue a IIS/Windows del ecosistema
  IFAM no cambia para el frontend; el backend corre en contenedor (Kestrel).
- Donde el spec dice "SQL Server" como medio, el requisito de fondo (cifrado, parametrización,
  aislamiento) se cumple con el equivalente Postgres. Esto **no** reabre el requisito, solo su medio.

### 6.1 Ubicación y estructura (decisión de proceso, mía)

- **Carpeta nueva `C:\PROYECTO\GENTE360`**, repositorio propio (producto aparte de SIGESTI/GRH,
  igual que los prototipos ya viven aparte). Monorepo:
  - `backend/` — solución .NET 10 (API + dominio + infraestructura + pruebas).
  - `frontend/` — app Angular 22.
  - `database/` — scripts de esquema/semilla (ver 6.5).
  - `docs/` — este diseño y los siguientes.
- Se inicializa git al aprobar el diseño (el repo remoto se define entonces: Azure DevOps).

### 6.2 Backend .NET 10

- **Minimal API** o Controllers (decisión menor del builder; se propone **Minimal API** por
  alineación con SIGESTI). net10.0, implicit usings.
- EF Core 10 + **Npgsql**. Migraciones EF (Postgres sí las soporta bien; a diferencia de SIGESTI
  que usa EnsureCreated, aquí **sí** usamos migraciones versionadas).
- Capas: `Api` (endpoints, auth, DI) · `Dominio` (entidades, reglas: antigüedad, estados) ·
  `Infraestructura` (EF, repositorios, almacenamiento de objetos, correo) · `Pruebas`.
- JWT (JwtBearer) + BCrypt para contraseñas locales + MFA TOTP. PDFs con QuestPDF cuando toque
  (Incremento 2). Validación con FluentValidation o validadores propios.
- OpenAPI 3 (Swashbuckle), API versionada.

### 6.3 Multiinstitución y aislamiento (defensa en profundidad)

Tres capas, todas obligatorias:

1. **Resolución de institución:** el `institucion_id` viaja en el claim del JWT (el admin de
   plataforma tiene `institucion_id = null` y bypass controlado). Un middleware lo fija por petición.
2. **RLS nativa de Postgres:** cada tabla con datos de institución lleva `institucion_id` y una
   `POLICY` que filtra por `current_setting('app.institucion_id')`. La conexión fija esa variable de
   sesión por petición. Aunque un endpoint olvide filtrar, la BD **no** devuelve filas de otra
   institución.
3. **Alcance explícito en la capa de acceso:** los repositorios reciben el `institucion_id` y filtran
   explícitamente (patrón FACTU: **sin** *global query filter* de EF, que ya nos ocultó ~15 fugas).

- **Prueba de no-fuga (RNF-MT-04):** suite automatizada que, para cada endpoint, verifica que con el
  token de la institución A nunca se obtienen datos de la institución B. Es parte de la Definición de
  Hecho del incremento.
- Admin de plataforma: puede listar/crear instituciones y entrar en soporte a una institución **solo**
  con autorización temporal registrada en bitácora (RF-SEG-08) — el modelo se deja listo; el flujo de
  autorización temporal completo puede ser del Incremento 2.

### 6.4 Autenticación, roles, bitácora (kernel portado)

Se replica el patrón del kernel IFAM (usuarios, roles, permisos con bypass de admin, bitácora
inmutable, JWT) **sobre Npgsql**:

- `usuario` (credencial local BCrypt + TOTP), `rol`, `permiso`, `usuario_rol`, `rol_permiso`.
- Permiso por **recurso.acción** (p. ej. `personas.ver`, `personas.editar`, `expediente.ver`,
  `atestados.verificar`). Admin de institución: bypass dentro de su institución. Admin de plataforma:
  bypass global.
- Acceso por **población** (unidad/grupo): un usuario jefatura ve su unidad y descendientes.
- **Bitácora inmutable** (solo INSERT; sin UPDATE/DELETE por RLS/permisos de rol de BD): quién, qué,
  cuándo, sobre qué entidad, valor anterior cuando aplica (RF-SEG-05, RNF-SEG-03, RNF-AUD-01).
- **Segregación de funciones** (RF-SEG-04): mecanismo del kernel que impide que la misma persona
  registre y apruebe una misma transacción. En el Incremento 1 se **construye y prueba a nivel de
  kernel**; como la verificación de atestados es del Incremento 2, en este incremento aún no gobierna
  ninguna transacción de atestado (ver §11, decisión E).

### 6.5 Base de datos

- **PostgreSQL** (versión 16+). Esquema por **migraciones EF Core** versionadas (fuente de verdad en
  `backend`), con un script de **semilla** idempotente en `database/` para catálogos base y datos de
  demostración (una institución IFAM demo + usuarios + ~5 personas del prototipo).
- Nombres en `snake_case`, claves naturales donde el dominio lo pide (identificación de persona),
  claves técnicas `bigint`/`uuid` para el resto. Tipos ricos de Postgres: `jsonb` para campos
  adicionales configurables (RF-EXP-15), `daterange`/columnas `desde`–`hasta` para vigencias.
- Archivos de documentos **fuera de la BD** (RNF-ARQ-02): almacenamiento de objetos (MinIO en dev,
  interfaz lista para S3/Azure Blob); en la BD solo huella SHA-256 + metadatos + referencia.

### 6.6 Frontend Angular 22

- Standalone + **signals**; alias de imports `@core`/`@shared`/`@features`/`@env`.
- **Cascarón** portado del prototipo: sidebar + topbar + pie, responsivo (los breakpoints y gotchas
  ya resueltos en `is.css` se trasladan a los estilos globales de Angular). Layout con el router.
- **Parametrización en vivo** (tema de marca, modo claro/oscuro, radio, densidad): tokens CSS sobre
  clases del `<body>`; las preferencias de **marca** vienen de la institución (RF-PAR-10) y las de
  **vista** (modo/densidad) se guardan por usuario.
- Pantallas del Incremento 1: login (local + MFA), dashboard mínimo (contadores reales de personas),
  **personas** (directorio), **expediente 360** (pestañas: resumen, nombramientos, atestados,
  documentos, línea de tiempo), **registrar atestado** (formulario con estado "pendiente"),
  **parametrización** (institución: terminología, marca, módulos; catálogos), **seguridad**
  (bitácora de solo lectura). Autoservicio/vacaciones/verificación se enlazan pero quedan deshabilitadas
  o como "próximamente" hasta su incremento.
- Accesibilidad WCAG 2.1 AA, interfaz adaptable (RNF-USA-02, -03).

## 7. Modelo de datos del Incremento 1 (resumen)

Entidades núcleo (todas con `institucion_id` salvo las globales de plataforma; todas las históricas
con vigencia `desde`–`hasta`):

- **institucion** — nombre, tipo (publico/privado), paquete_normativo, config terminología (jsonb),
  config marca (logo, colores, dominio; jsonb), módulos activos (jsonb). *(global, sin institucion_id)*
- **usuario, rol, permiso, usuario_rol, rol_permiso** — kernel (6.4).
- **unidad** — estructura jerárquica (padre_id), jefatura_persona_id.
- **persona** (expediente) — tipo_identificacion, numero_identificacion (único por institución),
  nombre, fecha_nacimiento, sexo, estado_civil, nacionalidad, direccion (provincia/canton/distrito),
  contactos, contactos_emergencia (jsonb), beneficiarios (jsonb), estado
  (preingreso/activo/pasivo), fecha_ingreso, fecha_base_antiguedad, campos_adicionales (jsonb).
- **nombramiento** — persona_id, puesto/clase/especialidad, unidad_id, jornada, condicion
  (propiedad/interino/confianza/plazo_fijo), numero_accion_personal, **vigencia_desde/hasta**.
- **grado_academico, certificacion, capacitacion, experiencia_laboral, idioma** — atestados
  tipados, cada uno con persona_id, datos propios y **estado_verificacion**
  (pendiente/en_revision/verificado/rechazado/requiere_subsanacion).
- **documento** — persona_id (y/o atestado ref), tipo_documental_id, nombre, huella_sha256,
  referencia_objeto, confidencialidad, firma_estado (mínimo), creado_por. *(verificación/versionado → Inc. 2)*
- **cese** — persona_id, motivo, fecha, numero_accion_personal.
- **catálogos:** pais, nivel_academico, institucion_educativa, clase_puesto, tipo_documental.
- **bitacora** — solo inserción (6.4).

## 8. Lo que queda al builder (decisiones menores, mías de no estar resueltas)

- Minimal API vs Controllers (propuesto: Minimal API).
- Librería de validación (FluentValidation vs validadores propios).
- Estructura fina de carpetas dentro de `backend`/`frontend`.
- MinIO exacto vs abstracción de almacenamiento (la interfaz es obligatoria; el proveedor dev es libre).
- Biblioteca TOTP para MFA.
- Forma exacta de los campos `jsonb` de contactos/beneficiarios/campos_adicionales.

## 9. Definición de Hecho del Incremento 1

- Crear institución, usuarios y personas; consultar Expediente 360 con nombramientos, atestados y
  línea de tiempo; registrar un atestado que queda "pendiente".
- Aislamiento verificado por la **suite de no-fuga** (RNF-MT-04).
- Bitácora registrando las acciones; mecanismo de segregación de funciones construido y probado a
  nivel de kernel.
- Antigüedad calculada correctamente (con prueba unitaria sobre casos con licencias no computables).
- Frontend responsivo y parametrizable, desplegable en contenedor; API documentada (OpenAPI).
- Cobertura de pruebas en reglas de dominio (antigüedad, estados, aislamiento).

## 10. Riesgos

- **RLS + EF Core:** fijar la variable de sesión por conexión con pool requiere cuidado (resetear al
  devolver la conexión). Mitigación: interceptor de conexión probado con la suite de no-fuga.
- **Effective dating** mal modelado se paga caro después (vacaciones depende de él). Mitigación:
  modelarlo bien desde el Incremento 1 y probar consulta "a una fecha dada".
- **Desviación del spec (Postgres):** si en revisión institucional exigen SQL Server, el proveedor EF
  es reemplazable, pero RLS y migraciones cambiarían. Mitigación: mantener el acceso a datos detrás de
  repositorios y no atar el dominio a Postgres salvo RLS.

## 11. Decisiones tomadas tras la revisión del builder (2026-11-28)

Un revisor leyó este diseño como lo haría quien va a construirlo y levantó siete puntos. Se resuelven
aquí; las marcadas **[verifica]** son las que más mueven el alcance y conviene que el usuario confirme
o vete.

- **A. Identidad de la persona — por institución [verifica].** La `persona` (expediente) es
  **de la institución** (`numero_identificacion` único **por institución**, bajo RLS). "Expediente
  único que persiste entre nombramientos, ceses y reingresos" se entiende **dentro de una misma
  institución**: un reingreso con la misma identificación reabre el mismo expediente, nunca crea
  duplicado. La portabilidad del expediente **entre** instituciones (una persona que lleva sus
  atestados verificados a otra institución) **contradice el aislamiento** (anti-meta de §3) y queda
  **fuera**; si en el futuro se quisiera, se añadiría una identidad de persona por encima del tenant
  (relacionado con credenciales verificables RF-IA-06), pero no en este producto ahora.
- **B. Especificación como autoridad.** El spec `Requerimientos e Historias de Usuario` **sí existe**
  (estaba en `Descargas`, no en el repo). Se **copia al repo** en `docs/spec/` como fuente de verdad
  de campos, estados y criterios de aceptación; los prototipos de `C:\PROYECTO\GRH\prototipos-ghe\`
  son la autoridad del **diseño de pantalla y disposición de campos**.
- **C. Reglas de antigüedad (RF-EXP-05).** Para el Incremento 1: cómputo en **días naturales** desde
  `fecha_base_antiguedad`; único período **no computable** la **licencia sin goce de salario** (el
  caso que nombra el spec; las licencias no computables **desplazan** la fecha base, HU-EXP-06);
  descomposición en años/meses/semanas/días por diferencia de calendario (años y meses completos,
  luego semanas y días del resto). La prueba unitaria de la Definición de Hecho cubre un caso con
  licencia sin goce. Otros tipos de período no computable se añaden cuando el spec/usuario los
  precise.
- **D. Campos adicionales configurables (RF-EXP-15) — alcance acotado [verifica].** El Incremento 1
  entrega **almacenamiento y despliegue** de campos extra por sección (jsonb) y una semilla de
  ejemplos. El **motor de definición dinámica** (admin define campo/tipo/validación por institución,
  render y validación dinámicos, reporte sobre jsonb) se **difiere** a un incremento posterior, para
  no inflar la columna vertebral.
- **E. Verificación de atestados — no en el Incremento 1.** Los atestados se **crean en "pendiente"**;
  **no** hay transición a verificado/rechazado en este incremento (es MOD-DOC, Incremento 2). El enum
  `estado_verificacion` existe en el modelo pero solo se usa el estado inicial. La segregación de
  funciones se construye y prueba a nivel de kernel (§6.4) y gobernará la verificación cuando llegue.
- **F. Nombramientos — uno vigente a la vez [verifica].** En el Incremento 1 **no** se permiten
  nombramientos concurrentes/solapados: exactamente **uno vigente** en cualquier fecha (restricción de
  no-solapamiento sobre `vigencia_desde/hasta` por persona). La consulta "a una fecha dada" resuelve
  ese único vigente. El **recargo de funciones** / segundo nombramiento simultáneo queda como
  extensión futura.
- **G. Postgres con rol de aplicación de mínimo privilegio.** La app se conecta con un **rol dedicado
  no-propietario y sin `BYPASSRLS`** (si no, la RLS no filtra nada). Las `POLICY` y el rol se crean en
  las **migraciones**; el CI los aplica. En desarrollo controlamos el Postgres (contenedor), así que
  esto está garantizado. **Requisito de despliegue a confirmar** cuando se elija el entorno
  productivo (Postgres gestionado vs. contenedor y quién controla los roles): si el entorno solo
  permitiera conectarse como propietario/superusuario, la capa 3 (alcance explícito, §6.3) pasa a ser
  la principal.

---

*Siguiente paso tras aprobación: invocar `superpowers:writing-plans` para el plan de implementación
del Incremento 1.*
