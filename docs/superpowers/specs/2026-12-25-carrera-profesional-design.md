# Carrera Profesional (Inc 27) — Documento de diseño

**Fecha:** 25 de diciembre de 2026 · **Autor del análisis normativo:** Alberto · **Diseño técnico:** este documento.

**Spec de origen:** `docs/integracion/2026-12-25-carrera-profesional-analisis-normativo.md` (análisis normativo + 30 historias de usuario, provisto por el usuario). Este documento aterriza esa spec en la arquitectura real de Gente 360 y fija las decisiones de implementación.

---

## 1. Intención y porqué

Gente 360 ya administra atestados (grados, capacitaciones, experiencia), su verificación, la firma RUBRICA, las plazas, las acciones de personal, las notificaciones y las constancias. **Falta el motor de puntos de carrera profesional**: el incentivo salarial de la Ley de Salarios de la Administración Pública (art. 53, adicionado por la Ley 9635), reglamentado por el Decreto 42945-H (Autoridad Presupuestaria) y la Resolución DG-064-2008 (Servicio Civil).

El módulo **determina puntos, fechas y un monto de referencia, y entrega novedades al sistema de planilla. No paga** — esto respeta la decisión del 14 de diciembre de 2026 de que Gente 360 no calcula nómina ni administra la evaluación del desempeño.

El valor principal e inmediato es **controlar el vencimiento de los puntos que ya se pagan** (cada punto vence a los 5 años y responsabiliza solidariamente a quien pague de más, art. 13 del Decreto 42945-H), y automatizar el trámite de reconocimiento de punta a punta.

## 2. Objetivos / No-objetivos / Anti-objetivos

**Objetivos (lo que debe lograr):**
- Reconocer puntos por atestados ya verificados (cursos de aprovechamiento/participación y grados adicionales), con cálculo automático y saldo de horas por modalidad.
- Determinar rige y último día de pago según el tipo de trámite y cerrar automáticamente los puntos vencidos.
- Avisar los vencimientos con anticipación (180/90/30 días) y entregar novedades (altas/bajas/cambios) a planilla por CSV.
- Controlar la elegibilidad (salario global vs. compuesto, requisitos de puesto/jornada/evaluación) y la regla de **reconocimiento único** por atestado.
- Migrar los reconocimientos actuales e históricos.
- Reglas, puntajes, topes, valor del punto y parámetros **configurables sin tocar código** (versionados por vigencia).
- Mantener aislamiento por institución (RLS), alcance por unidad, bitácora y firma — el mismo estándar del resto del sistema.

**No-objetivos (fuera de alcance, por decisión):**
- Calcular nómina o pagar. El módulo produce un **monto de referencia** y novedades; planilla paga.
- Administrar la evaluación del desempeño. La calificación anual entra como **insumo** (CSV), no se gestiona aquí.
- Registrar nuevos puntos por experiencia profesional/docente (la Ley 9635 los eliminó; solo se conservan los históricos migrados).

**Anti-objetivos (señales de fracaso aunque "funcione"):**
- Que el histórico dependa de recalcular el pasado (un cambio de tabla no debe alterar reconocimientos ya resueltos).
- Que una persona con salario global reciba puntos nuevos.
- Que un atestado genere más de un reconocimiento aprobado.
- Que quien estudia un caso también lo resuelva, o que alguien resuelva el propio.

## 3. Restricciones (Global Constraints)

Heredadas del proyecto y obligatorias en cada tarea:

