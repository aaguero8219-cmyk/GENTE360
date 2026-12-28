# Plan de incrementos — Contenido del Expediente Electrónico

**Sistema:** Gente 360 · Gestión Humana y Expediente Electrónico (InnovaSoft.cr)
**Fecha:** 14 de diciembre de 2026
**Documento base:** [Estudio de mejoras al Expediente Electrónico](2026-12-14-expediente-electronico-mejoras.md), Anexo B (análisis de contenido).
**Naturaleza:** Roadmap de programa. Define y ordena los incrementos; **no es el plan de implementación detallado**. Cada incremento entra después a su propio ciclo SDD (brainstorming → diseño → plan task-by-task → construcción) cuando se elija construirlo.

---

## 1. Alcance

> **Nota (26-dic-2026): la exclusión de nómina/planilla quedó sin efecto.** Por decisión posterior, las planillas/nómina **sí se construyen dentro de Gente 360** (módulo de planillas, Inc 28 en adelante; ver `docs/superpowers/specs/2026-12-25-planillas-entrega1-design.md`). Las afirmaciones de este documento según las cuales Gente 360 «no cubre nómina» deben leerse como históricas. Pensiones (grupo G) y la evaluación del desempeño (grupo D) siguen fuera; las deducciones y órdenes judiciales (grupo H) pasan a ser materia del módulo de planillas.

Incorporar al expediente la información que hoy no se modela, **dentro del alcance confirmado**: grupos **A, B, C, E, F, I** del Anexo B. **Fuera** (por decisión): D (evaluación del desempeño), G (seguridad social/pensión), H (deducciones/embargos) — Gente 360 **no cubre nómina ni pensiones**.

Numeración de incrementos **tentativa** (el sistema va por el Inc 17); se usan Inc 18+ como referencia, ajustable.

## 2. Principios de diseño comunes (aplican a todos los incrementos)

Todo registro nuevo del expediente sigue los patrones ya establecidos en Gente 360:

- **Multi-tenant:** entidad con `institucion_id`, RLS (`aislamiento_institucion`), GRANT a `gente360_app`.
- **Autorización:** permisos `recurso.accion` nuevos donde aplique; bypass de admin; **alcance de población** (unidad del nombramiento vigente + descendientes, falla cerrada, fuera de alcance = 404).
- **Auditoría:** escrituras y transiciones en la **bitácora** (solo-inserción), en la misma transacción.
- **Integración visual:** cada registro nuevo aparece como **pestaña/sección en el Expediente 360** (`personas/:id`) y, cuando sea un hito, como **evento en la Línea de tiempo** (hoy acotada a 5 tipos — se amplía por incremento; ver mejora D2 del estudio).
- **Adjuntos:** se reusa el módulo `Documentos` existente para el PDF/soporte; el registro estructurado guarda los **campos** (vigencia, estado, fechas), no el binario.
- **Confidencialidad:** donde el dato sea sensible (disciplinario, salud/discapacidad, bienes) se usa el nivel de confidencialidad y se restringe el autoservicio.
- **Base de datos:** migraciones **EF Core** (carpeta `Migraciones`), nunca EnsureCreated; seed idempotente de permisos.
- **Autoservicio:** el funcionario ve lo que le corresponde de su propio expediente; lo sensible queda fuera del autoservicio.

---

## 3. Incrementos

### Inc 18 — Ampliación de datos de la persona (Grupo A) · Esfuerzo: S–M
**Qué cubre:** campos estructurados que faltan en `Persona`.
- **Datos civiles:** estado civil, nacionalidad, sexo/género, fotografía.
- **Discapacidad (Ley 7600):** condición de discapacidad y **ajustes razonables** del puesto.
- **Dependientes / carga familiar:** lista estructurada (nombre, identificación, parentesco, fecha de nacimiento, condición) — distinta de los *beneficiarios* actuales.

