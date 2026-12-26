# Despliegue — Incremento 28: Planillas, cimientos (esquema `planilla`)

**Rama:** `feat/planillas-inc28` · **Base:** `main`
**Alcance:** primer paso del módulo de planillas/nómina. Esta tarea agrega el esquema PostgreSQL `planilla`,
un **segundo contexto de EF Core** (`PlanillasDbContext`) con su propio historial de migraciones
(`planilla.__ef_migrations_planillas`) y la función `planilla.proteger_aprobado()`.

## 1. Advertencia: ahora existen DOS contextos

Desde este incremento, **todo comando `dotnet ef` debe llevar `--context`**. Las guías de despliegue
anteriores (`despliegue-inc1.2.md` … `despliegue-inc12.md`) omiten `--context`; con dos contextos EF
falla con «More than one DbContext was found». Al seguirlas, agregar `--context Gente360DbContext`.

## 2. Base de datos (por ambiente: dev, QA, prod)

**Prerrequisito: el Incremento 27 (Carrera Profesional) debe estar aplicado antes.** La rama integró `main` con el
Inc 27; su migración `20261226184848_Inc28AccesosReservados` (contexto principal: tablas `acceso_reservado` y
`custodio_acceso`, RLS/policy/GRANT y siembra de los permisos `planilla.*`) va **después** de la última del Inc 27
(`20261226083626_Inc27Recurso`). Antes del 26-dic-2026 esta migración se llamaba `20261226072740_Inc28AccesosReservados`
y quedaba intercalada entre las del Inc 27; se regeneró con SQL idéntico (solo cambia el MigrationId). Si algún ambiente
llegó a aplicar el id viejo, renombrar la fila en `__EFMigrationsHistory` al id nuevo en lugar de reaplicarla.

Orden en el contexto principal: … → migraciones del Inc 27 (`20261226012937` … `20261226083626_Inc27Recurso`) →
`20261226184848_Inc28AccesosReservados`. `database update` del paso 1 las aplica todas en ese orden.

Aplicar **en este orden** (la segunda migración otorga `USAGE` sobre el esquema a `gente360_app`, rol que
crea la primera):

1. Contexto principal (esquema `public`):
   ```
   dotnet ef database update --context Gente360DbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --connection "<cadena admin>"
   ```
2. Contexto de planillas (esquema `planilla`):
   ```
   dotnet ef database update --context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --connection "<cadena admin>"
   ```

Precondición: el rol que corre migraciones puede `CREATE EXTENSION btree_gist` (ya usado por nombramientos) y
`CREATE SCHEMA`. La migración `Inc28EsquemaPlanilla` es idempotente salvo la función, que se crea una sola vez
(el historial evita reaplicarla). El `Down` elimina la función pero **no** el esquema, porque allí vive el historial.

## 3. Reglas de seguridad del esquema

- `gente360_app` recibe solo `USAGE` sobre `planilla`: **no puede crear objetos** en él.
- Ninguna tabla de `planilla` otorgará `DELETE` a `gente360_app`; toda tabla con `institucion_id` lleva RLS
  (`aislamiento_institucion`) y la prueba de no fuga (`NoFugaTests`) recorre `public` y `planilla`.

## 4. Verificación

`dotnet test backend --filter "EsquemaPlanilla|NoFuga"`.

## 5. Parámetros nacionales (`Inc28ParametroNacional`, contexto `PlanillasDbContext`)

Se aplica con el mismo comando del paso 2 (`--context PlanillasDbContext`). Crea `planilla.parametro_nacional`, la
**única tabla nacional** del esquema (sin `institucion_id`; está declarada en `NoFugaTests`):

- Restricciones: vigencia `hasta > desde`, **dos personas** (`resuelto_por <> propuesto_por`), exclusión GiST sin
  traslape de vigencias aprobadas del mismo código, `estado`/`tipo` NOT NULL con valores cerrados, y un único registro
  vivo (no rechazado) por código y fecha de inicio.
- Trigger `tr_parametro_nacional_aprobado` → `planilla.proteger_aprobado()`: un aprobado solo admite cerrar su vigencia.
- Ciclo de aprobación en la BD: `ck_parametro_nacional_resolucion` (todo lo que no es *Propuesto* lleva `resuelto_por` y
  `resuelto_en`) y trigger `tr_parametro_nacional_rechazado` → `planilla.proteger_parametro_rechazado()`: un *Rechazado* es
  definitivo (no cambia de estado ni de datos).