- **Encoding:** en literales de C# y en templates `.ts` (backticks) NUNCA tildes/ñ literales → usar `\uXXXX`. En `.md`/`.json`/XML-doc comments sí van tildes. En HTML dentro de strings, entidades HTML.
- **Base de datos:** EF Core **migraciones** (no EnsureCreated). Toda tabla nueva lleva `institucion_id`, PK compuesta `(id, institucion_id)` para FKs, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ... USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint)` y `GRANT ... TO gente360_app`. Plantilla: migraciones `Inc26*`.
- **Inmutabilidad — dos clases de tabla** (ver §5.1): (a) *bitácora/auditoría* es el único registro verdaderamente append-only (`GRANT SELECT, INSERT`), y ya existe. (b) `ReconocimientoCarrera` y `NovedadCarrera` son **agregados con estado** que transicionan (vigente→histórico; novedad pendiente→entregada), así que llevan `GRANT SELECT, INSERT, UPDATE` (sin DELETE). Lo inmutable en ellas son los **hechos resueltos** (puntos, rige, regla aplicada en snapshot, valor del punto en snapshot): no cambian nunca, y eso se garantiza por invariante de dominio + prueba, no por el GRANT. Solo transicionan columnas de estado/cierre. "Histórico" es un **estado** del reconocimiento, no una tabla aparte.
- **Secretos:** solo en config/user-secrets; nunca en el repo/BD/logs. RUBRICA solo vía `IClienteRubrica` y solo si `RubricaOpciones.Habilitado`.
- **Separación de deberes:** redactor/estudioso ≠ resolutor; nadie resuelve su propio caso (403).
- **Permisos:** catálogo global `permiso (recurso, accion)`; sembrar permisos nuevos en migración con `INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`.
- **Alcance por población:** autorizar por permiso+institución y luego por alcance (`AlcanceHelper`/`IAlcancePoblacion`); fuera de alcance → 404. La persona funcionaria ve y tramita lo propio sin permiso adicional.
- **Bitácora** en toda acción con sustento.
- **Pruebas:** backend xUnit + Testcontainers (incluye test de no-fuga entre instituciones para cada tabla nueva); frontend Vitest + build.

## 4. Alcance de este incremento

**Todo el módulo (30 HU, 3 entregas)** en un solo incremento, construido en el orden de dependencias que marca el plan de entregas de la spec:

| Orden interno | Resultado | HU-CAR |
| --- | --- | --- |
| Entrega 1 — Registro y vencimientos | Puntos migrados, cierre automático, avisos, novedades a planilla | 01, 02, 03, 07, 18, 19, 20, 22, 24, 26, 27, 29, 30 |
| Entrega 2 — Trámite completo | Solicitud, estudio, cálculo, resolución firmada, revisión por movimientos | 04, 05, 06, 08, 09, 10, 11, 12, 13, 14, 15, 17, 21, 23 |
| Entrega 3 — Servicios adicionales | Recursos en línea, simulador, constancia | 16, 25, 28 |

**Régimen inicial para IFAM:** Decreto 42945-H (Autoridad Presupuestaria). El reglamento propio del IFAM queda fuera de esta etapa (se contrasta antes de usar en producción). Las reglas se cargan como datos; cambiar de régimen es configuración, no código.

## 5. Arquitectura — la única vía sensata

La spec fija (y este diseño confirma) **tres registros separados**, porque el histórico nunca debe depender de recalcular el pasado:

1. **Atestado** (ya existe: `Capacitacion`, `GradoAcademico`, …) — permanente, verificado. Es el insumo. El módulo **consume atestados ya `Verificado`**; no reimplementa la verificación.
2. **Reconocimiento** (`ReconocimientoCarrera`, nuevo) — tiene plazo (rige → último día de pago), guarda **la versión de la regla que se le aplicó** (snapshot), y pasa a histórico al vencer o cerrarse. Inmutable una vez resuelto.
3. **Novedad** (`NovedadCarrera`, nueva) — informa a planilla (alta/baja/cambio) con fecha efectiva. Inmutable.

**Por qué no otras vías:**
- *Recalcular el monto cada vez desde el atestado* → viola el anti-objetivo (un cambio de tabla alteraría el pasado) y rompe la responsabilidad solidaria por pagos. Rechazado.
- *Un solo registro atestado-con-puntos* → no puede representar que el título sigue válido pero el pago venció, ni separar lo entregado a planilla. Rechazado.
- *Integración viva con nómina* → fuera de alcance por decisión; el salario compuesto y los puntos pagados entran/salen por CSV. Rechazado.

### 5.1 La Resolución no es una entidad aparte

No hay tabla `ResolucionCarrera`. La **Resolución es la `SolicitudCarrera` resuelta y firmada** — igual que en Acciones de Personal la firma cierra la solicitud, y en el Manual de Puestos la firma cierra la descripción. Una solicitud puede abarcar **varios atestados** y producir **varios `ReconocimientoCarrera`** (cada grado conserva su propio plazo, HU-CAR-13), pero el **acto administrativo es uno**: un PDF, un sujeto de firma (`TipoFirma.ResolucionCarrera` cierra la `SolicitudCarrera`) y un blanco de recurso (`RecursoCarrera.SolicitudId`). Esto fija la cardinalidad **Solicitud 1-N Reconocimiento** (`ReconocimientoCarrera.SolicitudId`).

Patrones existentes que se reutilizan (anclados por el mapeo del código):
- **Worker diario**: `NotificacionesWorker` (pase por `HoraDigest`, hora CR, scope+tenant por institución, idempotente) → se le agrega el cierre diario de vencimientos y los avisos de carrera. `GeneradorVencimientos` ya emite por `FechaVencimiento` de capacitaciones; se añade un generador/bloque de carrera con umbrales 180/90/30.
- **Importador CSV**: `ImportadorRelacionPuestos` (records `ErrorImportacion(fila, mensaje)` / `ResultadoImportacion`, try/catch por fila con `ChangeTracker.Clear()`, guarda anti-inyección CSV, idempotencia por código) → plantilla para migración (HU-CAR-29), evaluación anual (HU-CAR-08) y conciliación de puntos pagados (HU-CAR-26).
- **Firma RUBRICA**: agregar `TipoFirma.ResolucionCarrera` + una impl de `ICierreFirma`; step-up por `IVerificadorStepUp` (headers `X-StepUp-Metodo`/`X-StepUp-Codigo`), igual que la aprobación del Manual de Puestos.
- **Acciones de personal**: enganchar la revisión de puntos tras `AplicarAsync` (`SolicitudAccionPersonalRepositorio`) y tras `CesarAsync`.
- **Constancia verificable**: `ConstanciaEmitida` + vista pública `VerificacionConstancia` + `GET /publico/constancias/{codigo}`; agregar `TipoConstancia.CarreraProfesional`.
- **RLS, alcance, bitácora, permisos**: patrones Inc25/Inc26.

## 6. Modelo de datos (entidades nuevas)

Todas con `institucion_id`, RLS `aislamiento_institucion`, PK compuesta y migración EF. Marco **(inmutable)** las de histórico/novedad.

| Entidad | Campos principales | Notas |
| --- | --- | --- |
| `ReglaCarrera` | `Regimen`, `TipoAtestado` (modalidad curso o nivel de grado), `PuntosPorUnidad`/`HorasPorPunto`, `MaxPuntosPorActividad`, `TopeTotalCapacitacion?`, `AniosVigencia`, `Norma`, `VigenteDesde`, `VigenteHasta?` | Versionada por vigencia; dos versiones no se traslapan (índice de exclusión). |
| `ValorPuntoCarrera` | `Monto (decimal)`, `Resolucion`, `VigenteDesde`, `VigenteHasta?` | Al guardar uno nuevo, el anterior cierra el día previo. |
| `ParametrosCarrera` | `Regimen`, `ModoActivacion` (completo/solo-histórico/inactivo), `TipoAprobacionId?` (reusa Acciones de Personal), `DiasAviso (int[])` default `[180,90,30]`, `FechaCorteLey9635` (2018-12-04), `MesesValidezSalarioReferencia` (6) | Uno por institución+régimen. |
| `SolicitudCarrera` | `PersonaId`, `Tipo` (Ingreso/Ajuste/Traslado), `FechaRecibo`, `Estado`, `ResponsableEstudioId?`, `ResolutorId?`, `FirmaId?`, `DocumentoResolucionId?`, `FechaResolucion?` | **Es también la Resolución** (§5.1): la solicitud resuelta+firmada es el acto administrativo; agrupa sus reconocimientos, genera un PDF y es el sujeto de firma y el blanco del recurso. Fija la fecha de recibo. |
| `ReconocimientoCarrera` *(agregado con estado; hechos resueltos inmutables)* | `SolicitudId?`, `AtestadoTipo?`+`AtestadoId?`, `Origen` (Local/Migrado/OtraInstitucion), `ReferenciaAtestadoExterno?`, `Puntos`, `Rige`, `UltimoDiaPago?`, `SinVencimiento (bool)`, `ReglaAplicadaId` (snapshot), `ValorPuntoSnapshot`, `Estado`, `CausaCierre?`, `NormaSustento?`, `DocumentoSustentoId?` | Índice único **parcial** `(institucion_id, atestado_tipo, atestado_id) WHERE origen='Local'` → reconocimiento único aun vencido. Migrados/externos no tienen atestado local: dedup por `(persona, referencia_externa)`. `SinVencimiento` exige norma + documento. `Rige`/`UltimoDiaPago` por reconocimiento (grados independientes conservan su propio plazo). |
| `SaldoHorasCarrera` | `PersonaId`, `Modalidad`, `HorasRecibidas`, `HorasUsadas`, `HorasDisponibles`, `HorasPerdidas`, `CursoOrigenId?` | Las modalidades nunca se mezclan. |
| `RecursoCarrera` | `SolicitudId` (la resolución impugnada), `Tipo`, `Fecha`, `Plazo`, `Resultado?`, `Extemporaneo (bool)` | Plazo 3 días hábiles (calendario hábil de vacaciones). |
| `EvaluacionAnual` | `PersonaId`, `Anio`, `Calificacion`, `Fuente`, `JustificacionExcepcion?`, `DocumentoId?` | Insumo por CSV; no se administra aquí. |
| `SalarioReferencia` | `PersonaId`, `SalarioCompuestoTotal (decimal)`, `FechaCorte`, `Fuente` | Informado por planilla; se pide actualizar si tiene > `MesesValidezSalarioReferencia`. |
| `NovedadCarrera` *(agregado con estado; hechos inmutables)* | `PersonaId`, `ReconocimientoId?`, `Tipo` (Alta/Baja/Cambio), `Puntos`, `Valor`, `Proporcion`, `FechaEfectiva`, `EstadoEntrega` (Pendiente/Entregada), `FechaEntrega?` | Solo transiciona `EstadoEntrega`; el resto es inmutable. No se repite salvo que se solicite. |

**Reglas que la BD garantiza:** reconocimiento único por institución/tipo/id; `SinVencimiento` con norma y documento no nulos (CHECK o validación de dominio + verificación en test); histórico sin UPDATE/DELETE (GRANT).

## 7. Cambios a entidades/servicios existentes

| Pieza actual | Cambio | Ancla en código |
| --- | --- | --- |
| `Capacitacion.FinanciamientoInstitucional` (**bool** hoy) | Migrar a enum `OrigenFinanciamiento { SinDeclarar, Propio, InstitucionPublica, ActividadGratuita }`. El valor `false` existente migra a `SinDeclarar` (HU-CAR-05). | `Gente360.Dominio/Expediente/Atestados/Capacitacion.cs:19` |
| Catálogo `NivelAcademico` | Agregar **"Especialidad"** (orden entre Licenciatura y Maestría). | seed `20261128205652_Catalogos.cs:188-190` |
| `GradoAcademico` | Agregar `OrigenLicenciatura` (enum: DerivaDelBachillerato / Independiente) para decidir 5 vs 8 puntos. | `.../Atestados/GradoAcademico.cs` |
| `Nombramiento` / `Plaza` | La jornada es texto libre. **Decisión:** crear un **catálogo `Jornada` por institución** (RLS) con `Nombre` + `Proporcion (decimal 0–1)` + `Activo`; `Nombramiento`/`Plaza` agregan `JornadaId?` (se conserva el texto actual). La carrera usa `Proporcion` (monto + requisito ≥½ tiempo). El mapeo de las jornadas-texto existentes a una proporción es un **paso de datos** (sembrado/backfill por institución), no de código. | `Nombramiento.cs`, `Plaza.cs` |
| `Documento` / `TipoDocumental` | Nuevo tipo documental **"comprobante-pago"** asegurado en runtime (patrón `TiposDocumentales*.AsegurarAsync`). | `Infraestructura/Expediente/TiposDocumentalesPersona.cs` |
| Firma RUBRICA | `TipoFirma.ResolucionCarrera` + impl `ICierreFirma` (cierre por callback). | `Dominio/Firma/EnumsFirma.cs`, `RubricaCallbackEndpoints.cs` |
| Notificaciones | Avisos de carrera con umbrales **180/90/30**; reemplazar el aviso de vencimiento de capacitación cuando el curso ya tiene puntos (no duplicar). | `GeneradorVencimientos.cs:25` |
| Constancias | `TipoConstancia.CarreraProfesional`. | `Dominio/Constancias/Enums.cs` |
| Acciones de personal | Disparar revisión de puntos tras aplicar (`AplicarAsync`) y tras cese (`CesarAsync`). | `Infraestructura/AccionesPersonal/SolicitudAccionPersonalRepositorio.cs:187`, `Cese.cs` |
| Bitácora | `Registrar(...)` hoy solo recibe `valorAnterior`; extender para `valorAnterior` **y** `valorNuevo` (HU-CAR-30 exige antes/después). | `Infraestructura/Seguridad/BitacoraServicio.cs` |
| Reporte histórico del expediente | Agregar sección "Carrera profesional" al export. | módulo de reportes |

## 8. Motor de puntos (reglas que encapsula `ReglaCarrera`)

Valores iniciales (régimen Decreto 42945-H), cargados como datos, no hardcodeados:

- **Aprovechamiento:** 1 punto / 40 h, máx. 5 por actividad. **Participación:** 1 punto / 80 h, máx. 5. Horas sobrantes se guardan por modalidad (nunca se mezclan) hasta completar otra unidad. Ej.: aprovechamiento de 130 h → 3 puntos + 10 h de saldo.
- **Grados adicionales (no requisito del puesto):** Bachillerato +3; Licenciatura +5 (deriva del bachillerato/bloque del título requerido) **u** +8 (independiente); Especialidad +7; Maestría +10; Doctorado +12.
- **Experiencia y publicaciones:** 0 puntos nuevos (solo histórico migrado con resolución y rige originales).
- **Tope total por capacitación:** 40 puntos (parámetro). **Activo** para Servicio Civil; **desactivado** para Autoridad Presupuestaria. Cuando rige, elimina el sobrante de un curso que ya alcanzó 5 puntos.
- **Horas mínimas** (30 aprovechamiento / 12 participación): solo Título II (docentes); parámetro.
- **Monto de referencia** = puntos vigentes × valor del punto × proporción de jornada. Valor inicial del punto ₡2.273 (`ValorPuntoCarrera`, config).

## 9. Fechas (rige y vencimiento)

- **Ingreso al incentivo:** rige el primer día del mes siguiente a la solicitud.
- **Ajuste por puntos nuevos:** solicitud del 1-ene al 30-jun → rige 1-jul; del 1-jul al 31-dic → rige 1-ene siguiente.
- **Último día de pago** = rige + 5 años − 1 día.
- **Sin vencimiento:** puntos reconocidos antes del 4-dic-2018, mientras la relación de empleo público sea ininterrumpida (marca con norma y sustento; una interrupción deja la marca "en revisión").
- **Reconocimiento único:** un atestado ya reconocido (aun vencido) no admite nueva solicitud.

## 10. Flujo del reconocimiento (máquina de estados)

`Atestado (Verificado)` → **Solicitud** (fija recibo) → **Estudio** (requisitos + puntos) → **Resolución** (firmada + notificada) → **Vigente** (desde el rige) → **Histórico** (5 años o cierre anticipado). Alta/baja generan **Novedad** a planilla.

- Estudio → Solicitud: falta un requisito (devolución con detalle y plazo, HU-CAR-14).
- Resolución: aprobada (step-up o firma RUBRICA) o denegada (motivo + plazo de recurso de 3 días hábiles).
- **Cierre anticipado:** el título pasa a ser requisito del puesto (ascenso/traslado/permuta), pierde afinidad, la persona pasa a salario global, o termina la relación/se anula el reconocimiento.
- La **verificación del atestado** (existente) y el **reconocimiento de puntos** (nuevo) son actos distintos.

## 11. Elegibilidad y salario global (HU-CAR-23)

Primer filtro: **salario global ⇒ no recibe carrera profesional**. Con salario compuesto:

| Situación | Efecto |
| --- | --- |
| Ingreso desde 10-mar-2023 | Salario global, sin puntos (con excepciones de traslado con continuidad). |
| Compuesto < global | Puede recibir puntos, sin superar el global de su clase. |
| Compuesto > global | No recibe nuevos, salvo derechos adquiridos. |
| Compuesto = global | Pasa a salario global. |

Requisitos adicionales para conservar compuesto: puesto en propiedad/interino con jornada ≥ ½ tiempo; puesto que exige ≥ bachillerato universitario con labores profesionales; bachillerato propio/afín; evaluación "Muy Bueno" o superior el año anterior. Puntos que superarían el global → se remiten a resolución.

## 12. Permisos y seguridad

| Permiso nuevo | Autoriza |
| --- | --- |
| `carrera.ver` | Consultar reconocimientos dentro del alcance de la unidad. |
| `carrera.gestionar` | Estudiar solicitudes, registrar datos de entrada, migrar. |
| `carrera.resolver` | Aprobar, denegar, cerrar y firmar. |
| `carrera.configurar` | Mantener reglas, valor del punto y parámetros. |

La persona funcionaria ve y tramita lo propio sin permiso adicional. SoD: quien estudia no resuelve; nadie resuelve el propio caso. Auditoría (HU-CAR-30): bitácora con usuario, fecha, valor anterior y nuevo; fuera de alcance → "no encontrado".

## 13. Frontend (Angular 22 standalone + signals)

- **"Mi expediente" › Carrera profesional** (HU-CAR-24): puntos vigentes, monto de referencia, próximo vencimiento, saldo de horas por modalidad, línea de tiempo (reconocimientos + vencimientos), detalle con cálculo/norma/resolución.
- **Solicitud** (HU-CAR-10): elegir atestados verificados sin reconocimiento previo; número/fecha/hora de recibo + rige estimado; aviso de fecha límite si faltan ≤15 días al 30-jun/31-dic.
- **Estudio/Resolución** (analista/resolutor): validación de requisitos con semáforo (cumple/no cumple/por revisar), cálculo, devolución, aprobar/denegar con step-up o firma, PDF de resolución.
- **Configuración** (HU-CAR-01..04): activar módulo + régimen, tabla de puntaje, valor del punto, cadena de aprobación + días de aviso.
- **Mantenimiento**: evaluación anual (CSV), migración (CSV), salario de referencia, catálogo de grados.
- **Novedades a planilla** (HU-CAR-26): export CSV + carga de puntos pagados con reporte de diferencias.
- **Reportes** (HU-CAR-27): vigencia a una fecha, vencimientos por mes/unidad/tipo con monto, sección en el reporte histórico.
- **Constancia** (HU-CAR-28, Debería): constancia verificable que separa puntos pre/post Ley 9635.
- **Gating de menú/pestañas** por `ParametrosCarrera.ModoActivacion` y permisos (módulo inactivo = no se ven menús).

## 14. Decisiones por validar (RH + Asesoría Legal) — se implementan como configuración

Ninguna bloquea construir el motor; se cargan como datos/parámetros y se marca su valor inicial. Son las que la spec lista:

| Tema | Propuesta inicial (configurable) |
| --- | --- |
| Lineamientos de salario global MIDEPLAN 2026 | Obtener su texto antes de usar la Entrega 2 en producción; el motor ya parametriza el filtro de global. |
| Movimientos de personal que llevan a global | La revisión por movimiento también valida el esquema salarial. |
| Reglamento propio del IFAM | Trabajar con Decreto 42945-H; contrastar el reglamento antes de producción. |
| Tope de 40 puntos | Parámetro desactivado para Autoridad Presupuestaria. |
| Sobrante de curso > 5 puntos | Según el régimen configurado. |
| Cursos de colegios profesionales | Remitir a estudio técnico (no autocalcula). |
| Permisos sin goce | El plazo de 5 años corre; el pago se suspende. |
| Puntos que superan el global | Remitir a resolución. |
| Puntos previos con interrupción laboral | Marca "en revisión". |

## 15. Qué queda al constructor

- Nombres idiomáticos de métodos/servicios dentro de las firmas dadas; wiring en `Program.cs`/`Gente360DbContext`.
- Textos exactos de UI y PDF (respetando encoding).
- Estructura fina de los DTOs y de los CSV (encabezados), siguiendo el patrón del importador existente.
- Pruebas por tarea (incluida no-fuga por institución en cada tabla nueva) y verificación del cálculo con los ejemplos de las HU (130 h → 3 pts + 10 h; 100 h participación → 1 pt + 20 h; maestría → 10; etc.).

## 16. Decisiones de diseño resueltas (builder-check) y la decisión abierta

Una revisión independiente del diseño levantó 7 puntos. Seis se resolvieron aquí (decisiones técnicas, ya reflejadas arriba); uno requiere tu criterio.

**Resueltas (mis llamadas):**
1. *Inmutabilidad vs. ciclo de vida* → `ReconocimientoCarrera` y `NovedadCarrera` son agregados con estado (`SELECT/INSERT/UPDATE`, sin DELETE); lo inmutable son los hechos resueltos, garantizado por dominio + prueba; "histórico" es un estado; la bitácora es el único append-only puro (§3, §5.1).
2. *¿"Resolución" es entidad?* → No; es la `SolicitudCarrera` resuelta+firmada (§5.1).
3. *Reconocimientos sin atestado local* (migrados, pre-2018, de otra institución) → `AtestadoId` nulable + `Origen` + `ReferenciaAtestadoExterno`; índice único parcial solo para `Origen='Local'` (§6).
4. *Cardinalidad Solicitud↔Reconocimiento* → 1-N vía `SolicitudId`; rige por reconocimiento (§5.1, §6).
6. *Proporción de jornada* → catálogo `Jornada` por institución con `Proporcion`; `JornadaId?` en Nombramiento/Plaza; backfill como dato (§7).
7. *Continuidad "sin vencimiento"* → el disparo "en revisión" se detecta de **huecos locales** de nombramiento/cese; la continuidad **entre instituciones públicas** no es observable aquí, así que es una **marca manual con documento de sustento**. (La política de "marca en revisión" ya estaba diferida a RH/Legal; acá se fija solo el disparador técnico.)

**Abierta — requiere tu criterio (#5): el contrato con planilla y el origen de los puntos ya reconocidos.** Es el principal riesgo de orden de construcción. Ver §17.

## 17. Decisión abierta: integración con planilla y migración inicial

La Entrega 1 depende de "un archivo de puntos vigentes y un formato que acepta planilla". Dos preguntas que cambian lo que se construye:

- **(a) Formato del CSV de novedades (salida) y del archivo de "puntos pagados" (conciliación, HU-CAR-26):** ¿debe calzar con el esquema de importación/exportación de un **sistema de planilla existente** (entonces necesito ese esquema, y la Entrega 1 no cierra sin él), o **Gente 360 define el CSV** unilateralmente y planilla se adapta? **Propuesta inicial:** Gente 360 define columnas documentadas (persona/cédula, puntos, valor, proporción, monto, fecha efectiva, tipo), y se ajusta si planilla provee su esquema.
- **(b) Origen de los "puntos vigentes" para la migración (HU-CAR-29):** ¿se parte de los campos ya digitados a mano `FechaReconocimiento`/`FechaVencimiento` en `Capacitacion`/`GradoAcademico` cuando existan (el diseño los vuelve de solo lectura, alimentados desde el reconocimiento), o la migración es **solo por CSV externo**? **Propuesta inicial:** sembrar desde esos campos cuando estén presentes y completar el resto por CSV, evitando dos fuentes de verdad.

**RESUELTO (25-dic-2026, decisión del usuario):**
- (a) **Gente 360 define el CSV** de novedades y de conciliación (columnas documentadas: persona/cédula, puntos, valor, proporción, monto, fecha efectiva, tipo). Se ajustará si planilla provee luego su esquema; la Entrega 1 no queda bloqueada.
- (b) La migración **siembra desde los campos existentes** `FechaReconocimiento`/`FechaVencimiento` de `Capacitacion`/`GradoAcademico` cuando existan, y **completa el resto por CSV externo** (una sola fuente de verdad: esos campos pasan a solo lectura, alimentados desde el reconocimiento resuelto).

## 18. Ejecución

Tras aprobación de este diseño: `superpowers:writing-plans` para el plan por tareas, luego `superpowers:subagent-driven-development`. Worktree ya creado: `.worktrees/carrera-profesional` (rama `feat/carrera-profesional`, base `main@55000f9`).
