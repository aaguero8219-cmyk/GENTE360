# Estudio de mejoras al Expediente Electrónico del Funcionario — Gente 360

**Sistema:** Gente 360 · Gestión Humana y Expediente Electrónico (InnovaSoft.cr)
**Fecha:** 14 de diciembre de 2026
**Tipo de documento:** Estudio técnico-normativo con recomendaciones priorizadas
**Alcance de la decisión:** Este estudio **propone y prioriza**; la adopción de cada mejora queda a decisión de la contraparte. No implica implementación ejecutada.

---

## 1. Resumen ejecutivo

Gente 360 ya cuenta con un **expediente electrónico 360 real y consolidado** (ficha de persona con pestañas de Resumen, Nombramientos, Atestados, Documentos, Vacaciones, Permisos, Incapacidades y Línea de tiempo), una base de seguridad **multi-tenant robusta** (RLS en PostgreSQL, autorización fina por `recurso.accion`, alcance de población con falla cerrada) y módulos maduros de verificación de atestados, autoservicio, constancias y firma digital con RUBRICA. La fundación es sólida.

El estudio identifica, no obstante, **brechas relevantes frente a la normativa costarricense de datos personales y archivo, y frente al estado del arte** de los sistemas líderes (SAP SuccessFactors, Workday, Oracle HCM, BambooHR y el eOPF del sector público federal de EE. UU.). Las tres más significativas, por riesgo legal y por madurez:

1. **La bitácora audita escrituras pero no lecturas.** No existe registro de "quién consultó el expediente" ni transparencia hacia el funcionario. La Ley 8968 obliga a llevar bitácora de accesos, y la auditoría de lectura es un diferenciador clave en el mejor referente público (eOPF).
2. **No hay gestión de consentimiento, derechos del titular formalizados ni política de retención/eliminación.** La Ley 8968 exige consentimiento demostrable, atención de derechos (acceso, rectificación, supresión) en plazos cortos, protocolo inscrito ante PRODHAB y plazos de conservación; la Ley 7202 exige Tablas de Plazos aprobadas por la CNSED antes de eliminar.
3. **El módulo documental es mínimo:** sin versionado, sin antivirus, sin OCR/búsqueda de contenido, sin exportación del expediente completo, y con almacén de objetos aún en implementación local (no productiva).

Se proponen **18 mejoras** agrupadas en 5 ejes, cada una con su justificación (criterio normativo o capacidad de referencia), su **aplicabilidad a Gente 360** (Aplica / Condicional / No aplica) y una estimación de esfuerzo e impacto. Se cierra con un **roadmap en 4 olas** que prioriza primero el cumplimiento legal de datos personales (riesgo) y las victorias rápidas de alto valor.

> **Advertencia legal:** las referencias normativas provienen de investigación documental y deben contrastarse con la versión consolidada vigente en el SCIJ / La Gaceta antes de usarse como base de una decisión formal. Varios puntos quedan marcados **[VERIFICAR]**.

---

## 2. Objetivo, alcance y metodología

**Objetivo.** Estudiar el expediente electrónico del funcionario en Gente 360, compararlo con los sistemas de referencia y las buenas prácticas de la materia, y proponer mejoras priorizadas, determinando cuáles aplican al sistema.

**Alcance.** El expediente entendido de forma amplia: datos de la persona, nombramientos, atestados, documentos adjuntos, acciones de personal, vacaciones, permisos, incapacidades, constancias, firma digital, y los controles transversales de seguridad, auditoría, privacidad y gestión documental que lo sostienen. Quedan fuera los módulos no relacionados con el expediente (p. ej. asistencia, horas extra como cálculo, reportería agregada), salvo como fuentes de eventos del expediente.

**Metodología.**
1. **Diagnóstico del estado actual** mediante inventario del código (dominio, endpoints, frontend, migraciones).
2. **Marco normativo**: Ley 8968 (datos personales), Ley 8454 (firma y documento electrónico), Ley 7202 (Sistema Nacional de Archivos), Estatuto de Servicio Civil/DGSC, normas de control interno (CGR/MICITT); más estándares internacionales (ISO 15489, MoReq2010, ISO 27001/27701).
3. **Benchmark** de SAP SuccessFactors, Workday, Oracle Fusion HCM, BambooHR, OrangeHRM y eOPF (OPM).
4. **Análisis de brechas** cruzando estado actual contra criterios normativos y capacidades de referencia.
5. **Mejoras priorizadas** con aplicabilidad, esfuerzo, impacto y roadmap.

