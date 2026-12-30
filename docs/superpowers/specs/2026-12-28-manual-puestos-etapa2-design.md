# Manual de Puestos · Etapa 2 (Inc 30) — Diseño

Sub-incremento #2 del programa Nómina Salarial
(`2026-12-27-nomina-salarial-programa-design.md`). Cubre RQ 08-05, 08-07 y 08-10 del
RQ 08 v7.

## 1. Intención

Recursos Humanos necesita ver, dentro del Manual de Puestos, **qué puestos existen por
clase, quién los ocupa, en qué estado están y qué pluses tienen por resolución legal**, y
mantener un **manual específico por puesto** con sus requisitos. Además, cuando una
acción de personal libera una plaza, el manual debe reflejarlo sin que nadie lo digite.

Por qué ahora: los sub-incrementos #3 (estructura salarial con montos) y #5 (motor de
cálculo) necesitan saber qué pluses tiene cada puesto; ese dato nace aquí.

## 2. Metas, no-metas y anti-metas

**Metas**

1. Pestaña "Estructura organizacional" activa en el Manual de Puestos, por clase.
2. Estado del puesto con los cuatro valores del RQ, calculado.
3. Historial de titulares por puesto.
4. Pluses por puesto ("Resolución Legal") con observación al asignar y al quitar, e
   historial.
5. Registro de la ausencia temporal del titular en propiedad y cobertura interina de la
   misma plaza.
6. Pestaña "Puestos específicos" activa: índice, ver detalle y editar requisitos.

**No-metas (quedan fuera)**

- El check "Genera vacante" en el mantenimiento de motivos (08-33) y la creación
  automática de la ausencia desde una acción de personal. Aquí la ausencia la registra
  Recursos Humanos a mano; el punto de enganche queda descrito en §6.4.