**Modelo:** campos nuevos en `persona` (estado civil, nacionalidad, sexo, foto→Documento); entidad `DependienteFamiliar` (jsonb o tabla); campos de discapacidad (condición + texto de ajustes, confidencial).
**UI:** ficha de persona (sección Datos personales) + autoservicio (`/mis-datos`), respetando el flujo de "Aprobar datos" para cambios sensibles.
**Permisos:** reusa `personas.editar` / `expediente.editar`. Discapacidad como dato de salud → confidencial.
**Dependencias:** ninguna. **Es la base** y el mejor arranque (bajo riesgo, patrón de campos).

### Inc 19 — Documentos de ingreso estructurados (Grupo B) · Esfuerzo: M
**Qué cubre:** registros tipados de incorporación, con **vigencia** y flujo, no adjuntos sueltos.
- Hoja de delincuencia / antecedentes penales (con vencimiento).
- Dictamen/examen médico de ingreso.
- Juramentación / acta de toma de posesión.
- Declaración jurada de no parentesco (nepotismo).
- Consentimiento de tratamiento de datos (Ley 8968) — enlaza con la mejora A2 del estudio.

**Modelo:** entidad `DocumentoIngreso` (tipo enum, fecha emisión, fecha vencimiento?, estado, Documento adjunto, observación). Alertas de vencimiento vía módulo de **Notificaciones** existente.
**UI:** pestaña/sección en el expediente + checklist de requisitos de ingreso (enlaza con el *health score*, mejora D3).
**Permisos:** `expediente.editar` para registrar; lectura `expediente.ver`.
**Dependencias:** reusa `Documentos` y `Notificaciones`. Independiente del Inc 18.

### Inc 20 — Probidad: declaración jurada de bienes (Grupo F) · Esfuerzo: M
**Qué cubre:**
- Marca de **puesto sujeto** a declaración (Ley 8422, art. 21).
- Seguimiento de presentación: inicial, anual, y de cese; fecha límite, estado (al día / pendiente / omiso), comprobante.
- Declaración de incompatibilidades / conocimiento del régimen de prohibiciones.

**Modelo:** `SujecionDeclaracionBienes` (por nombramiento/puesto) + `DeclaracionBienesPresentada` (tipo, periodo, fecha límite, fecha presentación, Documento). Alertas de vencimiento.
**UI:** sección en el expediente + bandeja/reporte de omisos para RRHH.
**Permisos:** nuevo `probidad.gestionar` (o reusa `expediente.editar`). Dato sensible → confidencial.
**Dependencias:** ninguna. Alto valor de cumplimiento, autocontenido.

### Inc 21 — Régimen disciplinario (Grupo C) · Esfuerzo: L
**Qué cubre (módulo nuevo):** amonestaciones (verbal/escrita), suspensiones, procedimientos administrativos disciplinarios y sanciones, con **debido proceso** e historial de conducta.

**Modelo:** `ProcedimientoDisciplinario` (falta imputada, estados del debido proceso, fechas, resolución), `MedidaDisciplinaria` (tipo, firmeza, vigencia, Documento de respaldo). Estados con transiciones controladas; **separación de deberes** (quien instruye ≠ quien resuelve).
**UI:** pestaña **confidencial** en el expediente (solo roles autorizados), bandeja de procedimientos, aparece en Línea de tiempo (restringido).
**Permisos:** nuevos `disciplinario.gestionar` / `disciplinario.resolver`; **confidencialidad reservada**; bitácora reforzada.
**Dependencias:** se apoya en los patrones de flujo de Acciones de Personal (cadenas de aprobación) y en la bitácora. Es el incremento **más grande y sensible** — conviene abordarlo cuando el patrón esté "caliente".

### Inc 22 — Incentivos y pluses (lado expediente) (Grupo E) · Esfuerzo: M–L
**Qué cubre:** qué pluses aplican a cada funcionario y su respaldo — **no el cálculo de pago** (no hay nómina).
- **Carrera profesional:** puntaje y sus respaldos (enlaza con Atestados existentes).
- **Anualidades / antigüedad:** reconocimiento (se apoya en el cálculo de antigüedad existente).
- **Dedicación exclusiva:** contrato con plazo (≤5 años), vigencia.
- **Prohibición, disponibilidad, zonaje:** asignación y respaldo.

