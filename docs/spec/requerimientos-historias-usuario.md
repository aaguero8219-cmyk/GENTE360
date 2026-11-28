# Requerimientos e Historias de Usuario — Sistema de Gestión Humana y Expediente Electrónico del Funcionario

Nov 27, 2026 · @Alberto · Unidad de Tecnologías de Información

## 1. Introducción

La plataforma centraliza el expediente electrónico único de cada persona colaboradora, la gestión documental con verificación de autenticidad y un motor de vacaciones completamente parametrizable. Opera tanto en instituciones públicas como en empresas privadas sin cambios de código: cada organización elige su paquete normativo, su terminología, su imagen y los módulos que activa. Se integra de forma nativa con el sistema de reclutamiento ya construido e incorpora inteligencia artificial asistida para reducir la captura manual.

### 1.1 Objetivo

Dotar al mercado costarricense, público y privado, de una plataforma de Gestión Humana (Core HR) multiinstitución, innovadora y fácil de usar, que sustituya los expedientes físicos y las hojas de cálculo, garantice la trazabilidad y validez jurídica de los documentos y automatice el cálculo, la solicitud y el control de vacaciones conforme a la normativa que rija a cada organización.

### 1.2 Alcance funcional (versión 1)

| Código | Módulo | Contenido principal |
| --- | --- | --- |
| MOD-EXP | Expediente electrónico | Datos personales, puesto, nombramientos o contratos, historial laboral, grados académicos, experiencia, certificaciones, capacitación con horas |
| MOD-DOC | Gestión documental y verificación | Repositorio por tipología, firma digital o electrónica según el tipo de organización, sello de tiempo, huella, código QR de verificación, vencimientos, conservación |
| MOD-VAC | Vacaciones parametrizables | Regímenes, tramos por antigüedad, asignación masiva o individual, saldos, solicitudes, aprobaciones, acumulación, plan anual |
| MOD-AUT | Autoservicio | Portal de la persona colaboradora y de la jefatura (consultas, solicitudes, actualización de datos) |
| MOD-FLU | Flujos y aprobaciones | Motor de flujos configurable para validaciones, solicitudes y acciones de personal |
| MOD-PAR | Parametrización y multiinstitución | Instituciones, paquetes normativos por sector, terminología, marca, módulos activables, catálogos, reglas, calendarios, plantillas, asistente de configuración inicial |
| MOD-IA | Innovación e inteligencia asistida | Extracción automática de datos de documentos, asistente conversacional, detección de anomalías documentales, recomendaciones de capacitación, credenciales verificables |
| MOD-REP | Reportes y analítica | Tableros, indicadores de capital humano, reportes regulatorios, exportación |
| MOD-INT | Integraciones | Reclutamiento (obligatoria), proveedores de identidad, planilla, firma digital, notificaciones, API pública y webhooks |
| MOD-SEG | Seguridad y auditoría | Aislamiento por institución, roles, permisos por campo, bitácora inmutable, consentimiento y derechos ARCO |

Fuera del alcance de la versión 1: cálculo de planilla, evaluación del desempeño y gestión de compensación. Se dejan previstos los puntos de integración para incorporarlos en fases posteriores (sección 11).

### 1.3 Actores

| Actor | Descripción |
| --- | --- |
| Persona funcionaria | Consulta su expediente, carga documentos, solicita vacaciones y actualiza datos autorizados |
| Jefatura inmediata | Aprueba solicitudes, consulta el expediente de su equipo según permisos y elabora el plan de vacaciones |
| Analista de Gestión Humana | Valida documentos, registra atestados, administra nombramientos y saldos |
| Jefatura de Gestión Humana | Aprueba acciones de personal, parametriza políticas y consulta indicadores |
| Administrador funcional | Parametriza catálogos, regímenes, flujos, plantillas y roles |
| Auditoría / Control interno | Consulta de solo lectura de bitácoras y evidencias |
| Sistema de reclutamiento | Sistema externo que entrega la persona seleccionada y sus atestados para crear el expediente |
| Verificador externo | Tercero que valida la autenticidad de una constancia mediante código QR o folio |
| Administrador de la plataforma | Crea instituciones, publica paquetes normativos y administra la operación, sin acceso a los datos de las personas |

### 1.4 Glosario

- **Expediente electrónico único:** conjunto ordenado de datos y documentos de una persona funcionaria a lo largo de toda su relación de empleo.
- **Atestado:** documento que acredita un grado académico, curso, certificación o experiencia.
- **Régimen de vacaciones:** conjunto de reglas (tramos por antigüedad, tope, acumulación, unidad de cómputo) aplicable a un grupo de personas.
- **Tramo:** rango de antigüedad al que corresponde una cantidad de días de vacaciones.
- **Período de vacaciones:** ciclo anual en el cual se adquiere el derecho, según la fecha de cumplimiento de cada persona funcionaria.
- **Aprovechamiento / participación:** modalidades de un curso, según exista o no evaluación aprobada.
- **Institución:** organización pública o privada que usa la plataforma con sus datos aislados y su propia configuración.
- **Paquete normativo:** plantilla de regímenes, tipos documentales, niveles de firma y catálogos para un sector, que la institución adopta y ajusta.
- **Persona colaboradora / funcionaria:** término configurable; este documento usa ambos según el contexto.

### 1.5 Modelo multiinstitución

Una sola instalación atiende a muchas organizaciones (modelo *multi-tenant*), cada una con sus datos aislados y su propia configuración. La diferencia entre una institución pública y una empresa privada se resuelve con parámetros, nunca con versiones distintas del producto.

| Aspecto | Institución pública | Empresa privada | Cómo lo resuelve la plataforma |
| --- | --- | --- | --- |
| Normativa de vacaciones | Ley Marco de Empleo Público, Estatuto de Servicio Civil, reglamentos y convenciones | Código de Trabajo y políticas internas más favorables | Paquete normativo preconfigurado por sector, editable por cada organización |
| Terminología | Persona funcionaria, nombramiento, acción de personal, clase de puesto | Colaborador, contrato, movimiento, cargo | Diccionario de términos configurable por institución |
| Firma de documentos | Firma digital certificada obligatoria en documentos públicos (Ley 8454) | Firma digital certificada o firma electrónica simple, según política | Nivel de firma configurable por tipo documental |
| Antigüedad | Reconocimiento de tiempo servido en otras instituciones públicas | Solo antigüedad en la empresa o grupo empresarial | Fuentes de antigüedad activables |
| Estructura | Unidades, direcciones, clases de puesto y condición (propiedad, interino, confianza) | Empresas, sucursales, departamentos, centros de costo y tipo de contrato | Estructura organizacional y catálogos configurables, con soporte para grupos de varias empresas |
| Identidad | Microsoft Entra ID institucional | Entra ID, Google Workspace, Okta u otro, o cuentas propias | Cualquier proveedor OIDC o SAML, o cuentas locales con MFA |
| Despliegue | Nube institucional o centro de datos propio | Servicio en la nube (SaaS) | Mismo producto en modalidad SaaS o instalada |

## 2. Marco normativo aplicable

La plataforma debe aplicar, en paralelo y por organización, marcos normativos distintos: el Código de Trabajo en el sector privado y, en el sector público, el tope de 20 días hábiles de la Ley Marco de Empleo Público junto con los derechos adquiridos bajo la escala anterior. Por eso la parametrización por régimen, con vigencias y fecha de corte, es un requisito legal y no solo funcional.