- La pestaña "Estructura Salarial" del expediente del colaborador (08-11, sub-incremento
  #6). El ícono de enlace que pide 08-05 hacia esa pestaña se entrega con ella; mientras
  tanto el historial de resoluciones se consulta en el propio puesto.
- Montos de los pluses (08-06, sub-incremento #3).
- Flujo de aprobación o versiones para el manual específico.
- MFA (D1 sigue diferido).

**Anti-metas (sería un fracaso aunque funcione)**

- Que exista un segundo lugar donde se digite quién ocupa una plaza. El titular solo
  cambia por nombramientos y acciones de personal.
- Que el historial de titulares pueda editarse o perderse.
- Que el cambio a la regla de ocupación permita dos titulares ordinarios en una plaza.

## 3. Restricciones

Las del repositorio (ver plan #1, "Global Constraints"), en particular:

- RLS nativa por `institucion_id`, política `aislamiento_institucion`, GRANT a
  `gente360_app`, dentro de la migración con `migrationBuilder.Sql`.
- Dos contextos: `Gente360DbContext` (`public`) y `PlanillasDbContext` (`planilla`).
- Sin tildes ni ñ literales en strings de C# ni en `.ts`; `.html` con entidades.
- Angular 22: `@if`/`@for`, signals, nunca `[(ngModel)]`.
- Bitácora después del commit; nunca salario ni datos sensibles.
- Suite backend con `-- xUnit.MaxParallelThreads=2`.

## 4. Enfoques considerados

**A. Vista sobre plazas y nombramientos (elegido).** La pestaña no tiene tabla propia de
puestos: lee `plaza` (ya ligada a `clase_puesto`) y `nombramiento`. El estado se calcula.
Lo nuevo es solo lo que hoy no existe: ausencia del titular, pluses por puesto y manual
específico.
*Ventaja:* una sola verdad sobre la ocupación; 08-10 se cumple sin copiar datos.
*Costo:* se aparta de la letra del RQ, que describe titular y estado como seleccionables.

**B. Tabla propia editable, como dice el RQ.** Una tabla `puesto_estructura` con titular
y estado digitados, sincronizada con acciones de personal.
*Descartado:* duplica plazas y nombramientos, y obliga a mantener dos verdades en sync.

**C. Vista (A) pero sin cobertura interina.** Mostrar "Vacante interina" sin permitir
nombrar al interino en la misma plaza.
*Descartado:* el estado "Vacante interina" quedaría sin salida; el interino tendría que
ir a otra plaza y el manual mostraría algo falso.

Elección: **A**, recomendada por Claude y presentada al usuario; el usuario confirmó la
definición de "Vacante interina" que A necesita. La aprobación de este documento
confirma el enfoque.

## 5. Lo que decidió el usuario

- "Vacante en propiedad" = plaza sin titular.
- "Vacante interina" = plaza cuyo titular en propiedad está ausente temporalmente
  (licencia, incapacidad larga) y puede ocuparse de forma interina.

Todo lo demás de este documento son propuestas de Claude, marcadas en §11.

## 6. Diseño

### 6.1 Puesto = plaza

Un "puesto" de la estructura es una `plaza` con `ClaseDePuestoId` igual a la clase que
se está viendo y `Estado` Activa o Congelada (las Eliminadas no aparecen). Las plazas sin
clase no aparecen en ninguna estructura; la pestaña muestra un aviso con cuántas hay y
enlace a la pantalla de Plazas.

Columnas:

| Columna | Origen |
|---|---|
| Puesto | `Numero` + nombre de la clase, en un solo texto |
| Dependencia organizacional | unidad superior inmediata (`Unidad.PadreId`) de la unidad de la plaza; vacío si no tiene |
| Unidad funcional | `Plaza.UnidadId` |
| Estado | calculado (§6.2); si la plaza está Congelada, además una marca "Congelada" |
| Titular | calculado (§6.2) |
| Resolución legal | pluses vigentes del puesto (§6.5) |
| Historial | abre el historial de titulares (§6.6) |

Puesto, dependencia, unidad y titular **no se editan aquí**: se cambian en Plazas y en
Acciones de Personal, y la pestaña enlaza a esas pantallas.

### 6.2 Estado y titular (a una fecha de corte, por defecto hoy)

Sea *ordinario* el nombramiento vigente sobre la plaza que no es sustitución, y
*sustituto* el nombramiento vigente marcado como sustitución (§6.3).

| Ordinario | Ausencia activa | Sustituto | Estado | Titular mostrado |
|---|---|---|---|---|
| no | — | no | Vacante en propiedad | vacío |
| sí, condición Propiedad | no | — | Propiedad | el ordinario |
| sí, otra condición | no | — | Interino | el ordinario (con su condición real como texto secundario) |
| sí | sí | no | Vacante interina | vacío; se indica "Propietario ausente: nombre" |
| cualquiera | — | sí | Interino | el sustituto; si hay ordinario, "Propietario ausente: nombre" |

Las condiciones Confianza y Plazo fijo no existen en el RQ: se agrupan en "Interino".

### 6.3 Cobertura interina de una plaza con titular ausente

Hoy la restricción `ex_nombramiento_plaza_ocupacion` permite un solo nombramiento vigente
por plaza. Cambia así:

- `nombramiento.es_sustitucion boolean not null default false`.
- La exclusión actual pasa a aplicar solo a los que **no** son sustitución.
- Una segunda exclusión idéntica aplica solo a los que **sí** lo son (a lo sumo un
  sustituto por plaza a la vez).

Reglas, validadas en los dos puntos donde nace un nombramiento
(`NombramientoRepositorio` y `SolicitudAccionPersonalRepositorio.AplicarAsync`):

- Si en la fecha de inicio la plaza tiene ordinario con ausencia activa, el nuevo
  nombramiento se marca solo como sustitución y su condición debe ser Interino; con otra
  condición se rechaza (409 con mensaje claro).
- Si la plaza no tiene ausencia activa, todo sigue como hoy.
- Nadie marca `es_sustitucion` a mano: lo deriva el sistema.
- Un sustituto no puede iniciar antes de la ausencia. Su vigencia puede quedar abierta.

### 6.4 Ausencia del titular

Tabla nueva `ausencia_titular_plaza` (`public`): `plaza_id`, `nombramiento_id` (el
ordinario ausente), `desde`, `hasta` (nulo = abierta), `motivo` (texto corto),
`observacion`, quién y cuándo la registró y la cerró.

- Está *activa* en una fecha si `desde <= fecha`, (`hasta` nulo o `fecha <= hasta`) y su
  nombramiento sigue vigente. Si el propietario cesa, la ausencia deja de contar sola.
- Solo se registra sobre un ordinario con condición Propiedad. Una ausencia abierta por
  nombramiento a la vez.
- **Reintegro** = cerrar la ausencia con fecha. Se rechaza (409) si hay un sustituto cuya
  vigencia pasa de esa fecha: primero se cierra al sustituto.
- No se borra; se cierra. Corrección de `motivo`/`observacion` permitida mientras está
  abierta.
- Permiso: `plazas.gestionar` (afecta la regla de ocupación). Se opera desde la pestaña
  de estructura.

Enganche para 08-33: un servicio `IAusenciaTitular.RegistrarAsync(...)` que el punto
único de aplicación de acciones podrá llamar cuando exista el check "Genera vacante". En
este incremento solo lo llama el endpoint.

### 6.5 Resolución legal (pluses por puesto)

Tabla nueva `planilla.plus_puesto` (contexto de planillas, junto a `plus_salarial`):
`plaza_id`, `plus_id`, `asignado_en`, `asignado_por`, `observacion_asignacion`,
`retirado_en`, `retirado_por`, `observacion_retiro`. La fila vigente es la que tiene
`retirado_en` nulo; índice único parcial `(institucion_id, plaza_id, plus_id)` sobre las
vigentes. La misma tabla es el historial (nunca se borra ni se edita una fila cerrada).

- Asignar: solo pluses activos; observación obligatoria (modal al guardar).
- Quitar: observación obligatoria (modal).
- Varios cambios en un guardado van en una transacción; cada uno con su observación.
- Historial de resoluciones del puesto: tabla con plus, acción, fecha, quién y
  observación, en un modal de la misma pestaña.
- Lectura con `manual-puestos.ver`; cambios con `manual-puestos.gestionar`.

### 6.6 Historial de titulares

Todos los nombramientos que han pasado por la plaza, del más reciente al más antiguo:
titular, fecha desde, fecha hasta, número de AP, si fue sustitución, y — cuando el
nombramiento nació de una solicitud de acción de personal — el tipo de movimiento, la
observación de la solicitud y un enlace "Ver" al detalle de la acción en pestaña nueva.
Es solo lectura y sale de datos que ya existen; no hay tabla nueva.

### 6.7 Manual de puestos específico

Pestaña "Puestos específicos" de la clase.

- **Índice:** las mismas plazas de §6.1 con Puesto, Estado, Titular y acciones Ver
  detalle / Editar.
- **No se materializa** una fila por plaza: toda plaza de la estructura "tiene" manual;
  la fila se crea al primer guardado. Así una plaza nueva aparece sola y nada se crea ni
  se borra desde esta pantalla.
- **Datos del puesto** (nombre, dependencia, unidad, estado, titular, resolución legal):
  solo lectura, de §6.1–6.5.
- **Requisitos**, una tabla por subtítulo, con agregar línea, quitar línea, reordenar y
  búsqueda en la tabla:
  - Académicos: grado académico (catálogo existente `CatalogoGradoAcademico`) + énfasis.
  - Experiencias, Capacitaciones, Requisitos legales, Otros: texto por línea.
- **Colegio profesional:** check opcional.
- **Finalizado:** el manual tiene una marca propia En edición / Finalizado. Editar solo
  está disponible en edición. Acciones "Finalizar" y "Reabrir" con
  `manual-puestos.gestionar`.
- Validación al guardar: ninguna línea vacía; en Académicos el grado es obligatorio.
- Tablas nuevas en `public`: `manual_puesto_especifico` (una por plaza: colegio
  profesional, finalizado, quién/cuándo) y `requisito_puesto_especifico` (tipo, grado
  académico opcional, texto, orden). El guardado de requisitos reemplaza por diferencia
  por id (no borrar-y-reinsertar).

### 6.8 Sincronización con acciones de personal (08-10)

No hay código de sincronización: el estado es una consulta.

| Hecho | Resultado en el manual |
|---|---|
| Cese o traslado del propietario | Vacante en propiedad |
| Cese o traslado de un interino ordinario | Vacante en propiedad |
| Se registra ausencia del propietario | Vacante interina |
| Se nombra interino sobre plaza con ausencia | Interino |
| Cesa el sustituto, ausencia sigue | Vacante interina |
| Reintegro del propietario | Propiedad |

El historial no se toca en ningún caso.

### 6.9 API (prefijos existentes)

- `GET /manual-puestos/clases/{claseId}/estructura?corte=` — filas de §6.1.
- `GET /manual-puestos/puestos/{plazaId}/titulares` — §6.6.
- `GET /manual-puestos/puestos/{plazaId}/resoluciones` — vigentes + historial.
- `PUT /manual-puestos/puestos/{plazaId}/resoluciones` — `{asignar:[{plusId,
  observacion}], quitar:[{plusId, observacion}]}`.
- `POST /manual-puestos/puestos/{plazaId}/ausencias`, `PUT .../ausencias/{id}`,
  `POST .../ausencias/{id}/reintegro`.
- `GET|PUT /manual-puestos/puestos/{plazaId}/especifico`,
  `POST .../especifico/finalizar`, `POST .../especifico/reabrir`.

Toda ruta por `plazaId` responde 404 si la plaza es de otra institución (RLS) o no tiene
clase.

### 6.10 Bitácora

`puesto_plus_asignado`, `puesto_plus_retirado`, `plaza_ausencia_registrada`,
`plaza_ausencia_editada`, `plaza_reintegro_registrado`, `manual_especifico_guardado`,
`manual_especifico_finalizado`, `manual_especifico_reabierto`. Sin nombres de personas en
el detalle; solo ids.

### 6.11 Migraciones

- `Gente360DbContext`: `Inc30ManualEtapa2` — columna y exclusiones de §6.3, tablas de
  §6.4 y §6.7, RLS y GRANT.
- `PlanillasDbContext`: `Inc30PlusPuesto` — tabla de §6.5 con FK a `plus_salarial` y FK
  por SQL a `public.plaza`.
- Sin permisos nuevos.

## 7. Pruebas que deben existir

- Los cinco renglones de la tabla de §6.2 y los seis de §6.8.
- Dos ordinarios traslapados en una plaza siguen rechazados; dos sustitutos traslapados
  también; ordinario + sustituto con ausencia, aceptado.
- Nombramiento no interino sobre plaza con ausencia: 409.
- Reintegro con sustituto vigente: 409.
- RLS de lectura y escritura cruzada en las cuatro tablas nuevas.
- Plus inactivo no se asigna; observación vacía, 400; doble asignación del mismo plus,
  409.
- Manual finalizado no se edita; guardado concurrente no duplica filas.
- Frontend: las dos pestañas, modales de observación, modo consulta con solo
  `manual-puestos.ver`.

## 8. Lo que queda al constructor

Nombres exactos de clases y archivos, forma de los DTO, división en tareas, diseño visual
dentro del estilo actual del Manual de Puestos, y si el corte por fecha se expone en la
interfaz o solo en la API.

## 9. Riesgo principal

Cambiar la exclusión de ocupación toca una invariante de Inc 11 usada por ingreso,
acciones de personal, vacaciones y carrera. La migración debe ser equivalente para los
datos existentes (todos quedan `es_sustitucion = false`) y la suite completa de Plazas y
Acciones debe seguir verde.

## 10. Despliegue

Dos migraciones a QA y prod. Sin configuración de negocio obligatoria: los datos nuevos
arrancan vacíos.

## 11. Decisiones de Claude (para que el usuario las revise)

1. Enfoque de vista (§4-A).
2. Cobertura interina dentro de este incremento, con `es_sustitucion` derivado (§6.3).
3. La ausencia se registra a mano por ahora; automático cuando exista 08-33 (§6.4).
4. Ausencia con `plazas.gestionar`; pluses y manual específico con
   `manual-puestos.gestionar`; ver nombres de titulares basta `manual-puestos.ver`.
5. Confianza y Plazo fijo se muestran como "Interino" (§6.2).
6. "Dependencia organizacional" = unidad superior inmediata (§6.1).
7. Enlace al expediente "Estructura Salarial" diferido al #6; historial de resoluciones
   en el puesto (§2).
8. Manual específico sin fila materializada, con Finalizar/Reabrir y sin flujo de
   aprobación (§6.7).
9. No se copian requisitos desde la descripción de la clase.
10. Plazas Congeladas se muestran; Eliminadas no.

## 12. Precisiones tras la revisión del constructor

Estas precisiones mandan sobre el texto anterior cuando difieren.

1. **La ausencia se liga a persona + plaza, no a un nombramiento** (corrige §6.4):
   `ausencia_titular_plaza` lleva `persona_id` en vez de `nombramiento_id`. Está activa
   mientras esa persona tenga un nombramiento ordinario vigente sobre esa plaza. Así una
   acción que le cambia el nombramiento al propietario sobre su misma plaza (prórroga,
   cambio de jornada, reasignación) no apaga la ausencia.
2. **La derivación de `es_sustitucion` ignora a la misma persona** (precisa §6.3): el
   nuevo nombramiento es sustitución solo si la plaza tiene un ordinario vigente **de otra
   persona** con ausencia activa. El propietario ausente que se re-nombra en su plaza sigue
   siendo ordinario y no se le exige condición Interino.
3. **Propietario que cesa o se traslada con sustituto vigente:** el sustituto queda como
   está y el estado es "Interino" (renglón 5 de §6.2). Mientras haya un sustituto vigente
   sin ausencia activa que lo respalde, **no se puede nombrar un nuevo ordinario** en la
   plaza (409: primero se cierra al interino). Un sustituto nunca se convierte en
   ordinario; se cierra y se nombra de nuevo.
4. **Consumidores existentes de "ocupante de la plaza":**
   - `PlazaRepositorio.OcupantesEnAsync` hoy arma un diccionario por plaza y reventaría
     con dos nombramientos: debe devolver como ocupante al ordinario si existe, y si no al
     sustituto, y exponer aparte al sustituto.
   - Una plaza con propietario ausente **cuenta como ocupada** en el filtro de vacantes,
     en congelar (`RequiereVacante`) y en dotación.
   - `SincronizadorReclutamiento`: la plaza sigue ocupada y el ocupante que se envía es el
     ordinario si existe. Reclutar para una vacante interina queda fuera.
5. **Concurrencia:** las dos rutas que crean nombramientos y las de ausencia/reintegro
   bloquean la fila de la plaza (`SELECT ... FOR UPDATE`) dentro de su transacción antes
   de evaluar las reglas.
6. **Errores:** la segunda exclusión se llama `ex_nombramiento_plaza_sustitucion` y tiene
   su propio mapeo. Resultados nuevos, todos 409 con mensaje propio: sustituto traslapado,
   sustituto con condición distinta de Interino, ordinario nuevo con sustituto vigente,
   reintegro con sustituto vigente.
7. **Pluses y módulo de Planillas (aprobado por el usuario el 2026-12-28):** los endpoints
   de resolución legal viven bajo `/manual-puestos`, leen `PlanillasDbContext` y no pasan
   por la custodia de `planilla.*`. Propuesta: con `manual-puestos.ver` se ven código y
   nombre de los pluses del puesto (nunca montos) y con `manual-puestos.gestionar` se
   asignan y quitan. Si la institución no tiene pluses, el selector lo dice y enlaza al
   mantenimiento de pluses.
8. Rutas que insertan nombramientos, verificadas: `NombramientoRepositorio.CrearAsync` y
   `SolicitudAccionPersonalRepositorio.AplicarAsync` (más el sembrador, cubierto por el
   valor por defecto).
