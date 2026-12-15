# Diseño — Incremento 18: Ampliación de datos de la persona

> Primer incremento del programa de **contenido del expediente**
> (`docs/estudios/2026-12-14-expediente-contenido-plan-incrementos.md`, grupo A).
> Extiende el Expediente (Incremento 1) y el Autoservicio (Incremento 8,
> `2026-12-01-gente360-inc8-autoservicio-design.md`). Donde este documento calla,
> rige lo de esos incrementos.

## Intención y por qué
El registro de la persona hoy guarda lo mínimo (identificación, nombre, nacimiento,
contacto, dirección) más dos listas jsonb "solo se guardan y se muestran" (contactos
de emergencia, beneficiarios). Faltan datos que todo expediente de servidor público
necesita y que, además, deben poder **consultarse y reportarse**: estado civil,
nacionalidad, sexo, fotografía, **condición de discapacidad (Ley 7600)** y
**dependientes / carga familiar**. Este incremento los incorpora como datos de
primera clase, respetando el autoservicio existente y tratando la discapacidad como
dato sensible.

## Metas
- `persona` gana **estado civil**, **nacionalidad** y **sexo/género**, editables por
  el **autoservicio** existente (el funcionario solicita, RRHH aprueba en la bandeja).
- **Fotografía** del funcionario, almacenada con el módulo de Documentos (tipo
  documental "Fotografía"), mostrada en la ficha; la foto vigente es el último
  documento activo de ese tipo.
- **Dependientes / carga familiar** como **tabla consultable** (una fila por
  dependiente): nombre, identificación, parentesco, fecha de nacimiento, si es carga
  familiar y si tiene discapacidad. Se registran/editan por el mismo flujo de
  autoservicio (como beneficiarios) y quedan materializados en tabla para consulta y
  reportería.
- **Condición de discapacidad (Ley 7600)** como **tabla consultable y confidencial**:
  si tiene discapacidad, tipo, descripción, **ajustes razonables** y dictamen adjunto
  opcional. Reportable ("personas con discapacidad") pero con lectura restringida por
  permiso; el propio funcionario ve la suya.
- Todo lo nuevo aparece en la **ficha del Expediente 360** y, lo autoservible, en la
  pantalla de **mis datos**; la **bandeja de RRHH** muestra los nuevos campos en el
  comparativo de la solicitud.

## No-metas / anti-metas
- No se calcula ni se paga **asignación familiar** ni ningún plus: la carga familiar
  solo se **registra** (Gente 360 no cubre nómina).
- La foto es de **identificación visual**; no es biométrico ni para reconocimiento
  facial.
- No se lleva historial completo de la condición de discapacidad: hay **una fila
  vigente** por persona; el rastro de cambios queda en la **bitácora**.
- **Anti-meta:** que los datos de discapacidad sean visibles para cualquier rol con
  acceso al expediente. La lectura exige permiso específico; por defecto son
  confidenciales.
- **Anti-meta:** introducir catálogos nuevos de BD para valores cerrados simples; se
  usan constantes validadas en servidor (patrón `NivelConfidencialidad`).

## Restricciones (del proyecto)
- .NET 10 Minimal API + EF Core con **migraciones** (no EnsureCreated). Un cambio de
  esquema = una migración nueva.
- PostgreSQL con **RLS**: toda tabla nueva lleva `institucion_id bigint`, su política
  `aislamiento_institucion`, `GRANT` al rol `gente360_app` (NOSUPERUSER +
  NOBYPASSRLS) y AK compuesta `(id, institucion_id)` donde haya FKs entre tablas de
  dominio.
- Angular 22 standalone + signals, zoneless, OnPush. Nada de `[(ngModel)]`.
- Strings de C# y templates: entidades Unicode (`ó`, `ñ`), no tildes
  directas. Este `.md` sí lleva tildes reales.
- Multi-institución: acotado por población + aislado por institución.
- Autorización: `AutorizacionServicio.Puede(actor, recurso, accion)`; admin hace
  bypass. Permisos nuevos sembrados idempotentes (`INSERT ... ON CONFLICT DO NOTHING`).