---

## 3. Diagnóstico del estado actual

### 3.1 Lo que ya existe y está maduro

| Área | Estado | Notas |
|---|---|---|
| **Vista 360 consolidada** | Implementado | `ExpedienteComponent` en ruta `personas/:id`: cabecera + pestañas (Resumen 360, Nombramientos, Atestados, Documentos, Vacaciones, Permisos, Incapacidades, Línea de tiempo). Solo lectura en el resumen. |
| **Modelo central del expediente** | Implementado | Persona única por institución con reingreso (Pasivo→Activo); Nombramientos con *effective dating* (sin sobrescritura); Cese inmutable. |
| **Atestados y verificación** | Implementado (maduro) | 5 tipos (grado, certificación, capacitación, experiencia, idioma); flujo Pendiente→EnRevisión→Verificado/Rechazado/Subsanación; **separación de deberes**; bandeja por alcance. |
| **Seguridad multi-tenant** | Implementado (robusto) | RLS PostgreSQL por `app.institucion_id` fijada por interceptor en cada conexión; rol de BD `NOBYPASSRLS`; pruebas de no-fuga dedicadas. |
| **Autorización y alcance** | Implementado | Permisos `recurso.accion`; alcance de población (unidad del nombramiento vigente + descendientes), falla cerrada, fuera de alcance = 404. |
| **Bitácora (escrituras)** | Implementado | Tabla solo-inserción (sin UPDATE/DELETE para el rol de app); registra acción, entidad, valor anterior/nuevo, en la misma transacción. |
| **Autoservicio** | Implementado | El funcionario ve su expediente, edita contacto directo, y **solicita** cambios sensibles que RRHH aprueba (con separación de deberes y snapshot de valores previos). |
| **Constancias** | Implementado | Simple con QR y verificación pública por código; y oficial firmada con RUBRICA; numeración oficial secuencial por institución/año. |
| **Firma digital (RUBRICA)** | Implementado | Acotada a constancia oficial y resolución de acción de personal; el PDF firmado se archiva automáticamente como documento del expediente. |
| **Catálogos y estructura** | Implementado | Unidades jerárquicas, clases de puesto, plazas presupuestadas; la liga persona↔puesto↔unidad es el nombramiento vigente. |

### 3.2 Brechas y limitaciones detectadas (declaradas en código o ausentes)

| # | Brecha | Evidencia |
|---|---|---|
| B1 | **"Expediente 360" y "Documentos" del menú son *stubs*** (`pronto:true`, rutas no registradas). La vista 360 real solo se alcanza por Personas → ficha. | `shell.ts` nav |
| B2 | **Documentos sin versionado, sin firma de verificación propia, sin QR** (declarado "Incremento 2"). | `DocumentosEndpoints.cs`, `Documento.cs` |
| B3 | **Sin antivirus/escaneo de malware** en la carga de documentos. | `DocumentosEndpoints.cs` |
| B4 | **Sin OCR / búsqueda de texto completo** sobre el contenido de los documentos. | ausencia en repo |
| B5 | **Sin exportación del expediente como un único PDF/paquete** descargable. | ausencia |
| B6 | **Sin política de retención / archivado / purga / anonimización** de documentos ni del expediente. | ausencia |
| B7 | **La bitácora no registra lecturas/accesos**; no hay "quién vio mi expediente" ni controles de consentimiento/privacidad explícitos. | `Bitacora.cs` solo escrituras |
| B8 | **Almacén de objetos en implementación local** (S3/Azure Blob pendiente de uso productivo); sin cifrado en reposo garantizado. | `IAlmacenObjetos.cs` |
| B9 | **Concurrencia last-write-wins** en verificación de atestados y aprobación de actualizaciones (brecha aceptada). | `AtestadosEndpoints.cs`, `ActualizacionesEndpoints.cs` |
| B10 | **Firma digital limitada a 2 trámites**; no se pueden firmar documentos arbitrarios del expediente. | `Firma/` |
| B11 | **Línea de tiempo acotada a 5 tipos** de hito (Ingreso, Nombramiento, Grado, Certificación, Cese); no incluye acciones, vacaciones, incapacidades, etc. | `EventoLineaTiempo.cs` |
| B12 | **Sin indicador de completitud** del expediente ni checklist de atestados/documentos faltantes; sin alertas de vencimiento. | ausencia |

