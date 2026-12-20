# Diseño — Incremento 19: Documentos de ingreso estructurados

> Segundo incremento del programa de **contenido del expediente**
> (`docs/estudios/2026-12-14-expediente-contenido-plan-incrementos.md`, grupo B).
> Extiende el Expediente (Incremento 1), el Autoservicio (Incremento 8) y reusa los
> módulos de **Documentos** y **Notificaciones** (Incremento 12). Donde este documento
> calla, rige lo de esos incrementos y el patrón del Inc 18
> (`2026-12-14-gente360-inc18-datos-persona-design.md`).

## Intención y por qué
El expediente guarda hoy los atestados y documentos sueltos, pero **no modela los
requisitos de incorporación** que todo ingreso al servicio público exige y que, varios,
**vencen** y deben renovarse: hoja de delincuencia, dictamen médico de ingreso,
juramentación/acta de toma de posesión, declaración jurada de no parentesco (nepotismo)
y consentimiento de tratamiento de datos (Ley 8968). Hoy esos papeles, si acaso, se
cargan como documentos genéricos sin tipo, sin vigencia y sin control de completitud.
Este incremento los incorpora como **registros tipados con vigencia y estado**, con un
**checklist de requisitos de ingreso** por funcionario y **alertas de vencimiento**.

## Metas
- Entidad **`documento_ingreso`**: una fila por requisito presentado (tipo, fecha de
  emisión, fecha de vencimiento opcional, adjunto vía Documentos, observación, estado),
  registrada por RRHH sobre la ficha del funcionario.
- **Checklist de ingreso** por persona: para cada tipo esperado, su estado derivado
  (presentado vigente / vencido / pendiente), visible en la ficha y como insumo del
  *health score* del expediente (mejora D3 del estudio).
- **Alertas de vencimiento** (p. ej. hoja de delincuencia) reusando el worker de
  **Notificaciones** (Inc 12): aviso a RRHH cuando un documento con vencimiento se
  acerca a su fecha límite (umbrales 30/15/7 días, como los demás vencimientos).
- Pestaña **Documentos de ingreso** en el Expediente 360 y lectura en el **autoservicio**
  (el funcionario ve sus propios documentos de ingreso, solo lectura).
- **Anulación lógica** con motivo (sin borrado físico), consultable después.

## No-metas / anti-metas
- No se duplica el almacenamiento del binario: el PDF vive en **Documentos**; la entidad
  guarda los **campos** (tipo, vigencia, estado) y referencia al Documento.
- No se introduce un catálogo de BD para el conjunto cerrado de tipos: **constante
  validada en servidor** (patrón `NivelConfidencialidad` / Inc 18), igual para el estado.
- No se parametriza por institución **cuáles** requisitos son obligatorios en v1: el
  checklist cubre los 5 tipos estándar; una matriz de obligatoriedad por institución es
  follow-up (mejora de parametrización).
- **Anti-meta:** reimplementar carga/descarga de archivos: se reusa el módulo Documentos
  (huella SHA-256, almacén fuera de BD) y el patrón multipart del Inc 18 (foto).
- No se escribe por autoservicio: el funcionario **solo lee** sus documentos de ingreso
  (los registra RRHH, que es quien recibe y verifica el papel físico).

## Restricciones (del proyecto)
- .NET 10 Minimal API + EF Core con **migraciones** (carpeta `Migraciones`, no
  EnsureCreated). Un cambio de esquema = una migración nueva.
- PostgreSQL con **RLS**: la tabla nueva lleva `institucion_id bigint`, política
  `aislamiento_institucion`, `GRANT` a `gente360_app` (NOSUPERUSER + NOBYPASSRLS) y AK
  compuesta `(id, institucion_id)` para las FKs entre tablas de dominio.
- Angular 22 standalone + signals, zoneless, OnPush. Nada de `[(ngModel)]`.
- Strings de C# y templates: entidades Unicode (`\u00f3`, `\u00f1`), no tildes directas.
  Este `.md` sí lleva tildes reales.
- Multi-institución: acotado por **población** (unidad del nombramiento vigente +
  descendientes, falla cerrada, fuera de alcance = 404) + aislado por institución.