**Modelo:** `IncentivoFuncionario` (tipo, vigencia, respaldo/Documento, estado) + cálculo de puntaje de carrera profesional a partir de atestados verificados.
**UI:** sección en el expediente; posible subdivisión (22a carrera profesional / 22b dedicación exclusiva y prohibición).
**Permisos:** nuevo `incentivos.gestionar`.
**Dependencias:** **Atestados** (existente) para carrera profesional; **Antigüedad** (existente) para anualidades.
**Nota:** validar vigencia de cada plus según la Ley Marco de Empleo Público (salario global para nuevos ingresos).

### Inc 23 — Registros complementarios (Grupo I) · Esfuerzo: M (divisible)
**Qué cubre (bundle; puede partirse):**
- **23a Teletrabajo** (Ley 9738): acuerdo/convenio, modalidad, equipo, vigencia.
- **23b Reconocimientos / méritos / felicitaciones.**
- **23c Formación con compromiso:** becas y **compromisos de permanencia** (extiende Capacitaciones; obligación de servir cierto tiempo).
- **23d Reconocimiento de tiempo servido en otras instituciones** del Estado (integra con **Antigüedad** para anualidades; requiere certificaciones de empleadores públicos previos).
- **23e Activos institucionales asignados:** boletas de responsabilidad (equipo, llaves, dispositivos).
- **23f Egreso completo:** extiende el `Cese` existente con liquidación/finiquito, acta de entrega de puesto y de activos, y certificación de tiempo servido.

**Modelo:** una entidad por sub-tema, todas con el patrón común. 23d y 23f **integran con módulos existentes** (Antigüedad, Cese).
**Permisos:** reusan `expediente.editar` salvo activos (posible `activos.gestionar`).
**Dependencias:** 23c→Capacitaciones; 23d→Antigüedad; 23f→Cese. El resto independiente. **Se deja al final** por ser el de menor prioridad.

---

## 4. Orden recomendado y dependencias

| Orden | Inc | Grupo | Esfuerzo | Por qué aquí | Dependencias |
|---|---|---|---|---|---|
| 1 | 18 | A | S–M | Base, bajo riesgo, patrón de campos | — |
| 2 | 19 | B | M | Alto valor de incorporación; reusa Documentos/Notificaciones | — |
| 3 | 20 | F | M | Cumplimiento (Ley 8422), autocontenido | — |
| 4 | 21 | C | L | Mayor valor y sensibilidad; abordar con patrón caliente | Acciones (flujo) |
| 5 | 22 | E | M–L | Valor RRHH; reusa Atestados/Antigüedad | Inc 18 (datos), Atestados |
| 6 | 23 | I | M | Menor prioridad; varios integran con módulos existentes | Capacitaciones, Antigüedad, Cese |

**Alternativa por presión de cumplimiento:** adelantar **Inc 20 (bienes)** y **Inc 21 (disciplinario)** si hay urgencia normativa/auditoría, dejando A como primer paso rápido en paralelo.

Todos los incrementos comparten una tarea transversal: **ampliar la Línea de tiempo** del expediente para incluir sus hitos (hoy solo 5 tipos), y sumar su **pestaña** en el Expediente 360.

## 5. Siguiente paso

Elegir el **primer incremento a construir** (recomendado: **Inc 18 — datos de la persona**, por ser la base de bajo riesgo). Ese incremento entra entonces al ciclo completo: brainstorming → documento de diseño → plan task-by-task (TDD) → construcción con revisión. Este roadmap no implementa nada; ordena el trabajo.

---

> Los artículos normativos citados (Estatuto de Servicio Civil y Reglamento, Ley 8422, Ley 7600, Ley 9738, Ley 10159) deben contrastarse con la versión consolidada vigente en SCIJ antes de formalizar cada diseño. Varios puntos quedan **[VERIFICAR]** según el Anexo B del estudio base.