---

## 4. Marco normativo aplicable (Costa Rica + estándares)

Síntesis de los criterios que un expediente electrónico del funcionario debería satisfacer. Cada criterio se etiqueta `[legal-CR]` o `[best-practice]`.

| ID | Criterio | Fuente | Tipo |
|---|---|---|---|
| C1 | **Consentimiento** informado y demostrable (carga de la prueba en la institución), revocable con plazos. | Reglamento Ley 8968, arts. 4–9 | legal-CR |
| C2 | **Derechos del titular**: acceso, rectificación, modificación, supresión; atención en ≤5 días hábiles. | Reglamento Ley 8968, arts. 13, 18 | legal-CR |
| C3 | **Protocolo mínimo de actuación** y medidas de seguridad por tipo de dato, actualizables; inscripción ante PRODHAB cuando corresponda. | Reglamento Ley 8968, arts. 32, 34–37, 44 | legal-CR |
| C4 | **Bitácora de accesos y operaciones** sobre la base de datos. | Reglamento Ley 8968 | legal-CR |
| C5 | **Plazos de conservación** según Tabla de Plazos aprobada por la CNSED; no eliminar sin valoración documental. | Ley 7202, arts. 23–26 | legal-CR |
| C6 | **Conciliar "derecho al olvido"** (máx. 10 años para datos que afecten al titular) con el valor legal/archivístico del expediente. | Ley 8968 art. 11 ↔ Ley 7202 | legal-CR [VERIFICAR] |
| C7 | **Validez probatoria** de los documentos nativos digitales mediante **firma digital certificada** (jerarquía BCCR). | Ley 8454, arts. 3, 9 | legal-CR |
| C8 | **Autenticidad, fiabilidad, integridad y usabilidad** de cada documento, con metadatos durante todo el ciclo de vida. | ISO 15489-1:2016 | best-practice |
| C9 | **Auditoría inmutable** de quién vio / quién cambió cada registro, inalterable para ocultar accesos. | MoReq2010; ISO 27701; NCSC | best-practice |
| C10 | **Control de acceso por roles** con revisión periódica y revocación en bajas/traslados (joiner-mover-leaver). | ISO 27701 | best-practice |
| C11 | **Versionado** y **retención legal (legal hold)** que congele la disposición ante litigios. | MoReq2010 | best-practice |
| C12 | **Borrado seguro** al vencer plazos y **minimización** de datos. | ISO 27701; MoReq2010 | best-practice |

> **[VERIFICAR]**: (a) alcance exacto de la obligación de *inscribir* el expediente interno ante PRODHAB; (b) plazo archivístico concreto del expediente de personal (depende de la tabla institucional; suele ser largo o permanente por valor legal); (c) contenido mínimo taxativo del expediente según la DGSC; (d) posible tensión entre el máximo de 10 años de la Ley 8968 y la conservación prolongada del expediente por valor legal.

---

## 5. Estado del arte (benchmark de sistemas)

Capacidades que los sistemas líderes tratan como **estándar** o como **diferenciador** para un expediente digital de personal.

**Table stakes (base):** vista unificada del expediente; tipos/categorías de documento con metadatos y jerarquía; carga (drag-and-drop/escaneo) y archivado automático desde otros flujos; control de acceso por rol **y** por categoría/folder; autoservicio de empleado y jefatura; auditoría de cambios; retención por tipo + borrado seguro; firma electrónica con plantillas; búsqueda/filtrado (full-text donde sea posible); notificaciones (documento añadido, por vencer, faltante); inmutabilidad/versionado del registro oficial.

**Diferenciadores:** **auditoría de lectura** ("quién vio mi expediente, cuándo y por qué" — fuerte en eOPF, raro en el resto); indicador de completitud / *health score* con checklist de faltantes; generación masiva de documentos desde plantillas con datos del HCM; **exportación/impresión certificada del expediente completo** con enlace de descarga temporal y protegido; **legal hold** que bloquea borrado con separación de archivo general vs. confidencial; roles de acceso con **vigencia temporal** (auditor/investigador por período) y MFA; **timeline 360°** de la vida laboral.