## Enfoques considerados
- **(A) Tablas consultables — ELEGIDA (con el usuario).** Dependientes y discapacidad
  como entidades propias, con sus columnas, RLS y AK. *Por qué:* habilita consulta y
  reportería (Ley 7600, listas de carga familiar, *health score* del estudio) y
  permite restringir la discapacidad a nivel de tabla. Cuesta un poco más.
- **(B) jsonb simple (como beneficiarios) — descartada.** Rápida, pero "solo se guarda
  y se muestra": no consultable ni reportable, no sirve para Ley 7600 ni alertas.
- **Sub-decisión dentro de A:** discapacidad como **tabla dedicada** (no columnas en
  `persona`), porque es dato de salud con sub-campos y dictamen, y conviene aislar su
  confidencialidad y su acceso.

## Diseño

### Modelo de datos
**Columnas nuevas en `persona`** (todas nullable):
- `estado_civil varchar` — constante validada: `soltero | casado | union_libre |
  divorciado | viudo | separado`.
- `nacionalidad varchar(100)` — texto; se propone default de captura "Costarricense".
- `sexo varchar` — constante validada: `femenino | masculino | no_indica`.

**Tabla `dependiente_familiar`** (consultable):
`id, institucion_id, persona_id, nombre, tipo_identificacion, numero_identificacion,
parentesco (hijo|conyuge|padre|madre|otro), fecha_nacimiento date?, es_carga_familiar
bool, tiene_discapacidad bool, activo bool, fecha_baja timestamptz?, creado_por,
fecha_creacion`. RLS + AK `(id, institucion_id)`, FK a `persona (id, institucion_id)`.
Baja **lógica**: al reemplazar el conjunto activo se marca `activo=false` +
`fecha_baja`, no se borra, para que los dependientes dados de baja sigan consultables
para reportería.

**Tabla `condicion_discapacidad`** (consultable, confidencial; una fila por persona):
`id, institucion_id, persona_id (único), tiene_discapacidad bool, tipo
(fisica|visual|auditiva|cognitiva|psicosocial|multiple|otra)?, descripcion varchar(1000)?,
ajustes_razonables varchar(2000)?, documento_dictamen_id bigint? (FK Documento),
confidencialidad varchar default 'confidencial', registrado_por, fecha_registro,
actualizado_por, fecha_actualizacion`. RLS + AK `(id, institucion_id)`.

**Fotografía:** sin columna nueva. Se reusa el módulo de Documentos; la foto vigente =
último `Documento` activo del tipo "Fotografía" para la persona, guardada con
confidencialidad `normal`. El tipo documental **no se siembra en la migración** (es
catálogo por institución con RLS): se **asegura en tiempo de ejecución** (patrón
`AsegurarAsync`, igual que los tipos de firma) desde el endpoint de carga de foto, que
resuelve el `tipoDocumentalId` en el servidor; el sembrador de demo lo crea para la
institución de demostración.

### Autoservicio y edición
- Se extiende el record `CambiosDatos` con: `EstadoCivil`, `Nacionalidad`, `Sexo` y
  `Dependientes` (lista). El funcionario los propone en **mis datos**; RRHH aprueba en
  la **bandeja** (`actualizacion.aprobar`, alcance de población, separación de
  deberes). Al aprobar, `ActualizarDatosAsync` aplica los campos simples y
  **materializa** la lista de dependientes en `dependiente_familiar` (reemplazo del
  conjunto activo). Mismo patrón que hoy usan contactos de emergencia y beneficiarios.
- **Discapacidad NO va por autoservicio.** Se gestiona solo por RRHH mediante endpoints
  dedicados, con permiso `discapacidad.gestionar`. Su lectura exige `discapacidad.ver`
  (o ser la propia persona en su autoservicio, solo lectura). El dictamen se sube como
  Documento confidencial y se sirve **solo** por el endpoint de discapacidad gated por
  `discapacidad.ver` (o el dueño sobre su propio expediente), **no** por la lista/descarga
  genérica de documentos. Para cerrar el hueco: la lista y descarga genéricas de
  documentos de persona **excluyen** los documentos con confidencialidad distinta de
  `normal` para quien no tenga la autorización correspondiente (hoy solo filtran por
  `personas.ver`, lo que dejaría expuesto el dictamen). El funcionario lee su propio
  dictamen por la ruta de discapacidad, no por el autoservicio de documentos (que filtra
  a `normal`).