- Autorización: `AutorizacionServicio`; admin hace bypass. Se **reusan** `expediente.ver`
  / `expediente.editar` (no se agregan permisos).

## Enfoques considerados
- **(A) Entidad tipada con vigencia + checklist derivado — ELEGIDA.** `documento_ingreso`
  con columnas propias, RLS y AK; el checklist se **deriva** (no se persiste) de los
  registros vigentes por tipo. *Por qué:* habilita control de completitud, vencimiento,
  alertas y reportería, reusando Documentos para el binario. Es el patrón del roadmap.
- **(B) Documento genérico con un campo "tipo de ingreso" — descartada.** Mínima, pero no
  modela vigencia/estado por requisito ni permite checklist/alertas; deja el control de
  completitud en el aire.
- **Sub-decisión:** el checklist es **derivado en consulta**, no una tabla de estado, para
  no duplicar verdad; el estado por tipo se calcula de los registros vigentes a la fecha.

## Diseño

### Modelo de datos
**Tabla `documento_ingreso`** (consultable):
`id, institucion_id, persona_id, tipo, fecha_emision date, fecha_vencimiento date?,
documento_id bigint? (FK Documento), observacion varchar(1000)?, estado,
registrado_por, fecha_registro timestamptz, anulado_por?, fecha_anulacion timestamptz?,
motivo_anulacion varchar(500)?`.
- RLS `aislamiento_institucion` + GRANT a `gente360_app`; AK `(id, institucion_id)`;
  FK a `persona (id, institucion_id)` (Restrict) y a `documento (id, institucion_id)`
  (SetNull/Restrict — el documento no se borra físicamente).
- `tipo` = constante validada: `hoja_delincuencia | dictamen_medico | juramentacion |
  declaracion_no_parentesco | consentimiento_datos`.
- `estado` = constante: `Registrado | Anulado` (baja **lógica** con motivo; sin DELETE).
- **Vencido es derivado**, no almacenado: un registro `Registrado` con
  `fecha_vencimiento < hoy` se muestra "Vencido"; se calcula al consultar (como el
  estado diario de asistencia). `fecha_vencimiento` es nullable — solo algunos tipos
  vencen (hoja de delincuencia; dictamen médico si la institución lo renueva);
  juramentación, no parentesco y consentimiento son de una vez (sin vencimiento).

**Checklist de ingreso (derivado, no es tabla):** para cada uno de los 5 tipos
estándar, el servicio calcula su `EstadoRequisito`:
`Pendiente` (sin registro Registrado) | `Vigente` (registro Registrado sin vencimiento,
o con `fecha_vencimiento >= hoy`) | `Vencido` (registro Registrado con
`fecha_vencimiento < hoy`). Se expone junto a la lista en el GET de la persona.

### Adjunto y confidencialidad
- El PDF/soporte se guarda con el módulo **Documentos** (huella SHA-256, almacén fuera
  de BD) y se referencia por `documento_id` (un `long?` simple, **sin FK**: `Documento`
  no tiene clave alterna a la cual apuntar). La confidencialidad se fija **por tipo**:
  `hoja_delincuencia` y `dictamen_medico` se guardan **`confidencial`**; `juramentacion`,
  `declaracion_no_parentesco` y `consentimiento_datos` quedan **`normal`**.
- Los adjuntos confidenciales se sirven únicamente por el endpoint dedicado de documentos
  de ingreso (`expediente.ver` + población) y al propio funcionario por `/me`. La lista
  genérica de documentos está gated por `personas.ver`, y los documentos no `normal`
  exigen además la habilitación confidencial (`discapacidad.ver`), por lo que quedan
  ocultos para quien solo tiene `personas.ver`. Es consistente con el Inc 18, donde el
  dictamen médico se guardó `confidencial`.

### Registro, anulación y vencimiento
- **Registrar** (RRHH, `expediente.editar` + población): crea el Documento (multipart,
  patrón foto del Inc 18) **y** la fila `documento_ingreso` en **una transacción**, con
  bitácora (`documento_ingreso_registrado`). Valida tipo/fechas (422): `fecha_emision`
  obligatoria y no futura; `fecha_vencimiento >= fecha_emision` cuando venga; observación
  <= 1000. El adjunto es opcional (se puede registrar el hito y adjuntar luego), pero se
  recomienda; <= 25 MiB (tope del patrón de carga).