**Referentes por sistema (resumen):**
- **SAP SuccessFactors** (Document Management by OpenText): vista unificada, *activity log* con registro de accesos, full-text search, generación de documentos desde el HCM, firma con Docusign, reglas de retención/borrado, **detección automática de documentos faltantes**, RBAC con herencia de permisos.
- **Workday** (Worker Documents): autoservicio, **inmutabilidad** (los documentos transaccionales no se editan/borran; se corrige el evento), seguridad por dominios; auditoría de lectura nativa no confirmada.
- **Oracle Fusion HCM** (Document Records): jerarquía Categoría→Subcategoría→Tipo; por tipo, mínimo de adjuntos y plantilla generadora; *future publish date*; trazabilidad del método de origen; verificación de duplicados; auditoría de acceso a las páginas.
- **BambooHR**: pestañas Files vs. Documents con subcarpetas; **e-firma nativa** con plantillas e **inbox de firma**; archivado automático.
- **eOPF (OPM, sector público federal EE. UU.)** — el mejor referente público: **audit trail de lectura** (cuándo y por qué se revisó una carpeta); notificación al empleado cuando se añade un documento; roles por folder con **vigencia temporal**; MFA; **servicio de solicitud de documentos** para ex-empleados con descarga temporal protegida.

---

## 6. Análisis de brechas y mejoras propuestas

Cada mejora indica: **Aplica** (Sí / Condicional / No), criterios/benchmark que la respaldan, esfuerzo (S=bajo, M=medio, L=alto) e impacto.

### Eje A — Cumplimiento de datos personales (Ley 8968)

| # | Mejora | Aplica | Respaldo | Esfuerzo | Impacto |
|---|---|---|---|---|---|
| A1 | **Auditoría de lecturas del expediente** + vista al funcionario "quién consultó mi expediente". Extiende la bitácora para registrar accesos de lectura (actor, persona, sección, fecha, motivo/contexto), inmutable. | **Sí** | C4, C9; eOPF, SAP | M | Alto |
| A2 | **Registro de consentimiento** informado del funcionario (versión del aviso, fecha, prueba), con revocación y SLA. | **Sí** | C1 | M | Alto |
| A3 | **Portal de derechos del titular**: solicitudes de acceso, rectificación y supresión con **SLA de 5 días hábiles** y trazabilidad. Reusa el flujo de Actualizaciones existente, ampliándolo a "acceso" y "supresión". | **Sí** | C2 | M | Alto |
| A4 | **Protocolo mínimo de actuación y medidas de seguridad** documentados (artefacto formal) + evaluación de inscripción ante PRODHAB. *Proceso, no solo software.* | **Condicional** | C3 | S (doc) | Alto (legal) |

### Eje B — Gestión documental conforme (Ley 7202 / ISO 15489 / MoReq2010)

| # | Mejora | Aplica | Respaldo | Esfuerzo | Impacto |
|---|---|---|---|---|---|
| B1 | **Versionado de documentos** (historial de versiones por documento; corrección controlada en lugar de reemplazo silencioso). | **Sí** | C8, C11; Workday, Oracle | M | Alto |
| B2 | **Tablas de plazos + motor de retención**: por tipo documental, plazo de conservación; alertas de vencimiento; disposición registrada (no borra sin valoración). | **Sí** | C5, C12 | L | Alto |
| B3 | **Retención legal (legal hold)** que congela la disposición de un expediente/documento ante litigio o investigación. | **Sí** | C11; SHRM | M | Medio |
| B4 | **Borrado seguro y anonimización** al vencer plazos, conciliando Ley 8968 (10 años) con valor archivístico. | **Condicional** | C6, C12 | M | Medio |
| B5 | **Almacén de objetos productivo** (S3/Azure Blob) con **cifrado en reposo** y referencia opaca ya existente. | **Sí** | C8; infraestructura | M | Alto |
| B6 | **Antivirus/escaneo de malware** en la carga de documentos. | **Sí** | buena práctica de seguridad | S–M | Medio |
| B7 | **Metadatos y categorías de documento enriquecidos** (jerarquía tipo/categoría, confidencialidad ya existe; añadir origen, vigencia, relación tipada documento↔atestado). | **Sí** | C8; Oracle | M | Medio |

### Eje C — Valor probatorio (Ley 8454)

