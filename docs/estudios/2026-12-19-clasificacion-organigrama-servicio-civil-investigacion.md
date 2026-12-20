# Investigación: Clasificación de puestos (Servicio Civil) + Organigrama funcional de aprobaciones

> Insumo de diseño para los incrementos fundacionales de Gente 360 (clasificación de puestos y
> organigrama institucional que gobierna el enrutamiento de aprobaciones). Fecha: 2026-12-19.
> Fuente: investigación web + síntesis. Marcar `[VERIFICAR]` lo que se apoya en conocimiento
> general y no en fuente oficial leída; **antes de sembrar catálogos, descargar los manuales de
> dgsc.go.cr y pedir al usuario la Relación de Puestos real del IFAM como fuente maestra.**

## Advertencia de régimen (crítica)

IFAM es una institución **descentralizada** y probablemente tenga **régimen de clasificación
propio** (no Servicio Civil puro). El modelo debe parametrizar `RegimenClasificacion`
(Servicio Civil | manual institucional | otro) en vez de cablear el Servicio Civil. La escala de
salario global (Ley 10159 de Empleo Público) debe **coexistir** con el esquema antiguo
(salario base + pluses: anualidades, dedicación exclusiva, etc.).

## Fuentes clave

- Decreto 14159-P (1982): Manual Descriptivo de Clases (clases angostas).
- DG-055-97 (Manual de Clases Anchas) y DG-279-2007 (clases anchas Profesional y Gerencial);
  Decreto 25592-MP (Manual General). Clase ancha = grupo de clases angostas similares en deberes,
  responsabilidades y autoridad (Decreto 35114-H).
- Reglamento del Estatuto de Servicio Civil: **categoría** = código de un rango de salarios
  ascendentes (mínimo a máximo); **nivel salarial** = código de cada salario base.
- Ley 10159 (Ley Marco de Empleo Público) + salario global (tabla MICITT 2023): monto único.
- Ejemplos de manuales institucionales por clase y cargo (Min. Salud "Archivista 1"; MICITT
  "Clases de puestos 2024").

## Parte A — Clasificación

### Jerarquía (de lo general a lo específico)
- **Estrato**: Operativo, Calificado, Técnico, Profesional, Gerencial `[VERIFICAR nombres exactos;
  solo confirmados Profesional y Gerencial]`.
- **Clase ancha**, con nivel numérico y a veces subnivel (ej. Profesional de Servicio Civil 1A,
  1B, 2, 3; Oficinista de Servicio Civil 1; Trabajador Calificado 1).
- **Especialidad**: disciplina dentro de la clase (Manual de Especialidades DGSC). Ej. Profesional
  1 en Informática.
- **Cargo / título institucional** (manual institucional de clases y cargos): "Archivista 1",
  "Analista de Recursos Humanos".
- **Clase angosta**: legado de 1982; conservar como campo opcional (muchas instituciones la usan).
- **Mapeo de un puesto**: plaza → cargo institucional → clase ancha (con nivel) + especialidad →
  estrato → categoría salarial.

### Dimensión salarial
- Clase ancha → categoría salarial (código de rango). Cada nivel salarial = código de salario base.
- Salario global (Ley 10159): monto único por clase; coexiste con base+pluses para quienes ya
  estaban. Nivel de pago = clase + vigencia de escala + (categoría, nivel) o monto global.
- Las escalas cambian por decreto/resolución: **versionarlas con vigencia**.

### Relación de puestos y plaza
- La **relación de puestos** es el listado oficial de plazas presupuestadas (por título, programa,
  subprograma; con código de plaza y salario base).
- Identificadores de una plaza: número de plaza/puesto, **código presupuestario** (programa,
  subprograma, actividad/proyecto, partida/subpartida de remuneraciones) `[VERIFICAR estructura
  exacta contra el clasificador de Hacienda]`, fuente de financiamiento, estado (ocupada, vacante,
  congelada, eliminada).
- Cadena persona → nombramiento → plaza → cargo/clase → categoría y línea presupuestaria. Una
  plaza tiene máx. un titular en propiedad; interinos/ascensos interinos pueden solaparse.

### Campos propuestos
- `ClaseDePuesto`: Id, Codigo, Nombre, Estrato, NivelNumerico, Subnivel, EsClaseAncha,
  ClaseAnchaPadreId, RegimenClasificacion, CategoriaSalarialId, FuenteNormativa, VigenteDesde/Hasta,
  Activo.
- `EspecialidadPuesto`: Id, Codigo, Nombre, ClaseDePuestoId (o N:M), RequisitosAcademicos,
  ColegioProfesionalRequerido, FuenteNormativa, Vigencia.
- `CategoriaSalarial`: Id, CodigoCategoria, NivelSalarial, SalarioBase | MontoGlobal,
  Tipo (BaseMasPluses | Global), MonedaCRC, ResolucionEscala, VigenteDesde/Hasta. **Versionada.**
- `Plaza`: Id, NumeroPlaza (único), CargoInstitucionalId, ClaseDePuestoId, EspecialidadId,
  UnidadOrganizativaId, CodigoPresupuestario (Programa, Subprograma, Actividad/Proyecto, Partida,
  Subpartida), FuenteFinanciamiento, CategoriaSalarialId, Jornada, EstadoPlaza, EsJefatura,
  FechaCreacion, FechaCierre, DocumentoCreacion. Historial aparte: `PlazaHistorial`.