- **Anular** (RRHH, `expediente.editar`): `estado=Anulado` + motivo (<= 500, obligatorio),
  `anulado_por`/`fecha_anulacion`; 409 si ya anulado; sin DELETE. El Documento adjunto se
  conserva. Bitácora `documento_ingreso_anulado`.
- **Vencimiento (Notificaciones, Inc 12):** se agrega un generador de vencimientos que,
  por institución, busca `documento_ingreso` `Registrado` con `fecha_vencimiento` en la
  ventana [hoy, hoy+umbral] (umbrales 30/15/7, como nombramientos/incapacidades) y emite
  una notificación **`documento_ingreso_por_vencer`** idempotente
  (clave `venc:documento_ingreso:<id>:<umbral>:<uid>`). Destino: RRHH
  (`ReglaDestino.RolConPermiso("expediente","editar")`), ruta a la ficha/pestaña.

### API (contratos; firmas exactas al plan)
- `GET /personas/{id}/documentos-ingreso` → `{ checklist: [{tipo, estado}], items: [...] }`
  (gated `expediente.ver` + población; 404 fuera de alcance).
- `POST /personas/{id}/documentos-ingreso` (multipart: archivo opcional + tipo, fechas,
  observación) → crea Documento + registro (gated `expediente.editar` + población).
- `POST /personas/{id}/documentos-ingreso/{did}/anular` (motivo) → anula (gated
  `expediente.editar`).
- `GET /personas/{id}/documentos-ingreso/{did}/archivo` → descarga el adjunto (gated
  `expediente.ver` + población; 404 si no hay adjunto).
- `GET /me/documentos-ingreso` → autoservicio **solo lectura** (persona ligada; incluye
  checklist propio) + `GET /me/documentos-ingreso/{did}/archivo` para su propio adjunto.

### Frontend (Angular 22)
- **Ficha de persona → pestaña nueva "Documentos de ingreso":** el **checklist** (5
  requisitos con distintivo de estado Vigente/Vencido/Pendiente) + la lista con registrar
  (formulario: tipo, fechas, observación, adjunto), anular y descargar. Botones de
  escritura ocultos sin `expediente.editar`.
- **Mi expediente (autoservicio):** sección **solo lectura** "Mis documentos de ingreso"
  con el checklist y la lista; descarga del propio adjunto.
- Línea de tiempo: registrar un documento de ingreso suma un evento (tipo nuevo), dentro
  de la tarea transversal de ampliar la línea de tiempo.
- Signals + OnPush; binding con `[ngModel]`/`(ngModelChange)`.

### Migración (una nueva, `Inc19DocumentosIngreso`)
- `CreateTable documento_ingreso` con política RLS `aislamiento_institucion`, `GRANT` a
  `gente360_app`, AK `(id, institucion_id)` y FKs compuestas a `persona` y `documento`.
- **Sin permiso nuevo** (reusa `expediente.ver`/`expediente.editar`).
- Índice por `(institucion_id, persona_id)` y por `(institucion_id, fecha_vencimiento)`
  (para el generador de vencimientos).
- `Down` revierte la tabla.

## Qué queda al constructor
- Firmas exactas de endpoints, el record del DTO y el cableado del multipart (reusar el
  patrón de `FotoPersonaEndpoints` del Inc 18 para crear el Documento).
- El enganche exacto del generador de vencimientos en el worker de Notificaciones
  (`CatalogoTiposNotificacion`, `ReglaDestino`, `ResolutorDestinatarios`,
  `GeneradorEventos`/vencimientos) — un tipo nuevo, aditivo, sin tocar los existentes.
- Valores finales de los conjuntos-constante (tipos/estado) y del texto de UI.
- Detalle de maquetación de la pestaña y del checklist.
- Si el adjunto se exige o se permite registrar el hito sin archivo (propuesta: opcional).