- RLS: `lectura_general` (todos leen); `alta_plataforma` / `cambio_plataforma` (solo una sesión **sin** institución
  escribe). `GRANT SELECT, INSERT, UPDATE` a `gente360_app`; **sin DELETE**.
- **No siembra datos.** El archivo `docs/planillas/planillas-parametros-nacionales-2027.json` se carga con
  `POST /plataforma/planillas/parametros/importar` (queda todo *Propuesto*) y cada parámetro lo aprueba una persona
  distinta de quien lo propuso (`POST /plataforma/planillas/parametros/{id}/aprobar`). `MINIMO_INEMBARGABLE` no se
  aprueba hasta contar con la confirmación escrita del MTSS.
- Avisos: el pase diario notifica `planilla_normativa_publicada` y, desde el 17 de diciembre,
  `planilla_normativa_faltante` (tramos de renta sin aprobar para el 1 de enero) a quien tenga `planilla.configurar` en
  instituciones con planillas activo.

## 6. Configuración institucional y excepciones (`Inc28ConfiguracionPlanilla`, contexto `PlanillasDbContext`)

Se aplica con el mismo comando del paso 2. Crea dos tablas **por institución** (RLS `aislamiento_institucion`, FK a
`public.institucion`, llave compuesta `(id, institucion_id)`, `GRANT SELECT, INSERT, UPDATE` sin DELETE):

- `planilla.configuracion_planilla`: una fila por institución (índice único). Tipo de institución, mes de inicio del
  aguinaldo (+ `aguinaldo_validado`), frecuencia de pago y redondeo. El paquete institucional solo **propone** el mes de
  aguinaldo (Gobierno central: noviembre; los demás: diciembre); queda pendiente hasta que la institución lo envía
  explícitamente en `PUT /planillas/configuracion`.
- `planilla.parametro_institucion`: excepciones a los parámetros nacionales con las mismas reglas que
  `parametro_nacional` (dos personas, resolución, vigencia, norma no vacía, exclusión GiST con `institucion_id WITH =`
  primero, triggers `proteger_aprobado` y `proteger_parametro_rechazado` reutilizados, único vivo por institución/código/
  fecha de inicio). Propone `planilla.configurar`; aprueba o rechaza otra persona con `planilla.revisar`.
- La marca «requiere revisión» de una excepción se **calcula al leer** (aprobación nacional del mismo código posterior a
  la excepción y con vigencia traslapada); no se guarda, para no tocar filas aprobadas.
- **No siembra datos** (ni configuración, ni excepciones, ni custodias).

## 7. Conceptos versionados (`Inc28Conceptos`, contexto `PlanillasDbContext`)

Se aplica con el mismo comando del paso 2. Crea dos tablas **por institución** (RLS `aislamiento_institucion`, FK a
`public.institucion`, llave compuesta `(id, institucion_id)`, `GRANT SELECT, INSERT, UPDATE` sin DELETE):

- `planilla.concepto`: código (único por institución, repetible entre instituciones; mismo formato que los parámetros),
  nombre y naturaleza (`Pago`, `Rebajo`, `CargaPatronal`). Trigger `tr_concepto_identidad` →
  `planilla.proteger_concepto()` (función nueva): código, naturaleza, institución y autoría no cambian.
- `planilla.concepto_version`: los cuatro efectos (cotiza, grava renta, suma aguinaldo, suma salario escolar), salario
  global, tipo de cálculo (`MontoMensual`, `Porcentaje`, `CantidadPorValor`; `Formula` se habilita en el Inc 30),
  código de parámetro opcional, orden, norma y vigencia. FK **compuesta** `(concepto_id, institucion_id)` al concepto.
  Mismas reglas que los parámetros: dos personas, resolución, vigencia, norma no vacía, exclusión GiST
  `(institucion_id, concepto_id, daterange) WHERE estado='Aprobado'`, triggers `proteger_aprobado` y
  `proteger_parametro_rechazado` reutilizados, y una sola versión *Propuesta* por concepto (índice único parcial).
- Propone `planilla.configurar` (`POST /planillas/conceptos`, `POST /planillas/conceptos/{id}/versiones`); aprueba o
  rechaza otra persona con `planilla.revisar` (`POST /planillas/conceptos/versiones/{id}/aprobar|rechazar`). Al aprobar
  se cierra la vigencia de la versión aprobada abierta anterior.
- `GET /planillas/configuracion/pendientes` agrega el ítem `concepto` (sin versión aprobada o con una propuesta sin
  resolver).
- **No siembra datos** (ningún concepto ni versión).