- `NombramientoPlaza`: PersonaId, PlazaId, TipoNombramiento (propiedad | interino | ascenso
  interino | recargo), Desde, Hasta.

## Parte B — Organigrama funcional

### Estructura
- `UnidadOrganizativa` = árbol con padre. Tipos/niveles configurables (Junta Directiva, Dirección,
  Departamento, Unidad, Proceso/Área).
- Cada plaza pertenece a exactamente una unidad "orgánica" (donde reporta); opcional: unidades de
  asignación funcional (matricial/temporal).
- **La jefatura es atributo de la plaza, no de la persona** (sobrevive a cambios de titular).

### Autoridad y aprobaciones
- `Unidad.PlazaJefaturaId`: plaza que dirige la unidad; puede haber otros roles por unidad
  (aprobador de vacaciones, de HE, etc.).
- Superior jerárquico de una plaza = jefatura de su unidad; si la plaza ES la jefatura, el superior
  es la jefatura de la unidad padre. **Relación de línea vs staff/funcional** (RRHH, Financiero,
  Legal) como relación aparte, no mezclada con el árbol.
- Cadenas multinivel: `PlantillaCadenaAprobacion` por tipo de trámite (vacaciones, incapacidad,
  permiso, horas extra, acción de personal). Cada paso es: jefatura inmediata | jefatura nivel N |
  rol funcional | plaza específica | persona fija; con condiciones (monto, días, tipo) y modo
  (obligatorio | paralelo | informativo).
- **Toda aprobación exige clave del usuario o firma electrónica**; guardar `MetodoFirma` y
  evidencia por paso.

### Reglas de enrutamiento
1. Plaza vigente del solicitante en la fecha del trámite → unidad → jefatura (plaza).
2. Resolver persona: titular vigente; si ausente (vacaciones/incapacidad), aplicar
   suplencia/delegación vigente.
3. Jefatura vacante: encargado/recargo; si no hay, subir un nivel.
4. Si el aprobador es el propio solicitante → saltar al siguiente nivel; **nunca auto-aprobar**;
   registrar el salto.
5. Cima: aprobador final configurado (Junta/Presidencia), con respaldo configurable.
6. Cadena que no resuelve a nadie → "sin aprobador" + alerta a RRHH (**nunca se pierde en
   silencio**).
7. Misma persona en pasos consecutivos → una sola vez (configurable).
8. Escalamiento por SLA al superior si no actúa.

### Campos propuestos
- `UnidadOrganizativa`: Id, Codigo, Nombre, TipoUnidadId, NivelJerarquico, UnidadPadreId,
  PlazaJefaturaId, CentroCosto/CodigoPresupuestario, Activa, VigenteDesde/Hasta, VersionOrganigramaId.
- `RolAprobadorUnidad`: UnidadId, TipoRol (Jefatura | AprobadorVacaciones | AprobadorHE | ...),
  PlazaId, Vigencia.
- `RelacionFuncional`: PlazaOrigenId, PlazaDestinoId, TipoRelacion (staff | matricial | temporal),
  Alcance, Vigencia.
- `DelegacionAprobacion` / `Suplencia`: Id, PlazaDelegadaId | PersonaDelegante, PersonaSuplenteId,
  Alcance (todos | por tipo | por unidad), Desde, Hasta, Motivo (vacaciones | incapacidad | recargo
  | permanente), Origen (automática por ausencia | manual), LimiteMonto, Estado, DocumentoRespaldo,
  CreadaPor, FirmadaPor.

## Parte C — Recomendaciones ("super funcional")

1. **Versionar el organigrama** (`VersionOrganigrama` con vigencia); cada aprobación guarda la
   versión y el **snapshot de la cadena resuelta** (reconstruir por qué aprobó cada quien).
2. **Jefatura ligada a plaza, nunca a persona.**
3. **Múltiples roles de aprobación por unidad** (aprobadores distintos por tipo de trámite).
4. **Suplencia automática** derivada de las boletas de vacaciones/incapacidades ya existentes +
   delegación manual con fechas. (Lo que más se olvida.)
5. **API de resolución** `GET /aprobadores?tramite=&solicitante=&fecha=` que devuelva la cadena
   completa (que ningún módulo reimplemente la lógica).
6. **Asignaciones matriciales/temporales** (recargos, comisiones, proyectos).
7. **Editor visual** (arrastrar nodos, reasignar jefaturas, línea de tiempo) con validación:
   sin ciclos, una sola jefatura por unidad a la vez, sin unidades huérfanas.
8. **Detección de huecos**: unidades sin jefatura, plazas sin código presupuestario, cadenas que no
   resuelven → alertas a RRHH.
9. **Vincular organigrama ↔ Relación de Puestos**: cada plaza apunta a unidad + línea
   presupuestaria (alimenta costo por unidad y control de vacantes).
10. **Fáciles de olvidar**: conflicto de interés (parentesco con el aprobador), aprobaciones en
    paralelo, auditoría completa (bitácora), vigencias solapadas de interinos, parametrización por
    régimen.

## Pendientes de verificación antes de sembrar

- Estructura exacta de la clasificación presupuestaria de Hacienda.
- Nombres exactos de los estratos.
- Texto vigente del Manual de Clases Anchas y del Manual de Especialidades (dgsc.go.cr).
- **Relación de Puestos real del IFAM** (fuente maestra para catálogos y plazas).