- **Foto:** endpoint de carga (multipart) que crea el Documento; disponible tanto para
  RRHH sobre la ficha como para el funcionario sobre su propio expediente.

### Permisos nuevos
`discapacidad.ver`, `discapacidad.gestionar` (sembrados idempotentes). Los campos
simples y dependientes reusan la autorización del autoservicio/edición de persona ya
existente; no agregan permisos.

### API (contratos; firmas exactas al plan)
- `GET` de persona/expediente: el DTO suma `estadoCivil`, `nacionalidad`, `sexo`,
  `fotoUrl`, `dependientes[]` y, **solo si el actor tiene `discapacidad.ver` o es la
  propia persona**, el bloque `discapacidad`.
- Discapacidad: `GET` y `PUT` bajo la persona, gated por los permisos de arriba.
- Foto: `POST`/`GET` de foto bajo la persona y bajo mi-expediente, autenticado por token
  (el frontend la trae por fetch con el JWT y arma un object URL; el DTO expone la ruta
  del endpoint, no una URL pública).
- Dependientes: se escriben por el flujo de `CambiosDatos`; `GET` incluido en el DTO de
  persona. (Si el plan lo ve más simple, RRHH puede además tener CRUD directo; no es
  requisito.)

### Frontend
- **Ficha de persona → Datos personales:** ver/editar estado civil, nacionalidad,
  sexo y foto; sub-sección **Dependientes** (lista con alta/baja); sub-sección
  **Discapacidad** visible solo con permiso, con distintivo "Confidencial".
- **Mis datos (autoservicio):** el funcionario propone los campos simples y sus
  dependientes por el flujo de solicitud; ve su propia discapacidad en **solo lectura**.
- **Bandeja de RRHH:** el comparativo de la solicitud incluye los campos nuevos y los
  dependientes.
- Signals + OnPush; binding con `[ngModel]`/`(ngModelChange)`.

### Migración (una nueva, `Inc18DatosPersona`)
- `AddColumn` estado_civil, nacionalidad, sexo en `persona`.
- `CreateTable` dependiente_familiar y condicion_discapacidad, con política RLS
  `aislamiento_institucion`, `GRANT` a `gente360_app`, AK `(id, institucion_id)` y FKs.
- `INSERT INTO permiso (recurso, accion) VALUES ('discapacidad','ver'),
  ('discapacidad','gestionar') ON CONFLICT DO NOTHING;`
- (El tipo documental "Fotografía" NO se siembra aquí: se asegura en tiempo de ejecución,
  ver sección Fotografía.)
- `Down` revierte columnas, tablas y permisos.

## Decisiones de la revisión de constructor (resueltas en este diseño)
1. **Confidencialidad de discapacidad/dictamen (seguridad).** El dictamen se sirve solo
   por la ruta de discapacidad gated por `discapacidad.ver` (o el dueño); la lista/descarga
   genérica de documentos excluye lo no-`normal` para quien no tenga autorización, cerrando
   una fuga preexistente. (Ver Autoservicio y edición.)
2. **Foto** con confidencialidad `normal`, servida por endpoint autenticado por token.
3. **Tipo documental "Fotografía"** asegurado en tiempo de ejecución, no en la migración.
4. **Dependientes** con baja lógica (`activo` + `fecha_baja`), consultables tras la baja.

## Qué queda al constructor
- Firmas exactas de endpoints y el cableado concreto de la edición por RRHH (reusar la
  ruta de edición de persona existente).
- Valores finales de los catálogos-constante (los conjuntos de arriba son propuesta;
  ajustables sin cambiar el diseño).
- Detalle de maquetación de los componentes (se puede acompañar con un mockup).
- Decisión fina de si los dependientes, además del autoservicio, tienen CRUD directo
  de RRHH.