| Norma | Disposición relevante | Implicación para el sistema |
| --- | --- | --- |
| [Ley Marco de Empleo Público N.º 10159](https://www.micitt.go.cr/sites/default/files/marco_juridico_legal/01.%20Ley%20n.%C2%B0%2010159%20Ley%20Marco%20de%20Empleo%20P%C3%BAblico..pdf), art. 38 y transitorios | Tope de 20 días hábiles por período, respetando derechos adquiridos; acumulación máxima de dos períodos; vigente desde el 10 de marzo de 2023 ([MEP, circular VM-A-DRH-04-5184-2023](https://www.cpocr.org/wp-content/uploads/2024/01/VACACIONES-CIRCULAR-VM-A-DRH-04-5184-2023.pdf)) | Parámetro de tope por régimen; parámetro de máximo de períodos acumulables; fecha de corte para derechos adquiridos; alertas de saldo en riesgo |
| Reglamento del Estatuto de Servicio Civil, art. 28 y 29 | Escala progresiva: 15 días hábiles hasta 4 años y 50 semanas; 20 días de 5 años y 50 semanas a 9 años y 50 semanas; un mes desde 10 años y 50 semanas ([MEP, DAJ-C-54-4-2019](https://mep.go.cr/sites/default/files/media/DAJ-C-54-4-2019.pdf)); el mes fraccionado equivale a 26 días hábiles ([MEP](https://dgth.mep.go.cr/wp-content/uploads/2022/07/Aplicacion-de-Vacaciones-para-Centros-Educativos.pdf)) | Tramos por antigüedad expresados en años **y semanas**; unidad de cómputo configurable (días hábiles, naturales o “mes”); conversión por fraccionamiento |
| Código de Trabajo, art. 153 a 161 | Dos semanas por cada 50 semanas laboradas; acumulación solo en casos previstos | Régimen base para personal no cubierto por normas especiales; requisito de 50 semanas para adquirir el derecho |
| [Ley N.º 8454 de Certificados, Firmas Digitales y Documentos Electrónicos](https://www.archivonacional.go.cr/web/normativa/ley8454.docx) | Equivalencia de la firma digital con la manuscrita; los documentos públicos electrónicos deben llevar firma digital certificada | Firma digital certificada (BCCR / SINPE) en constancias, acciones de personal y resoluciones; validación de firma de documentos cargados |
| Política de Formatos Oficiales de Documentos Electrónicos Firmados Digitalmente ([MICITT](https://teatronacional.go.cr/transparency/files/763_micitt_politica_formato_oficial_documentos_electrnicos.pdf)) y directriz [MICITT-DGDCFD-OF-077-2023](https://www.soportefirmadigital.com/dd/Directriz%20MICITT-DGDCFD-OF-077-2023.pdf) | Formatos oficiales para firma y conservación; la representación gráfica de la firma no tiene validez jurídica | Generar PDF con firma avanzada de largo plazo; la verificación debe ser criptográfica, no visual |
| Ley N.º 7202 del Sistema Nacional de Archivos y Norma técnica para la gestión de documentos electrónicos | Clasificación, valoración, plazos de conservación y eliminación controlada | Tabla de plazos por tipo documental; bloqueo de eliminación antes del plazo; actas de eliminación; metadatos archivísticos |
| Ley N.º 8968 de Protección de la Persona frente al Tratamiento de sus Datos Personales | Consentimiento informado, finalidad, datos sensibles y derechos de acceso, rectificación y supresión | Clasificación de datos por sensibilidad; permisos por campo; registro de accesos; atención de solicitudes de la persona titular |
| ISO/IEC 27001 | Controles de seguridad de la información | Cifrado, MFA, registro de eventos, segregación de funciones (sección 7) |

### 2.1 Paquetes normativos iniciales

Cada paquete es una plantilla de partida que la organización adopta al crearse y luego ajusta; ninguna regla queda fija en el código.

| Paquete | Para quién | Contenido preconfigurado |
| --- | --- | --- |
| Sector privado — Código de Trabajo | Empresas privadas | Régimen de dos semanas por cada 50 semanas, requisito de 50 semanas, firma electrónica o digital configurable, terminología de “colaborador” y “contrato” |
| Sector público — Ley Marco de Empleo Público | Instituciones dentro del ámbito de la Ley 10159 | Tope de 20 días hábiles, acumulación máxima de dos períodos, fecha de corte del 10 de marzo de 2023, reconocimiento de tiempo servido en el sector público, firma digital certificada obligatoria |
| Sector público — Servicio Civil con derechos adquiridos | Personas con derecho previo a la Ley 10159 | Escala de 15, 20 y 26 días hábiles (un mes) por períodos cumplidos, para asignación individual |

Los paquetes deben validarse con la asesoría legal de cada organización antes de su puesta en marcha. Para la institución piloto queda pendiente confirmar el régimen aplicable, las convenciones o reglamentos internos vigentes y el tratamiento de la antigüedad reconocida en otras instituciones públicas.

## 3. Investigación de mercado

Las suites líderes (Workday, SAP SuccessFactors, Oracle Fusion HCM) coinciden en tres patrones que este sistema adopta: un registro documental tipificado con vencimientos y aprobaciones, planes de vacaciones definidos por reglas de elegibilidad y tablas de antigüedad, y flujos configurables para toda transacción de personal. Las plataformas latinoamericanas aportan usabilidad, autoservicio móvil y firma digital integrada.

### 3.1 Soluciones analizadas

| Solución | Segmento | Expediente y documentos | Vacaciones y ausencias | Rasgo diferenciador |
| --- | --- | --- | --- | --- |
| [Workday HCM](https://www.workday.com/content/dam/web/mx/documents/datasheets/20260122-Workday-Core-HCM-Datasheet-v1-es-MX.pdf) | Corporativo global | Core HR con ciclo de vida completo, estructura organizacional y acciones en bloque | [Planes con acumulación, elegibilidad, arrastre y límites](https://doc.workday.com/workday-education/en-us/course-manuals/absence-for-administrators/calculations-for-time-off-plans.html); tasa según años de servicio mediante tablas de búsqueda; reportes de saldos en riesgo de pérdida | Cálculos configurables sin código y fecha de servicio continuo que preserva el historial ante recontrataciones |
| [SAP SuccessFactors Employee Central](https://learning.sap.com/courses/sap-successfactors-time-management-academy-br/handling-basic-accrual-rules) | Corporativo global | Datos maestros, organigrama, flujos de aprobación con controles de auditoría | Tipos de cuenta de tiempo, reglas de acumulación (anual, mensual, ingreso, cese) y [tablas de acumulación por antigüedad](https://learning.sap.com/courses/sap-successfactors-time-management-administration/configuring-basic-accrual-rules_d28061f2-4daf-45c1-9c03-e2edff3e8314); período de espera desde el ingreso | Separación clara entre regla, cuenta de saldo, tipo de ausencia y perfil asignado a la persona |
| [Oracle Fusion Cloud HCM](https://docs.oracle.com/en/cloud/saas/human-resources/faigh/overview-of-document-records.html) | Corporativo global | Document Records: tipos y categorías configurables, seguridad granular, aprobaciones, auditoría, campos adicionales, alertas de vencimiento y API REST | [Planes de acumulación](https://docs.oracle.com/en/cloud/saas/human-resources/faiam/options-to-define-accrual-plans.html) con elegibilidad, inscripción y retención del saldo para recontratación | Modelo documental más maduro del mercado; referencia directa para MOD-DOC |
| [Buk](https://www.capterra.com/p/208706/Buk/pricing/) | Mediana y gran empresa, Latinoamérica | Ciclo de vida completo, firma digital, flujos automatizados | Vacaciones con calendario interactivo y feriados | Usabilidad y adaptación regional; asistente con IA |
| [Factorial](https://runahr.com/mx/recursos/comparativas/mejores-plataformas-de-recursos-humanos-en-latinoamerica/) | Pyme y mediana empresa | Core HR y talento modulares | Solicitudes y aprobaciones de ausencias | Implementación modular y rápida |
| [Humand](https://runahr.com/mx/recursos/comparativas/mejores-plataformas-de-recursos-humanos-en-latinoamerica/) | Experiencia del colaborador | Perfil, comunicación interna, desarrollo | Integración con terceros | Enfoque móvil y de comunicación |

### 3.2 Funcionalidades de referencia adoptadas

| Funcionalidad observada | Referente | Dónde se incorpora |
| --- | --- | --- |
| Tipos y categorías documentales configurables, con campos propios y vigencia | Oracle Document Records | RF-DOC-01 a RF-DOC-04 |
| Alertas automáticas de vencimiento de documentos | Oracle (nudges de vencimiento) | RF-DOC-08 |
| Aprobación de documentos cargados por la persona funcionaria | Oracle, SAP | RF-DOC-05 |
| Tabla de antigüedad → días, con rangos continuos de 0 a n | SAP (lookup por antigüedad), Workday (lookup por años de servicio) | RF-VAC-02, RF-VAC-03 |
| Reglas de elegibilidad por atributo (tipo de puesto, jornada, clase) | Workday, Oracle | RF-VAC-05 |
| Período de espera antes del primer derecho | SAP (tiempo desde ingreso hasta primera acumulación) | RF-VAC-04 |
| Límite de arrastre y vencimiento de saldos, con reporte de saldos en riesgo | Workday | RF-VAC-09, RF-VAC-10 |
| Fecha de servicio reconocida distinta de la fecha de ingreso | Workday (fecha de servicio continuo) | RF-EXP-05 |
| Recálculo automático ante cambio de puesto o de régimen | Workday (ajuste automático), SAP (recálculo) | RF-VAC-08 |
| Acciones masivas sobre poblaciones | Workday (acciones en bloque), SAP | RF-VAC-06, RF-PAR-06 |
| Firma digital integrada y autoservicio móvil | Buk | RF-DOC-06, RF-AUT-01 |
| API REST documentada para integración | Oracle | RF-INT-01 a RF-INT-08 |

Recomendación: el desarrollo propio se justifica como producto para el mercado costarricense, público y privado. Las suites globales no resuelven de forma nativa la firma digital nacional, la escala del Servicio Civil con los transitorios de la Ley 10159 ni la integración con el sistema de reclutamiento ya construido, y las plataformas latinoamericanas se orientan sobre todo al sector privado. Un solo producto parametrizable que atienda ambos sectores ocupa ese espacio; las suites analizadas son referencias de diseño, no de adquisición.

## 4. Mejores prácticas incorporadas

Cada práctica se traduce en un requisito verificable; ninguna queda como declaración de intención.

| Práctica | Aplicación en el sistema | Requisitos |
| --- | --- | --- |
| Fuente única de verdad | Un solo expediente por persona, con identificador único (cédula) que persiste entre nombramientos, ceses y reingresos | RF-EXP-01, RF-EXP-12 |
| Datos con vigencia (*effective dating*) | Todo cambio de puesto, jornada, régimen o dato personal se registra con fecha de inicio y fin; se puede consultar el expediente “tal como estaba” en cualquier fecha | RF-EXP-03, RNF-DAT-02 |
| Configuración antes que programación | Regímenes, tramos, tipos documentales, flujos, campos y plantillas se definen desde pantallas de administración, sin despliegues | MOD-PAR completo |
| Validación en el origen | Los atestados se verifican una vez, por la persona responsable, y quedan sellados; el resto de procesos los consume sin volver a pedirlos | RF-DOC-05, RF-DOC-07 |
| Autoservicio con control | La persona funcionaria propone cambios; Gestión Humana los valida mediante flujo | RF-AUT-02, RF-FLU-01 |
| Privacidad desde el diseño y mínimo privilegio | Clasificación de datos por sensibilidad, permisos por campo y por población, enmascaramiento | RF-SEG-02, RF-SEG-03 |
| Trazabilidad total | Bitácora inmutable de quién consultó, creó, modificó o descargó cada dato o documento | RF-SEG-05 |
| Descanso efectivo | Plan anual de vacaciones, alertas de saldos acumulados y de períodos próximos a vencer | RF-VAC-11, RF-VAC-10 |
| Ciclo de vida continuo | El expediente nace desde reclutamiento con los atestados ya validados, sin recaptura | MOD-INT |
| Desarrollo basado en competencias | Catálogo de competencias vinculado a grados, certificaciones y cursos; brechas frente al perfil del puesto | RF-EXP-10, RF-REP-04 |
| Analítica de capital humano estandarizada | Indicadores alineados con las áreas de [ISO 30414:2025](https://www.iso.org/standard/30414) (composición de la fuerza laboral, diversidad, costos, productividad, salud y bienestar, entre otras) | RF-REP-01 a RF-REP-03 |
| Accesibilidad y uso móvil | Interfaz adaptable, WCAG 2.1 AA, tres clics como máximo para las tareas frecuentes | RNF-USA-01 a RNF-USA-04 |
| Diseño centrado en las personas | Pruebas de usabilidad con usuarios reales de ambos sectores en cada fase, meta de puntaje SUS de 80 o más, lenguaje claro y ayuda contextual | RNF-USA-05 |
| Configuración guiada | Asistente de puesta en marcha que deja operando una organización nueva, con su paquete normativo, sin intervención técnica | RF-PAR-11 |
| Innovación responsable | La inteligencia artificial propone y la persona decide; cada sugerencia se explica, queda en bitácora y puede desactivarse por institución | MOD-IA, RNF-IA-01 |

## 5. Mapa de módulos

&#91;embedded content: mapa de módulos · 10 módulos en 3 grupos y una capa de IA\]

Los módulos del núcleo concentran el valor de negocio de la versión 1; los demás son servicios transversales que todos consumen.

## 6. Requerimientos funcionales

Se definen 108 requerimientos funcionales en diez módulos. Prioridad según MoSCoW: **Debe** (versión 1 obligatoria), **Debería** (versión 1 deseable), **Podría** (fase posterior).

### 6.1 MOD-EXP — Expediente electrónico

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-EXP-01 | Mantener un expediente único por persona, identificado por tipo y número de identificación (cédula, DIMEX, pasaporte), que persiste entre nombramientos, ceses y reingresos | Debe |
| RF-EXP-02 | Registrar datos personales: nombre, fecha de nacimiento, sexo, estado civil, nacionalidad, dirección (provincia, cantón, distrito), contactos, contactos de emergencia y beneficiarios | Debe |
| RF-EXP-03 | Registrar el historial de nombramientos con vigencia: puesto, clase, especialidad, unidad, jornada, condición (propiedad, interino, confianza, plazo fijo) y número de acción de personal | Debe |
| RF-EXP-04 | Registrar grados académicos: nivel, carrera, énfasis, institución, país, fecha de obtención, número de título o registro, reconocimiento o equiparación de títulos extranjeros e incorporación al colegio profesional, con documento de respaldo | Debe |
| RF-EXP-05 | Calcular la antigüedad en años, meses, semanas y días a partir de una fecha base configurable (ingreso a la institución o servicio público reconocido), descontando períodos no computables como licencias sin goce de salario | Debe |
| RF-EXP-06 | Registrar experiencia laboral interna y externa: empleador, sector, puesto, funciones, fechas, tipo (profesional, técnica, docente, de jefatura) y constancia; calcular la experiencia acumulada sin contar traslapes | Debe |
| RF-EXP-07 | Registrar certificaciones: nombre, entidad emisora, código de credencial, fecha de emisión, vencimiento y enlace de verificación del emisor | Debe |
| RF-EXP-08 | Registrar capacitación: nombre, institución, modalidad (aprovechamiento, participación, asistencia, impartida), horas, fechas, área temática, financiamiento institucional y certificado; totalizar horas por modalidad, área y período | Debe |
| RF-EXP-09 | Registrar idiomas con nivel (escala MCER) y colegiaturas: colegio, número de carné, estado y fecha de vencimiento | Debe |
| RF-EXP-10 | Vincular cada atestado con competencias del catálogo institucional | Debería |
| RF-EXP-11 | Registrar licencias, permisos e incapacidades con tipo, fechas y documento, sin almacenar diagnósticos médicos | Debe |
| RF-EXP-12 | Registrar ceses (motivo, fecha, acción de personal) y pasar el expediente a estado pasivo, conservando todo su contenido para reingresos y consultas | Debe |
| RF-EXP-13 | Mostrar una vista 360 y una línea de tiempo de la trayectoria de la persona funcionaria | Debe |
| RF-EXP-14 | Consultar el expediente tal como estaba en una fecha dada | Debería |
| RF-EXP-15 | Permitir campos adicionales configurables por sección del expediente, sin programación | Debe |
| RF-EXP-16 | Registrar el resultado histórico de evaluaciones del desempeño como dato de entrada para fases posteriores | Debería |
| RF-EXP-17 | Registrar acciones disciplinarias firmes con acceso restringido a roles autorizados | Podría |
| RF-EXP-18 | Comparar los atestados de la persona con los requisitos del puesto y señalar faltantes | Debería |

### 6.2 MOD-DOC — Gestión documental y verificación

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-DOC-01 | Administrar tipos documentales: categoría, subcategoría, obligatoriedad, si requiere verificación o vigencia, formatos y tamaño máximo, plazo de conservación y nivel de confidencialidad | Debe |
| RF-DOC-02 | Cargar documentos desde el autoservicio, la consola de Gestión Humana o por integración; en móvil, convertir fotografías en PDF | Debe |
| RF-DOC-03 | Capturar metadatos: tipo, emisor, número, fecha de emisión, vigencia, origen y atestado asociado | Debe |
| RF-DOC-04 | Versionar documentos, conservando las versiones sustituidas y su motivo | Debe |
| RF-DOC-05 | Ejecutar el flujo de verificación con estados Pendiente, En revisión, Verificado, Rechazado y Requiere subsanación; registrar método (cotejo con original, consulta al emisor, validación de firma digital, consulta en registro público), responsable, fecha y evidencia | Debe |
| RF-DOC-06 | Validar automáticamente la firma digital de los PDF cargados: cadena de confianza nacional, revocación (OCSP/CRL), integridad y vigencia al momento de firma; guardar el resultado | Debe |
| RF-DOC-07 | Calcular la huella SHA-256 al cargar y al verificar cada archivo, y aplicar sello de tiempo; alertar si un archivo no coincide con su huella | Debe |
| RF-DOC-08 | Alertar vencimientos con antelación configurable (por ejemplo 90, 60 y 30 días) y documentos obligatorios faltantes según lista de verificación por puesto | Debe |
| RF-DOC-09 | Generar documentos desde plantillas (constancias, acciones de personal, resoluciones de vacaciones) y firmarlos con firma digital certificada, de forma individual o por lotes | Debe |
| RF-DOC-10 | Incluir en cada documento emitido un folio único y un código QR que dirija a un portal público de verificación con estado (vigente o anulado), datos mínimos y huella | Debe |
| RF-DOC-11 | Anular documentos emitidos con motivo, de modo que la verificación pública refleje el estado | Debe |
| RF-DOC-12 | Aplicar plazos de conservación, impedir la eliminación anticipada y generar actas de eliminación aprobadas | Debería |
| RF-DOC-13 | Visualizar documentos sin descargarlos; en descargas, aplicar marca de agua con usuario y fecha | Debe |
| RF-DOC-14 | Buscar por metadatos y por texto completo, con OCR para documentos escaneados | Debería |
| RF-DOC-15 | Digitalizar masivamente expedientes históricos mediante carga por lotes con índice CSV | Debe |
| RF-DOC-16 | Analizar cada archivo cargado con antivirus antes de almacenarlo | Debe |
| RF-DOC-17 | Configurar por tipo documental e institución el nivel de firma exigido: firma digital certificada, firma electrónica simple o aceptación en la plataforma con evidencia de identidad, fecha y huella | Debe |

### 6.3 MOD-VAC — Vacaciones parametrizables

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-VAC-01 | Crear regímenes de vacaciones con: nombre, base normativa, unidad de cómputo (hábiles o naturales), vigencia, tope por período, máximo de períodos acumulables, fracción mínima, días continuos mínimos y anticipación mínima de solicitud | Debe |
| RF-VAC-02 | Definir por régimen una tabla de tramos “desde–hasta” expresados en antigüedad (años y semanas) o en número de períodos cumplidos, con los días correspondientes; el tramo se evalúa en la fecha de cumplimiento de cada período | Debe |
| RF-VAC-03 | Validar que los tramos sean continuos, sin huecos ni traslapes, y mostrar una vista previa del derecho para antigüedades de ejemplo | Debe |
| RF-VAC-04 | Parametrizar el requisito para el primer período (por ejemplo 50 semanas laboradas) y la base de antigüedad (ingreso, servicio público reconocido, ingreso al régimen) | Debe |
| RF-VAC-05 | Definir reglas de elegibilidad por atributos (condición, clase de puesto, jornada, unidad) para asignación automática de régimen | Debe |
| RF-VAC-06 | Asignar un régimen a todo el personal, a un grupo filtrado o a una persona, con fecha de vigencia y vista previa del impacto antes de confirmar | Debe |
| RF-VAC-07 | Dar prioridad a la asignación individual sobre la masiva, para conservar derechos adquiridos, con justificación y documento de respaldo | Debe |
| RF-VAC-08 | Generar cada período en la fecha de cumplimiento y recalcular automáticamente ante cambios de régimen, de fecha base o de períodos no computables | Debe |
| RF-VAC-09 | Llevar saldos por período, consumir primero el período más antiguo y aplicar el vencimiento configurado | Debe |
| RF-VAC-10 | Alertar a la persona, la jefatura y Gestión Humana cuando un saldo supere el umbral, un período esté por vencer o se exceda la acumulación máxima | Debe |
| RF-VAC-11 | Elaborar el plan anual de vacaciones por unidad, con control de cobertura mínima del servicio | Debería |
| RF-VAC-12 | Calcular los días de una solicitud según jornada y calendario, excluyendo feriados y días no laborables; admitir medios días | Debe |
| RF-VAC-13 | Aprobar solicitudes mediante flujo con delegación; permitir cancelación e interrupción con reintegro de días | Debe |
| RF-VAC-14 | Aplicar vacaciones colectivas o cierres institucionales con rebajo masivo y manejo de saldos insuficientes | Debe |
| RF-VAC-15 | Permitir o impedir saldo negativo (adelanto), con máximo configurable por régimen | Debería |
| RF-VAC-16 | Registrar ajustes manuales con justificación y aprobación de una segunda persona | Debe |
| RF-VAC-17 | Mostrar el calendario de ausencias del equipo a la jefatura | Debe |
| RF-VAC-18 | Calcular los días pendientes al cese y enviarlos al sistema de planilla | Debe |
| RF-VAC-19 | Cargar saldos históricos con reporte de conciliación | Debe |
| RF-VAC-20 | Administrar feriados nacionales, feriados trasladables y asuetos cantonales por año | Debe |
| RF-VAC-21 | Simular el derecho de una persona en una fecha futura | Debería |

### 6.4 MOD-AUT — Autoservicio

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-AUT-01 | Ofrecer un portal adaptable a móvil para la persona funcionaria y la jefatura | Debe |
| RF-AUT-02 | Proponer actualizaciones de datos y atestados que quedan pendientes de validación | Debe |
| RF-AUT-03 | Consultar saldos, períodos, historial y estado de solicitudes | Debe |
| RF-AUT-04 | Descargar constancias firmadas digitalmente bajo demanda | Debe |
| RF-AUT-05 | Brindar a la jefatura la vista de su equipo según permisos | Debe |
| RF-AUT-06 | Delegar aprobaciones por un período definido | Debe |

### 6.5 MOD-FLU — Flujos y aprobaciones

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-FLU-01 | Diseñar flujos con pasos, roles, condiciones, plazos y escalamiento, sin programación | Debe |
| RF-FLU-02 | Concentrar las tareas pendientes en una bandeja única por usuario | Debe |
| RF-FLU-03 | Aprobar o rechazar desde la notificación, con autenticación | Debería |
| RF-FLU-04 | Escalar automáticamente las tareas vencidas | Debe |
| RF-FLU-05 | Conservar el historial completo de cada instancia de flujo | Debe |

### 6.6 MOD-PAR — Parametrización y multiinstitución

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-PAR-01 | Administrar catálogos: niveles académicos, instituciones educativas, países, carreras, emisores, áreas temáticas, cargos o clases de puesto y estructura organizacional jerárquica | Debe |
| RF-PAR-02 | Definir calendarios laborales y jornadas | Debe |
| RF-PAR-03 | Administrar plantillas de documentos con variables | Debe |
| RF-PAR-04 | Administrar plantillas de notificaciones por correo y en la aplicación | Debe |
| RF-PAR-05 | Versionar parámetros con vigencia y conservar su historial | Debe |
| RF-PAR-06 | Importar y exportar parametrizaciones entre ambientes y entre instituciones | Debería |
| RF-PAR-07 | Crear y administrar instituciones con datos aislados; admitir grupos empresariales con varias razones sociales bajo una misma organización | Debe |
| RF-PAR-08 | Aplicar un paquete normativo sectorial (público o privado) al crear una institución y permitir ajustarlo sin afectar a otras | Debe |
| RF-PAR-09 | Configurar la terminología por institución (por ejemplo “persona funcionaria” o “colaborador”, “nombramiento” o “contrato”) en interfaz, documentos y notificaciones | Debe |
| RF-PAR-10 | Configurar la marca por institución: logotipo, colores, dominio y plantillas institucionales | Debe |
| RF-PAR-11 | Ofrecer un asistente de puesta en marcha: estructura, paquete normativo, calendario, roles y carga inicial de personal y saldos mediante plantillas validadas | Debe |
| RF-PAR-12 | Activar o desactivar módulos y funciones por institución | Debe |

### 6.7 MOD-REP — Reportes y analítica

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-REP-01 | Tablero con plantilla activa, rotación, antigüedad promedio, horas de capacitación por persona, porcentaje de documentos verificados y pasivo de vacaciones en días | Debe |
| RF-REP-02 | Reportes estándar: saldos de vacaciones, vencimientos, atestados por persona, horas de capacitación por modalidad | Debe |
| RF-REP-03 | Generador de reportes ad hoc con exportación a Excel, CSV y PDF | Debería |
| RF-REP-04 | Análisis de brechas de competencias frente al perfil del puesto | Podría |

### 6.8 MOD-INT — Integraciones

Detalladas en la sección 9 (RF-INT-01 a RF-INT-10).

### 6.9 MOD-SEG — Seguridad y auditoría

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-SEG-01 | Autenticar mediante el proveedor de identidad de cada institución (Entra ID, Google, Okta u otro compatible con OIDC o SAML) o con cuentas locales, siempre con MFA obligatoria | Debe |
| RF-SEG-02 | Controlar el acceso por rol, por población (unidad o grupo) y por campo | Debe |
| RF-SEG-03 | Enmascarar datos sensibles según rol | Debe |
| RF-SEG-04 | Impedir que una misma persona registre y apruebe la misma transacción | Debe |
| RF-SEG-05 | Registrar en una bitácora inmutable toda consulta, creación, modificación, descarga y firma | Debe |
| RF-SEG-06 | Gestionar consentimiento informado y solicitudes de acceso, rectificación y supresión de datos | Debe |
| RF-SEG-07 | Separar la administración en dos niveles: administrador de la plataforma y administrador de cada institución, sin acceso de una institución a los datos de otra | Debe |
| RF-SEG-08 | Permitir el acceso de soporte técnico a los datos de una institución solo con autorización temporal otorgada por ella y registrada en bitácora | Debe |

### 6.10 MOD-IA — Innovación e inteligencia asistida

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-IA-01 | Extraer automáticamente los datos de títulos, certificados y constancias cargados (institución, grado, fecha, horas, emisor) y proponerlos para que la persona los confirme | Debería |
| RF-IA-02 | Ofrecer un asistente conversacional para consultar saldos, estado de trámites y políticas, e iniciar solicitudes, limitado a los datos que el usuario puede ver | Debería |
| RF-IA-03 | Detectar anomalías en documentos (fechas imposibles, emisor no catalogado, archivo duplicado entre personas, metadatos alterados) y enviarlos a revisión humana | Debería |
| RF-IA-04 | Recomendar capacitación según las brechas entre los atestados y el perfil del puesto | Podría |
| RF-IA-05 | Estimar el riesgo de acumulación de vacaciones por persona y unidad y sugerir fechas para el plan anual | Podría |
| RF-IA-06 | Emitir certificados de capacitación y constancias como credenciales verificables (W3C Verifiable Credentials u Open Badges) que la persona pueda presentar a otros empleadores | Podría |
| RF-IA-07 | Generar reportes a partir de preguntas en lenguaje natural, respetando los permisos del usuario | Podría |

## 7. Requerimientos no funcionales

Los requisitos no funcionales fijan metas medibles; se proponen valores iniciales que el equipo debe confirmar en la fase de arquitectura.

| ID | Categoría | Requerimiento y métrica |
| --- | --- | --- |
| RNF-USA-01 | Usabilidad | Las tareas frecuentes (solicitar vacaciones, cargar un atestado, aprobar) se completan en tres pasos o menos y en menos de 2 minutos por un usuario sin capacitación |
| RNF-USA-02 | Usabilidad | Interfaz adaptable a escritorio, tableta y teléfono; sistema de diseño institucional único |
| RNF-USA-03 | Accesibilidad | Cumplimiento de WCAG 2.1 nivel AA |
| RNF-USA-04 | Usabilidad | Mensajes de error en lenguaje claro, con la acción correctiva indicada; ayuda contextual en cada formulario |
| RNF-DAT-01 | Datos | Identificador único por persona; validación de formato de cédula y DIMEX; sin duplicados |
| RNF-DAT-02 | Datos | Toda entidad histórica con vigencia desde–hasta; ninguna actualización destruye el valor anterior |
| RNF-DAT-03 | Datos | Clasificación de cada campo por sensibilidad (público, interno, confidencial, sensible) |
| RNF-SEG-01 | Seguridad | Cifrado en tránsito TLS 1.2 o superior y en reposo; conexiones a SQL Server con Encrypt=True; secretos en bóveda, nunca en texto plano |
| RNF-SEG-02 | Seguridad | Consultas parametrizadas exclusivamente; cumplimiento de OWASP ASVS nivel 2 |
| RNF-SEG-03 | Seguridad | Bitácora inmutable (solo inserción) conservada por el plazo que defina el Archivo Central, con al menos 5 años propuestos |
| RNF-SEG-04 | Seguridad | Pruebas de penetración antes de producción y anualmente |
| RNF-REN-01 | Rendimiento | Consulta del expediente en menos de 2 segundos (percentil 95) con 500 usuarios concurrentes por institución |
| RNF-REN-02 | Rendimiento | Recálculo masivo de saldos para toda la planilla en menos de 5 minutos |
| RNF-DIS-01 | Disponibilidad | 99,5 % mensual en horario laboral; RPO 15 minutos y RTO 4 horas |
| RNF-ARQ-01 | Arquitectura | Alineada al stack institucional: .NET 10, Angular, SQL Server; despliegue en contenedores; repositorio y CI/CD en Azure DevOps |
| RNF-ARQ-02 | Arquitectura | Almacenamiento de archivos fuera de la base de datos (almacenamiento de objetos) con la huella y los metadatos en la base |
| RNF-INT-01 | Interoperabilidad | API REST documentada con OpenAPI 3, versionada, autenticada con OAuth 2.0 (credenciales de cliente por institución); eventos asíncronos idempotentes |
| RNF-CON-01 | Conservación | Documentos firmados en PDF con firma de largo plazo, verificable después del vencimiento del certificado del firmante |
| RNF-MAN-01 | Mantenibilidad | Cobertura de pruebas automatizadas de al menos 80 % en el motor de vacaciones y en las reglas de verificación |
| RNF-AUD-01 | Auditoría | Toda parametrización registra quién la cambió, cuándo y el valor anterior |
| RNF-MT-01 | Multiinstitución | Aislamiento lógico de datos por institución mediante seguridad a nivel de fila en SQL Server y filtro obligatorio en la capa de acceso; opción de base de datos dedicada para instituciones que lo exijan |
| RNF-MT-02 | Multiinstitución | Llaves de cifrado y contenedores de archivos separados por institución |
| RNF-MT-03 | Multiinstitución | Respaldo, restauración y exportación completa de los datos de una institución sin afectar a las demás, incluida la entrega de sus datos al terminar el servicio |
| RNF-MT-04 | Multiinstitución | Pruebas automatizadas que verifiquen en cada versión que ninguna consulta devuelve datos de otra institución |
| RNF-USA-05 | Usabilidad | Puntaje SUS (System Usability Scale) de 80 o más, medido con usuarios del sector público y del privado antes de cada liberación mayor |
| RNF-USA-06 | Usabilidad | Una organización nueva queda operando con el asistente de puesta en marcha en un día hábil, sin intervención del equipo técnico; interfaz preparada para varios idiomas (español e inglés inicialmente) |
| RNF-IA-01 | IA responsable | Toda función de IA propone y nunca decide sola; muestra el origen de cada sugerencia, registra la decisión humana, no usa datos de una institución para entrenar modelos ni los comparte con otra, y puede desactivarse por institución |
| RNF-ARQ-03 | Arquitectura | El mismo producto se despliega como servicio en la nube (SaaS) o instalado en la infraestructura de la institución, sin ramas de código distintas |

## 8. Historias de usuario

Se proponen 43 historias en ocho épicas, cada una con criterios de aceptación verificables (formato Dado–Cuando–Entonces) y su trazabilidad a los requerimientos.

### Épica E1 — Expediente electrónico

**HU-EXP-01 · Consultar mi expediente** (RF-EXP-13, RF-AUT-01) — Como persona funcionaria, quiero ver mi expediente completo en una sola pantalla, para conocer la información que la institución tiene sobre mí.

- Dado que inicio sesión con Entra ID y MFA, cuando abro “Mi expediente”, entonces veo datos personales, nombramientos, atestados, vacaciones y documentos, organizados por pestañas.
- Cada atestado muestra su estado de verificación (Pendiente, Verificado, Rechazado).
- La línea de tiempo muestra nombramientos, grados, certificaciones y ceses en orden cronológico.

**HU-EXP-02 · Registrar un grado académico** (RF-EXP-04, RF-DOC-05) — Como persona funcionaria, quiero registrar un nuevo título con su documento, para que se considere en mi expediente.

- Dado el formulario de grado, cuando elijo el nivel (por ejemplo Maestría), entonces el sistema exige institución, carrera, fecha de obtención, número de registro y el título en PDF.
- Si la institución es extranjera, el sistema exige el documento de reconocimiento o equiparación.
- Al guardar, el registro queda “Pendiente de verificación” y se crea una tarea para Gestión Humana.
- El grado no se considera en reportes oficiales hasta estar verificado.

**HU-EXP-03 · Registrar capacitación con horas** (RF-EXP-08) — Como persona funcionaria, quiero registrar un curso con su modalidad y horas, para acumular mi historial de formación.

- El campo modalidad solo admite Aprovechamiento, Participación, Asistencia o Impartido, según el catálogo.
- Las horas son obligatorias, numéricas, mayores que cero y con hasta un decimal.
- Dado un curso verificado, entonces mis totales de horas se actualizan por modalidad, área temática y año.
- Si la fecha final es anterior a la inicial, el sistema rechaza el registro con un mensaje claro.

**HU-EXP-04 · Registrar experiencia laboral** (RF-EXP-06) — Como analista de Gestión Humana, quiero registrar la experiencia previa con su constancia, para calcular la experiencia acumulada.

- Dado dos experiencias con fechas traslapadas, cuando el sistema calcula el total, entonces cuenta el período traslapado una sola vez.
- El total se muestra en años, meses y días, separado por tipo (profesional, técnica, docente, de jefatura).

**HU-EXP-05 · Registrar certificaciones con vencimiento** (RF-EXP-07, RF-DOC-08) — Como persona funcionaria, quiero registrar una certificación profesional con su fecha de vencimiento, para recibir avisos antes de que expire.

- Dado una certificación con vencimiento, cuando faltan 90, 60 y 30 días, entonces recibo una notificación y mi jefatura la recibe a los 30 días.
- Al vencer, la certificación cambia a estado “Vencida” y deja de computarse como vigente.

**HU-EXP-06 · Reconocer antigüedad en el sector público** (RF-EXP-05) — Como analista de Gestión Humana, quiero registrar el tiempo servido en otras instituciones con su certificación, para que se use en el cálculo de derechos.

- Al aprobar el reconocimiento, la fecha base de antigüedad se recalcula y queda registrada con vigencia y documento de respaldo.
- Las licencias sin goce de salario registradas desplazan la fecha base en la cantidad de días no computables.
- El cambio dispara el recálculo de vacaciones (HU-VAC-09).

**HU-EXP-07 · Cesar y reingresar** (RF-EXP-12, RF-EXP-01) — Como analista de Gestión Humana, quiero registrar un cese y, si la persona reingresa, reactivar su mismo expediente.

- Al registrar el cese, el expediente pasa a “Pasivo”, se cierran nombramientos vigentes y se calcula la liquidación de vacaciones.
- Dado un reingreso con la misma identificación, el sistema reabre el expediente existente y nunca crea un duplicado.

### Épica E2 — Documentos y verificación

**HU-DOC-01 · Configurar tipos documentales** (RF-DOC-01) — Como administrador funcional, quiero definir los tipos documentales y sus reglas, para que cada carga cumpla los requisitos.

- Puedo indicar por tipo: categoría, obligatoriedad por puesto, si requiere verificación, si tiene vigencia, formatos, tamaño máximo, plazo de conservación y confidencialidad.
- Un tipo con documentos asociados no se elimina; solo se inactiva.

**HU-DOC-02 · Verificar un atestado** (RF-DOC-05) — Como analista de Gestión Humana, quiero revisar un documento pendiente y dejar constancia del método de verificación.

- En la bandeja veo los documentos pendientes ordenados por antigüedad, con visor integrado.
- Para marcar “Verificado” debo elegir el método (cotejo con original, consulta al emisor, firma digital válida, registro público) y, si aplica, adjuntar evidencia.
- Para rechazar o pedir subsanación debo escribir el motivo; la persona funcionaria recibe la notificación.
- No puedo verificar un documento que yo mismo cargué (segregación de funciones).

**HU-DOC-03 · Validar firma digital automáticamente** (RF-DOC-06) — Como analista, quiero que el sistema valide la firma digital de los PDF que se carguen, para no revisarla manualmente.

- Dado un PDF firmado con certificado de la jerarquía nacional vigente al momento de firma y sin alteraciones, entonces el sistema propone “Firma válida” con firmante, fecha y emisor.
- Si el certificado estaba revocado o el documento fue modificado después de firmarse, el sistema marca “Firma no válida” y lo envía a revisión manual.
- La firma solo visual (imagen) no se considera firma digital.

**HU-DOC-04 · Emitir una constancia verificable** (RF-DOC-09, RF-DOC-10) — Como persona funcionaria, quiero descargar una constancia laboral firmada digitalmente, para presentarla ante terceros.

- La constancia se genera desde plantilla, con folio único, código QR y firma digital certificada de la jefatura autorizada.
- El tiempo de entrega, cuando la firma es automática con sello institucional, es inferior a 1 minuto.

**HU-DOC-05 · Verificar una constancia como tercero** (RF-DOC-10, RF-DOC-11) — Como verificador externo, quiero escanear el QR de una constancia, para confirmar que es auténtica y vigente.

- El portal público muestra: folio, tipo de documento, nombre de la persona, fecha de emisión, estado (Vigente o Anulado) y huella SHA-256.
- No muestra salarios, identificación completa ni otros datos sensibles.
- Puedo subir el PDF recibido y el sistema me indica si su huella coincide con la emitida.
- El portal limita las consultas por dirección IP para impedir la enumeración de folios.

**HU-DOC-06 · Digitalizar expedientes históricos** (RF-DOC-15) — Como analista, quiero cargar por lotes los expedientes escaneados con un índice CSV, para eliminar el archivo físico.

- El sistema valida cada fila del índice y genera un reporte de cargados, rechazados y motivos.
- Cada documento queda con huella, metadatos y estado “Digitalizado — pendiente de cotejo”.

### Épica E3 — Parametrización de vacaciones

**HU-VAC-01 · Crear un régimen de vacaciones** (RF-VAC-01) — Como administrador funcional de Gestión Humana, quiero crear un régimen con sus reglas, para reflejar cada base normativa.

- Debo indicar nombre, base normativa, unidad de cómputo, vigencia, tope por período, máximo de períodos acumulables, fracción mínima y anticipación mínima.
- Ejemplo de aceptación: puedo crear “Ley Marco de Empleo Público” con tope de 20 días hábiles y máximo de 2 períodos acumulables.
- Un régimen con personas asignadas no se modifica retroactivamente: el cambio crea una nueva versión con fecha de vigencia.

**HU-VAC-02 · Definir tramos por antigüedad** (RF-VAC-02, RF-VAC-03) — Como administrador funcional, quiero definir cuántos días corresponden a cada rango de años de servicio.

- Puedo agregar, editar y eliminar tramos con “desde” y “hasta” en años y semanas.
- Ejemplo de aceptación (escala del Servicio Civil, expresada en períodos cumplidos de 50 semanas): períodos 1 a 5 → 15 días hábiles; períodos 6 a 10 → 20 días hábiles; período 11 en adelante → un mes, equivalente a 26 días hábiles si se fracciona.
- Si dejo un hueco o un traslape entre tramos, el sistema impide guardar e indica el rango en conflicto.
- La vista previa muestra los días para 1, 5, 10 y 20 años de antigüedad antes de guardar.

**HU-VAC-03 · Asignar un régimen a todo el personal** (RF-VAC-06) — Como jefatura de Gestión Humana, quiero asignar un régimen a toda la planilla de una sola vez.

- Antes de confirmar veo cuántas personas cambian de régimen y cuántos días varía el derecho de cada una.
- Las personas con asignación individual vigente se excluyen por defecto y se listan aparte.
- La operación queda registrada con fecha de vigencia, responsable y oficio de respaldo.

**HU-VAC-04 · Asignar un régimen a una persona** (RF-VAC-06, RF-VAC-07) — Como analista de Gestión Humana, quiero asignar un régimen específico a una persona, para respetar sus derechos adquiridos.

- Debo adjuntar la justificación y el documento de respaldo.
- La asignación individual prevalece sobre cualquier asignación masiva o por regla posterior, salvo que se retire expresamente.

**HU-VAC-05 · Asignar por reglas de elegibilidad** (RF-VAC-05) — Como administrador funcional, quiero que las personas nuevas reciban su régimen automáticamente según su condición y clase de puesto.

- Dado un nombramiento nuevo que cumple una regla, el régimen se asigna desde la fecha de ingreso.
- Si una persona cumple dos reglas, se aplica la de mayor prioridad configurada y se registra cuál fue.

### Épica E4 — Operación de vacaciones

**HU-VAC-06 · Solicitar vacaciones** (RF-VAC-12, RF-AUT-03) — Como persona funcionaria, quiero solicitar vacaciones eligiendo fechas en un calendario, para tramitarlas sin papel.

- El sistema calcula los días según mi jornada, excluyendo feriados y días no laborables, y muestra el saldo resultante por período.
- Si la solicitud excede mi saldo disponible y el régimen no permite adelanto, no puedo enviarla.
- Si no cumple la anticipación mínima o la fracción mínima del régimen, el sistema lo indica antes de enviar.

**HU-VAC-07 · Aprobar vacaciones** (RF-VAC-13, RF-VAC-17) — Como jefatura, quiero aprobar o rechazar solicitudes viendo el calendario de mi equipo.

- La solicitud muestra el saldo de la persona y quién más del equipo estará ausente en esas fechas.
- Al aprobar, se rebajan los días del período más antiguo y se genera la resolución firmada.
- Si no respondo en el plazo configurado, la solicitud escala a mi superior.

**HU-VAC-08 · Interrumpir vacaciones** (RF-VAC-13) — Como jefatura, quiero interrumpir vacaciones en curso por necesidad del servicio, reintegrando los días no disfrutados.

- Los días posteriores a la fecha de interrupción vuelven al período del que se rebajaron, con motivo registrado.

**HU-VAC-09 · Generar y recalcular períodos** (RF-VAC-08, RF-VAC-09) — Como sistema, debo generar cada período en la fecha de cumplimiento y recalcularlo ante cambios.

- Dado que una persona cumple su aniversario, se crea el período con los días del tramo que corresponde a su antigüedad, limitado por el tope del régimen.
- Dado un cambio retroactivo de fecha base o de régimen, los períodos afectados se recalculan y la diferencia queda registrada como ajuste.
- Ejemplo: con el régimen de tope 20 días, una persona con 12 años que no tenga derecho adquirido recibe 20 días, no 26.

**HU-VAC-10 · Alertar saldos acumulados** (RF-VAC-10) — Como jefatura de Gestión Humana, quiero recibir alertas de personas que superan la acumulación permitida, para asegurar el descanso efectivo.

- Semanalmente recibo la lista de personas con más períodos acumulados que el máximo del régimen y de períodos por vencer en 60 días.

**HU-VAC-11 · Aplicar un cierre institucional** (RF-VAC-14) — Como jefatura de Gestión Humana, quiero rebajar masivamente los días de un cierre de fin de año.

- Veo antes de confirmar a quiénes les falta saldo y elijo el tratamiento (adelanto, permiso con goce u otro configurado).
- Se excluye automáticamente a quien tenga incapacidad o licencia en esas fechas.

**HU-VAC-12 · Elaborar el plan anual** (RF-VAC-11) — Como jefatura, quiero programar las vacaciones del año de mi equipo, garantizando la cobertura mínima.

- El sistema advierte cuando la ausencia simultánea supera el porcentaje máximo definido para la unidad.

### Épica E5 — Autoservicio y flujos

**HU-AUT-01 · Actualizar mis datos** (RF-AUT-02) — Como persona funcionaria, quiero actualizar mi dirección y contactos de emergencia, para mantener mi información al día.

- Los campos de bajo riesgo se actualizan de inmediato y quedan en bitácora; los demás quedan pendientes de validación.

**HU-AUT-02 · Delegar aprobaciones** (RF-AUT-06) — Como jefatura, quiero delegar mis aprobaciones durante mis vacaciones.

- La delegación tiene fecha de inicio y fin y la persona delegada no puede aprobar sus propias solicitudes.

**HU-FLU-01 · Configurar un flujo** (RF-FLU-01) — Como administrador funcional, quiero diseñar el flujo de aprobación de cada trámite sin programar.

- Puedo definir pasos, responsables por rol o por jerarquía, condiciones, plazos y escalamiento, y versionar el flujo.

### Épica E6 — Integración con reclutamiento

**HU-INT-01 · Crear el expediente desde reclutamiento** (RF-INT-01, RF-INT-02) — Como analista de Gestión Humana, quiero que el expediente se cree automáticamente cuando reclutamiento registre a la persona seleccionada.

- Al recibir el evento “Persona seleccionada”, se crea un expediente en estado “Preingreso” con datos personales, atestados y documentos del concurso.
- Si ya existe un expediente con esa identificación, se actualiza el existente y se registran las diferencias.
- Los atestados ya verificados en reclutamiento conservan su estado, método, responsable y fecha.

**HU-INT-02 · Formalizar el ingreso** (RF-INT-03) — Como analista, quiero completar el nombramiento de una persona en preingreso, para activar su expediente.

- Al registrar la acción de personal, el expediente pasa a “Activo”, se asigna el régimen de vacaciones por regla y se notifica a reclutamiento el cierre del proceso.

**HU-INT-03 · Consultar elegibles internos** (RF-INT-05) — Como sistema de reclutamiento, quiero consultar los atestados verificados de personas funcionarias, para concursos internos.

- La API entrega solo atestados verificados y datos autorizados, con el consentimiento registrado de la persona.

### Épica E7 — Seguridad y reportes

**HU-SEG-01 · Auditar accesos al expediente** (RF-SEG-05) — Como auditoría interna, quiero consultar quién accedió a un expediente y qué hizo.

- La bitácora muestra usuario, fecha y hora, acción, campo o documento y dirección IP; nadie puede modificarla ni borrarla.

**HU-SEG-02 · Restringir datos sensibles** (RF-SEG-02, RF-SEG-03) — Como persona funcionaria, quiero que mi jefatura no vea mis datos sensibles, para proteger mi privacidad.

- La jefatura ve datos laborales y vacaciones de su equipo, pero no beneficiarios, dirección ni documentos confidenciales.

**HU-REP-01 · Tablero de capital humano** (RF-REP-01) — Como jefatura de Gestión Humana, quiero un tablero con indicadores clave, para tomar decisiones con datos.

- El tablero muestra plantilla activa, rotación anual, antigüedad promedio, horas de capacitación por persona, documentos verificados y pasivo de vacaciones, filtrable por unidad y fecha.

**HU-REP-02 · Reporte de saldos de vacaciones** (RF-REP-02) — Como analista, quiero exportar los saldos por persona y período, para conciliar con planilla.

- El reporte se exporta a Excel y CSV con totales por unidad y coincide con los saldos que ve cada persona.

### Épica E8 — Multiinstitución e innovación

**HU-PAR-01 · Poner en marcha una organización nueva** (RF-PAR-07, RF-PAR-08, RF-PAR-11) — Como administrador de la plataforma, quiero crear una institución y que su administrador la deje operando con un asistente, para incorporar clientes sin intervención técnica.

- Al crear la institución elijo el sector (público o privado) y el sistema aplica el paquete normativo correspondiente.
- El asistente guía por estructura organizacional, calendario y feriados, roles, carga de personal y saldos iniciales con plantillas validadas, mostrando los errores por fila.
- Al terminar, la institución puede tramitar una solicitud de vacaciones de prueba completa.

**HU-PAR-02 · Adaptar terminología y marca** (RF-PAR-09, RF-PAR-10) — Como administrador de una empresa privada, quiero que el sistema hable de “colaborador” y “contrato” y muestre mi logotipo, para que mi personal lo reconozca como propio.

- El cambio se refleja en menús, formularios, documentos generados y notificaciones.
- Ninguna otra institución se ve afectada.

**HU-PAR-03 · Activar solo los módulos necesarios** (RF-PAR-12) — Como administrador de institución, quiero activar únicamente los módulos que uso, para mantener la interfaz simple.

- Un módulo desactivado desaparece de menús, permisos y API para esa institución; sus datos se conservan.

**HU-SEG-03 · Aislar los datos entre instituciones** (RF-SEG-07, RF-SEG-08, RNF-MT-01) — Como institución cliente, quiero la garantía de que ninguna otra organización ni el proveedor vean mis datos sin mi autorización.

- Un usuario de la institución A que intente abrir un expediente de la institución B recibe “no encontrado” y el intento queda en bitácora.
- El soporte técnico solo accede con una autorización temporal otorgada por la institución, que vence automáticamente.

**HU-DOC-07 · Definir el nivel de firma** (RF-DOC-17) — Como administrador de institución, quiero definir qué tipo de firma exige cada documento, para cumplir mi marco legal sin costos innecesarios.

- En instituciones del sector público, los tipos marcados como documento público exigen firma digital certificada y esa exigencia no puede rebajarse.
- En empresas privadas puedo elegir firma digital certificada, firma electrónica simple o aceptación en la plataforma.

**HU-IA-01 · Prellenar un atestado desde su documento** (RF-IA-01) — Como persona colaboradora, quiero subir mi título y que el sistema complete el formulario, para registrarlo en segundos.

- Al subir el PDF o la fotografía, el sistema propone institución, grado, carrera y fecha, marcando cada campo como sugerido.
- Puedo corregir cualquier campo y nada se guarda sin mi confirmación.
- Si la confianza en un campo es baja, el campo queda vacío y resaltado.

**HU-IA-02 · Consultar al asistente** (RF-IA-02) — Como persona colaboradora, quiero preguntar “¿cuántos días de vacaciones tengo?” y recibir la respuesta con su detalle.

- El asistente responde con el saldo por período y un enlace a la pantalla correspondiente.
- Si pregunto por datos de otra persona sin permiso, indica que no puede mostrarlos.
- Puedo iniciar una solicitud desde la conversación; se confirma en el formulario estándar.

**HU-IA-03 · Señalar documentos sospechosos** (RF-IA-03) — Como analista, quiero que el sistema me advierta de documentos con indicios de alteración, para enfocar la revisión.

- Cada alerta indica su motivo (por ejemplo, el mismo archivo cargado por dos personas) y nunca rechaza el documento por sí sola.

## 9. Integración con el sistema de reclutamiento

El expediente nace en el sistema de reclutamiento: cuando un concurso designa a la persona seleccionada, sus datos, atestados y documentos ya verificados pasan a Gestión Humana sin recaptura, y Gestión Humana devuelve el estado del ingreso. La integración combina eventos asíncronos (para el traspaso) y una API de consulta (para concursos internos).

&#91;embedded content: flujo de integración reclutamiento → gestión humana · 2 eventos, 3 sistemas\]

Desde el ingreso formalizado, Gestión Humana es la fuente de verdad del expediente; reclutamiento conserva únicamente el historial del concurso.

### 9.1 Requerimientos de integración

| ID | Requerimiento | Prioridad |
| --- | --- | --- |
| RF-INT-01 | Recibir el evento “Persona seleccionada” y crear o actualizar el expediente en estado Preingreso | Debe |
| RF-INT-02 | Recibir atestados y archivos conservando estado de verificación, método, responsable, fecha y huella; recalcular la huella al recibir y rechazar el archivo si no coincide | Debe |
| RF-INT-03 | Notificar a reclutamiento “Ingreso formalizado” o “Ingreso no concretado” con motivo | Debe |
| RF-INT-04 | Compartir catálogos (niveles académicos, instituciones, carreras, puestos, tipos documentales) con una sola fuente de verdad, ubicada en Gestión Humana | Debe |
| RF-INT-05 | Exponer una API de consulta de atestados verificados de personas funcionarias para concursos internos, sujeta al consentimiento registrado | Debería |
| RF-INT-06 | Crear, actualizar y deshabilitar la cuenta en el proveedor de identidad de cada institución (Entra ID u otro compatible con SCIM) según ingreso, cambio de unidad y cese | Debería |
| RF-INT-07 | Enviar a planilla las novedades de ingreso, cese, vacaciones disfrutadas y liquidación de vacaciones | Debe |
| RF-INT-08 | Integrar el servicio de firma digital certificada y de sello de tiempo para validar y emitir documentos | Debe |
| RF-INT-09 | Publicar una API abierta y webhooks por institución para conectar planillas, ERP, sistemas de reclutamiento de terceros y otras aplicaciones | Debe |
| RF-INT-10 | Configurar por institución conectores de exportación a planilla (archivo plano con diseño configurable o API) | Debería |

### 9.2 Contrato de eventos

| Evento | Emisor → receptor | Contenido mínimo |
| --- | --- | --- |
| PersonaSeleccionada | Reclutamiento → Gestión Humana | Identificador del concurso, identificación y datos personales, puesto y unidad, fecha prevista de ingreso, atestados con estado de verificación, documentos con huella y ubicación temporal de descarga |
| SeleccionAnulada | Reclutamiento → Gestión Humana | Identificador del concurso, identificación, motivo |
| IngresoFormalizado | Gestión Humana → Reclutamiento | Identificador del concurso, identificación, número de acción de personal, fecha efectiva |
| IngresoNoConcretado | Gestión Humana → Reclutamiento | Identificador del concurso, identificación, motivo |
| AtestadoVerificado | Gestión Humana → Reclutamiento | Identificación, tipo y datos del atestado, fecha de verificación (mantiene actualizado el perfil para concursos internos) |

### 9.3 Reglas técnicas

- Patrón de bandeja de salida (*outbox*) en el emisor y de bandeja de entrada idempotente en el receptor: cada evento lleva clave de idempotencia e identificador de correlación.
- Reintentos con espera exponencial y cola de mensajes fallidos con alerta a soporte.
- Los archivos se copian al almacenamiento de Gestión Humana; no se guardan enlaces al sistema de origen.
- Autenticación de servicio a servicio con credenciales de cliente de Entra ID y TLS 1.2 o superior.
- Versionado del contrato (v1, v2) y catálogo de errores documentado en OpenAPI y AsyncAPI.

Las organizaciones que usen otro sistema de reclutamiento se integran con el mismo contrato de eventos, publicado como parte de la API abierta (RF-INT-09); el sistema de reclutamiento propio queda como la integración de referencia.

## 10. Modelo de datos conceptual

Los saldos de vacaciones se modelan como un libro de movimientos: el saldo nunca se edita, se calcula como la suma de acumulaciones, disfrutes, ajustes, reintegros, vencimientos y liquidaciones. Esto garantiza auditoría completa y recálculos reproducibles.

| Entidad | Atributos principales | Relaciones |
| --- | --- | --- |
| Persona | Tipo y número de identificación, nombre, fecha de nacimiento, sexo, nacionalidad | 1 a 1 con Expediente |
| Expediente | Estado (Preingreso, Activo, Pasivo), fecha base de antigüedad, fecha de ingreso | 1 a N con todas las entidades de atestados, documentos y nombramientos |
| Nombramiento | Puesto, clase, unidad, jornada, condición, acción de personal, vigencia desde–hasta | N a 1 con Puesto y Unidad organizacional |
| Grado académico | Nivel, carrera, institución, país, fecha, registro, equiparación, estado de verificación | N a 1 con Expediente; 1 a N con Documento |
| Experiencia | Empleador, sector, puesto, tipo, fechas, funciones | Idem |
| Certificación | Emisor, código, emisión, vencimiento, enlace de verificación | Idem |
| Capacitación | Nombre, institución, modalidad, horas, fechas, área, financiamiento | Idem |
| Idioma y Colegiatura | Nivel MCER; colegio, carné, estado, vencimiento | Idem |
| Competencia | Código, nombre, nivel | N a N con atestados y con Puesto |
| Tipo documental | Categoría, reglas de carga, verificación, vigencia, conservación, confidencialidad | 1 a N con Documento |
| Documento y Versión | Metadatos, ubicación en almacenamiento, huella SHA-256, sello de tiempo, resultado de firma | 1 a N con Verificación |
| Verificación | Estado, método, responsable, fecha, evidencia, motivo | N a 1 con Documento |
| Documento emitido | Folio, código QR, plantilla, firmante, huella, estado (Vigente, Anulado) | N a 1 con Expediente |
| Régimen de vacaciones (versión) | Base normativa, unidad, tope, acumulación máxima, fracción mínima, requisito inicial, vigencia | 1 a N con Tramo y con Regla de elegibilidad |
| Tramo | Desde, hasta (años y semanas o períodos), días | N a 1 con Régimen |
| Asignación de régimen | Origen (individual, masiva, regla), prioridad, vigencia, justificación, documento | N a 1 con Expediente y con Régimen |
| Período de vacaciones | Número, fecha de cumplimiento, días otorgados, fecha de vencimiento | 1 a N con Movimiento |
| Movimiento de vacaciones | Tipo (acumulación, disfrute, ajuste, reintegro, vencimiento, liquidación), días, fecha, origen | N a 1 con Período; opcional con Solicitud |
| Solicitud de vacaciones | Fechas, días calculados, estado, instancia de flujo | 1 a N con Movimiento |
| Calendario laboral y Feriado | Jornada, días laborables; feriados por año, trasladables y asuetos | Usados por el cálculo de días |
| Instancia de flujo | Flujo, versión, paso actual, responsables, plazos, historial | Genérica para cualquier trámite |
| Bitácora | Usuario, fecha y hora, acción, entidad, campo, valor anterior y nuevo, IP | Solo inserción |
| Evento de integración | Tipo, carga útil, clave de idempotencia, estado, reintentos, correlación | Bandeja de salida y de entrada |
| Institución | Nombre, sector (público o privado), cédula jurídica, marca, proveedor de identidad, módulos activos, estado | Raíz de todas las demás entidades; toda tabla lleva su identificador |
| Paquete normativo | Sector, versión, regímenes, tipos documentales, niveles de firma y catálogos incluidos | Se copia a la Institución al crearla; luego evoluciona por separado |
| Diccionario de términos | Clave del término, texto en singular y plural, idioma | N a 1 con Institución |
| Sugerencia de IA | Función, entrada, propuesta, confianza, decisión humana, responsable, fecha | Vinculada al registro o documento sobre el que se propuso |

## 11. Priorización, fases y decisiones pendientes

La versión 1 debe entregar el expediente, la verificación documental y el motor de vacaciones completos, porque son los tres elementos que eliminan el papel y el cálculo manual; la emisión con QR y la analítica avanzada pueden seguir.

| Fase | Alcance | Historias |
| --- | --- | --- |
| Fase 0 — Descubrimiento | Confirmación normativa de ambos sectores, inventario de expedientes físicos de la institución piloto, análisis técnico del sistema de reclutamiento, prototipos de pantallas probados con usuarios públicos y privados | — |
| Fase 1 — Producto mínimo | Arquitectura multiinstitución desde el inicio, paquetes normativos, terminología y marca; expediente, carga y verificación documental con huella, regímenes, tramos, asignación, períodos, solicitudes y aprobaciones, seguridad y bitácora, integración básica con reclutamiento, carga inicial de saldos | HU-PAR-01 y 02, HU-SEG-01 a 03, HU-EXP-01 a 07, HU-DOC-01 a 03, 06 y 07, HU-VAC-01 a 07 y 09, HU-INT-01 y 02 |
| Fase 2 — Consolidación e innovación | Emisión firmada con QR y portal de verificación, plan anual, cierres colectivos, interrupciones, alertas, autoservicio completo, delegación, tablero y reportes, aprovisionamiento de identidad, interfaz con planilla, API abierta, activación de módulos, prellenado de atestados, asistente conversacional y detección de anomalías | HU-DOC-04 y 05, HU-VAC-08, 10 a 12, HU-AUT-01 y 02, HU-FLU-01, HU-REP-01 y 02, HU-INT-03, HU-PAR-03, HU-IA-01 a 03 |
| Fase 3 — Evolución | OCR y búsqueda de texto completo, competencias y brechas, recomendaciones de capacitación, predicción de acumulación, credenciales verificables, reportes en lenguaje natural, evaluación del desempeño, acciones disciplinarias | RF-DOC-14, RF-EXP-10, RF-EXP-17, RF-REP-03, RF-REP-04, RF-IA-04 a RF-IA-07 |

### Decisiones pendientes

- [ ] Confirmar con Asesoría Legal el régimen de vacaciones aplicable, los derechos adquiridos y el reconocimiento de antigüedad de otras instituciones.
- [ ] Documentar la tecnología del sistema de reclutamiento (API, base de datos o mensajería) y su modelo de atestados.
- [ ] Definir si el sistema se construye como módulo de SIGESTI/GRH o como solución independiente.
- [ ] Elegir el mecanismo de firma de documentos emitidos: firma digital de persona física de la jefatura o sello electrónico institucional para la emisión automática.
- [ ] Acordar con el Archivo Central la tabla de plazos de conservación por tipo documental.
- [ ] Cuantificar el volumen de expedientes físicos a digitalizar.
- [ ] Definir la política de adelanto de vacaciones y el tratamiento de cierres colectivos sin saldo.
- [ ] Identificar el sistema de planilla destino y el formato de intercambio.
- [ ] Definir qué datos personales puede actualizar la persona funcionaria sin validación.

* [ ] Definir el modelo comercial (licencia por persona activa, por módulo o por institución) y las modalidades SaaS e instalada.
* [ ] Seleccionar el proveedor de IA y confirmar la residencia de los datos y la no utilización de estos para entrenamiento.
* [ ] Identificar una empresa privada piloto para validar el paquete del Código de Trabajo junto con la institución pública piloto.

## 12. Fuentes consultadas

Normativa

- [Ley N.º 10159, Ley Marco de Empleo Público (MICITT)](https://www.micitt.go.cr/sites/default/files/marco_juridico_legal/01.%20Ley%20n.%C2%B0%2010159%20Ley%20Marco%20de%20Empleo%20P%C3%BAblico..pdf)
- [Reglamento a la Ley Marco de Empleo Público, Decreto N.º 43952-PLAN](https://www.micitt.go.cr/sites/default/files/marco_juridico_legal/10.%20Decreto%20Ejecutivo%20n.%C2%B0%2043952-PLAN%20Reglamento%20a%20la%20Ley%20Marco%20de%20Empleo%20P%C3%BAblico..pdf)
- [MEP, circular VM-A-DRH-04-5184-2023: reforma a la gestión de vacaciones](https://www.cpocr.org/wp-content/uploads/2024/01/VACACIONES-CIRCULAR-VM-A-DRH-04-5184-2023.pdf)
- [MEP, criterio DAJ-C-54-4-2019: art. 28 y 29 del Reglamento del Estatuto de Servicio Civil](https://mep.go.cr/sites/default/files/media/DAJ-C-54-4-2019.pdf)
- [MEP, aplicación de vacaciones (mes fraccionado de 26 días hábiles)](https://dgth.mep.go.cr/wp-content/uploads/2022/07/Aplicacion-de-Vacaciones-para-Centros-Educativos.pdf)
- [Poder Judicial, criterio DJ-C-222-2023 sobre vacaciones y LMEP](https://gestionhumana.poder-judicial.go.cr/images/criteriosempleo/dj-c-222-2023.pdf)
- [Ley N.º 8454 de Certificados, Firmas Digitales y Documentos Electrónicos (Archivo Nacional)](https://www.archivonacional.go.cr/web/normativa/ley8454.docx)
- [MICITT, Política de Formatos Oficiales de los Documentos Electrónicos Firmados Digitalmente](https://teatronacional.go.cr/transparency/files/763_micitt_politica_formato_oficial_documentos_electrnicos.pdf)
- [MICITT, directriz MICITT-DGDCFD-OF-077-2023 sobre uso de firma digital certificada](https://www.soportefirmadigital.com/dd/Directriz%20MICITT-DGDCFD-OF-077-2023.pdf)
- [ISO 30414:2025, Human capital reporting and disclosure](https://www.iso.org/standard/30414)

Mercado

- [Workday Core HCM, ficha técnica 2026](https://www.workday.com/content/dam/web/mx/documents/datasheets/20260122-Workday-Core-HCM-Datasheet-v1-es-MX.pdf)
- [Workday, cálculos para planes de tiempo libre](https://doc.workday.com/workday-education/en-us/course-manuals/absence-for-administrators/calculations-for-time-off-plans.html)
- [Workday, elegibilidad para planes de tiempo libre](https://doc.workday.com/admin-guide/en-us/human-capital-management/absence/time-off/set-up-time-off/dan1370797341074.html)
- [SAP SuccessFactors, reglas básicas de acumulación](https://learning.sap.com/courses/sap-successfactors-time-management-academy-br/handling-basic-accrual-rules)
- [SAP SuccessFactors, configuración de reglas de acumulación](https://learning.sap.com/courses/sap-successfactors-time-management-administration/configuring-basic-accrual-rules_d28061f2-4daf-45c1-9c03-e2edff3e8314)
- [Oracle HCM, Overview of Document Records](https://docs.oracle.com/en/cloud/saas/human-resources/faigh/overview-of-document-records.html)
- [Oracle HCM, Document Types and Categories](https://docs.oracle.com/en/cloud/saas/talent-management/25b/faitm/document-types-and-categories.html)
- [Oracle HCM, Options to Define Accrual Plans](https://docs.oracle.com/en/cloud/saas/human-resources/faiam/options-to-define-accrual-plans.html)
- [Buk en Capterra](https://www.capterra.com/p/208706/Buk/pricing/)
- [Runa, comparativa de plataformas de Recursos Humanos en Latinoamérica](https://runahr.com/mx/recursos/comparativas/mejores-plataformas-de-recursos-humanos-en-latinoamerica/)