| # | Mejora | Aplica | Respaldo | Esfuerzo | Impacto |
|---|---|---|---|---|---|
| C-1 | **Ampliar la firma digital** (RUBRICA) a documentos arbitrarios del expediente, no solo constancia oficial y resolución de acción. | **Sí** | C7; BambooHR, SAP | M | Medio |
| C-2 | **Sellado de integridad** verificable del documento (la huella SHA-256 ya se calcula; exponer verificación y sello de tiempo). | **Condicional** | C7, C8 | S–M | Medio |

### Eje D — Experiencia, completitud y transparencia

| # | Mejora | Aplica | Respaldo | Esfuerzo | Impacto |
|---|---|---|---|---|---|
| D1 | **Promover la vista 360 a entrada de menú real** ("Expediente 360") y/o construir el módulo "Documentos" transversal hoy *stub*. | **Sí** | B1; vista unificada | S | Alto |
| D2 | **Ampliar la línea de tiempo a timeline 360°**: incluir acciones de personal, vacaciones, permisos, incapacidades, constancias y firmas, no solo 5 tipos. | **Sí** | diferenciador; eOPF/SAP | M | Alto |
| D3 | **Indicador de completitud (*health score*)** + checklist de atestados/documentos faltantes por puesto. | **Sí** | diferenciador; SAP | M | Alto |
| D4 | **Alertas de vencimiento** (certificaciones, idiomas, documentos con fecha). Reusa el módulo de Notificaciones. | **Sí** | table-stakes | S–M | Alto |
| D5 | **Exportación del expediente completo** como un solo PDF/paquete certificado, con enlace de descarga temporal y protegido. | **Sí** | C2; eOPF | M–L | Alto |
| D6 | **OCR / búsqueda de texto completo** sobre el contenido de los documentos. | **Condicional** | B4; SAP | L | Medio |

### Eje E — Robustez técnica y control de acceso

| # | Mejora | Aplica | Respaldo | Esfuerzo | Impacto |
|---|---|---|---|---|---|
| E1 | **Control de concurrencia (optimistic locking)** en verificación de atestados y aprobación de actualizaciones (cierra el last-write-wins). | **Sí** | integridad | S–M | Medio |
| E2 | **Roles con vigencia temporal** (auditor/investigador por período definido) + revisión periódica de accesos. | **Condicional** | C10; eOPF | M | Medio |

---

## 7. Priorización y roadmap

Criterio de ordenamiento: **primero el riesgo legal** (Ley 8968 y 7202, por exposición ante PRODHAB/CGR/litigio), luego **victorias rápidas de alto valor**, luego **capacidades de madurez**. Esfuerzo e impacto son estimaciones relativas, a afinar en el diseño de cada incremento.

### Ola 0 — Victorias rápidas (bajo esfuerzo, alto valor)
- **D1** Promover la vista 360 a menú real (y/o módulo Documentos).
- **D4** Alertas de vencimiento (reusa Notificaciones).
- **D3** Indicador de completitud + checklist de faltantes.
- **B6** Antivirus en la carga de documentos.
- **E1** Optimistic locking en atestados/actualizaciones.

### Ola 1 — Cumplimiento de datos personales (prioridad legal, Ley 8968)
- **A1** Auditoría de lecturas + "quién vio mi expediente".
- **A2** Registro de consentimiento.
- **A3** Portal de derechos del titular (SLA 5 días).
- **A4** Protocolo mínimo + evaluación PRODHAB (artefacto formal + proceso).
- **B5** Almacén productivo (S3/Azure) + cifrado en reposo.

### Ola 2 — Gestión documental conforme (Ley 7202 / ISO / MoReq)
- **B1** Versionado de documentos.
- **B2** Tablas de plazos + motor de retención.
- **B3** Retención legal (legal hold).
- **B4** Borrado seguro / anonimización.
- **B7** Metadatos y categorías enriquecidos.

### Ola 3 — Valor probatorio, experiencia y madurez
- **C-1** Ampliar firma digital a documentos del expediente.
- **C-2** Sellado de integridad verificable.
- **D2** Timeline 360° ampliado.
- **D5** Exportación certificada del expediente completo.
- **D6** OCR / búsqueda de contenido.
- **E2** Roles con vigencia temporal.

### Matriz impacto / esfuerzo (vista rápida)

| | Esfuerzo bajo | Esfuerzo medio | Esfuerzo alto |
|---|---|---|---|
| **Impacto alto** | D1, D4 | A1, A2, A3, B1, B5, D3 | B2, D5 |
| **Impacto medio** | B6, E1, C-2 | B3, B4, B7, C-1, E2 | D6 |

---

## 8. Recomendación

1. **Ejecutar la Ola 0 de inmediato**: son mejoras de bajo costo que elevan de forma visible la utilidad del expediente (vista 360 real, alertas, completitud) y cierran un riesgo técnico (concurrencia) y uno de seguridad (antivirus).
2. **Tratar la Ola 1 como prioridad de cumplimiento**: la ausencia de auditoría de lecturas, consentimiento, derechos del titular y protocolo PRODHAB es la mayor exposición legal del sistema frente a la Ley 8968. **A1 (auditoría de lecturas)** es, además, un diferenciador competitivo fuerte y reutiliza la bitácora inmutable ya existente.
3. **Planificar la Ola 2 con la asesoría archivística de cada institución**: el motor de retención debe alimentarse de las Tablas de Plazos aprobadas por la CNSED; es trabajo conjunto con RRHH/Archivo, no solo técnico.
4. **Antes de formalizar decisiones**, validar los puntos **[VERIFICAR]** con las fuentes consolidadas (SCIJ) y con PRODHAB/Archivo Nacional, especialmente la tensión del plazo de 10 años frente al valor legal del expediente.

Cada ola puede estructurarse como uno o varios "Incrementos" en el flujo de desarrollo del sistema. Este estudio no implementa ninguna mejora; queda a su decisión cuáles se adoptan y en qué orden.

---

## Anexo B — Análisis de contenido: información que el expediente hoy no maneja

Mientras el cuerpo del estudio trata **capacidades** (versionado, auditoría, retención, etc.), este anexo trata el **contenido**: qué información/registros debería tener el legajo de un servidor público costarricense que el modelo de datos de Gente 360 **no captura hoy** de forma estructurada.

**Alcance confirmado por la contraparte (14-dic-2026):** se incorporan los grupos **A, B, C, E, F, I**. Quedan **fuera de alcance por decisión** los grupos **D, G, H** (ver §B.4). La exclusión de G y H confirma que **Gente 360 no cubre remuneración/nómina ni gestión de pensiones**; la de D, que la **evaluación/gestión del desempeño se administra por fuera** de este sistema.

> **Nota (26-dic-2026):** la exclusión de remuneración/nómina indicada en el párrafo anterior **quedó sin efecto**: las planillas/nómina se construyen dentro de Gente 360 (Inc 28 en adelante; ver `docs/superpowers/specs/2026-12-25-planillas-entrega1-design.md`). El grupo H (deducciones y órdenes judiciales) pasa al módulo de planillas; G (pensiones) y D (desempeño) siguen fuera.

### B.1 Lo que el expediente SÍ captura hoy (línea base)

Datos básicos de la persona (identificación, nombre/apellidos, nacimiento, correo/teléfono/dirección, contactos de emergencia, beneficiarios, y un "campos adicionales" libre por institución); nombramientos con vigencia; atestados (grados, certificaciones, capacitaciones, experiencia, idiomas); acciones de personal; vacaciones; permisos/licencias; incapacidades; antigüedad; documentos adjuntos genéricos; constancias; firma digital; asistencia; horas extra.

> Nota: muchos de los faltantes de abajo **pueden hoy adjuntarse como documento suelto**, pero **no existen como dato estructurado** con sus propios campos, vigencia, flujo de aprobación, alertas y reportería. "No se maneja" se refiere a esto último.

### B.2 Información faltante — DENTRO del alcance

| Grupo | Información faltante | Importancia | Norma / referencia |
|---|---|---|---|
| **A. Datos de la persona** | Estado civil, nacionalidad, sexo/género; fotografía/identificación visual; **condición de discapacidad y ajustes razonables**; **dependientes/carga familiar** (distinto de beneficiarios). | Media–Alta | Ley 7600 (discapacidad); Ley 8968 (datos) |
| **B. Documentos de ingreso estructurados** | Hoja de delincuencia/antecedentes penales (con vencimiento); dictamen médico de ingreso; juramentación/acta de toma de posesión; **declaración jurada de no parentesco (nepotismo)**; consentimiento de tratamiento de datos. | Alta | Art. 194 Constitución; Ley 8422; Ley 8968 |
| **C. Régimen disciplinario** *(no existe módulo)* | Amonestaciones (verbales/escritas), suspensiones, procedimientos administrativos disciplinarios y sanciones, con debido proceso e historial de conducta. | **Alta** | Estatuto de Servicio Civil y Reglamento (cap. disciplinario) |
| **E. Incentivos y pluses (lado expediente)** | Registro de **carrera profesional** (puntaje y respaldos), **anualidades/antigüedad**, **dedicación exclusiva** (contrato), **prohibición**, **disponibilidad**, **zonaje** — qué aplica a cada funcionario y su respaldo, **no el cálculo de pago**. | Alta | Reglamento de Carrera Profesional; Decreto 42266-H; Ley 10159 |
| **F. Transparencia / probidad** | **Declaración jurada de bienes** (puestos sujetos; se archiva en el expediente); declaración de incompatibilidades/conocimiento del régimen de prohibiciones. | Alta | Ley 8422, art. 21, y Reglamento (Decreto 32333) |
| **I. Otros registros** | Acuerdo de **teletrabajo** (Ley 9738); **reconocimientos/méritos/felicitaciones**; **becas y compromisos de permanencia**; **reconocimiento de tiempo servido en otras instituciones** (para antigüedad); **activos institucionales asignados** (boletas de responsabilidad); **egreso completo** (hoy existe *Cese*, falta liquidación/finiquito, acta de entrega de puesto y activos, certificación de tiempo servido). | Media | Ley 9738; Ley 8292 (control interno/activos) |

### B.3 Prioridad sugerida dentro del alcance

Los tres vacíos de mayor peso confirmados en alcance: **C (régimen disciplinario)**, **F (declaración jurada de bienes)** y los **documentos de ingreso estructurados (B)**. Les siguen los **campos faltantes de la persona (A)** por ser de bajo costo, y el **registro de pluses/incentivos (E)** por su valor para RRHH.

### B.4 Fuera de alcance por decisión

- **D. Evaluación / gestión del desempeño** — obligatoria en el Régimen de Servicio Civil (art. 37.e y 41–44 del Reglamento; "Gestión del Desempeño" con la Ley 10159), pero **se administra fuera de Gente 360**.
- **G. Seguridad social y pensión** — afiliación CCSS, régimen de pensión (IVM/JUPEMA/Poder Judicial/Magisterio), póliza INS de Riesgos del Trabajo. **Fuera**: Gente 360 no gestiona pensiones.
- **H. Deducciones y órdenes judiciales** — asociación solidarista, cooperativa, pensión alimentaria, embargos. **Fuera** del expediente; *(26-dic-2026: la nómina ahora sí se construye en Gente 360 — estas deducciones pasan al módulo de planillas, ver nota en el Alcance de este anexo)*.

> Advertencia: el contenido exacto del legajo en Costa Rica reside en **normas dispersas + práctica institucional**, no en un único artículo-catálogo; los artículos precisos del Reglamento del Estatuto de Servicio Civil sobre contenido del expediente, ingreso (antecedentes, examen médico) y nepotismo quedan **[VERIFICAR]** en el SCIJ.

---

## Anexo — Fuentes

**Normativa Costa Rica:** Ley 8968 y Reglamento 37554-JP (PRODHAB); Ley 8454 y Reglamento 33018-MICIT (firma digital, CA del BCCR); Ley 7202 y Reglamento 40554-C (Sistema Nacional de Archivos, CNSED); Estatuto de Servicio Civil (Ley 1581) y Reglamento (DGSC); Normas de Control Interno para el Sector Público (N-2-2009-CO-DFOE) y Marco de Gobierno y Gestión de TI de MICITT 2022 (tras derogatoria de N-2-2007-CO-DFOE por R-DC-17-2020).

**Estándares:** ISO 15489-1:2016 (gestión de documentos); ISO 23081 (metadatos); MoReq2010 (DLM Forum); ISO/IEC 27001 e ISO/IEC 27701 (seguridad y privacidad); referencias de control de acceso de NCSC.

**Benchmark de sistemas:** SAP SuccessFactors (Document Management by OpenText); Workday (Worker Documents); Oracle Fusion HCM (Document Records); BambooHR (Employee Files / e-Signatures); OrangeHRM; eOPF (U.S. OPM).

> Las fuentes normativas deben contrastarse con la versión consolidada vigente (SCIJ / La Gaceta) antes de su uso en decisiones formales. Las fuentes de producto incluyen material de *marketing* del fabricante y deben leerse como referencia de capacidades, no como garantía contractual.
