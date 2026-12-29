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
llegó a aplicar el id viejo (por ejemplo, bases locales de desarrollo), renombrar la fila en la tabla de historial del
contexto principal (`public."__EFMigrationsHistory"`, la predeterminada de EF: `Gente360DbContext` no la redefine) al id
nuevo en lugar de reaplicarla:

```sql
UPDATE "__EFMigrationsHistory" SET "MigrationId"='20261226184848_Inc28AccesosReservados' WHERE "MigrationId"='20261226072740_Inc28AccesosReservados';
```

La alternativa es recrear el contenedor o la base local y aplicar todas las migraciones desde cero.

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

**Advertencia benigna en la primera corrida del paso 2.** Al ejecutar por primera vez `--context PlanillasDbContext`,
EF registra `Failed executing DbCommand` con el error 42P01 sobre `planilla.__ef_migrations_planillas`. No es una falla:
la tabla de historial todavía no existe, EF la crea y la corrida continúa hasta el mensaje `Done.`. Solo debe
investigarse si la ejecución termina sin `Done.` o con código de salida distinto de cero.

Precondición: el rol que corre migraciones puede `CREATE EXTENSION btree_gist` (ya usado por nombramientos) y
`CREATE SCHEMA`. La migración `Inc28EsquemaPlanilla` es idempotente salvo la función, que se crea una sola vez
(el historial evita reaplicarla). El `Down` elimina la función pero **no** el esquema, porque allí vive el historial: tras revertir quedan también la
tabla de historial vacía y el `GRANT USAGE` a `gente360_app` (ver la sección de reversión).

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
  global, tipo de cálculo (`MontoMensual`, `Porcentaje`, `CantidadPorValor`; `Formula` se habilita con el motor de cálculo),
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

## 8. Activación del módulo por institución

Las migraciones dejan el módulo **cerrado por defecto**: ninguna institución entra a planillas hasta completar,
en este orden, los pasos siguientes. Ninguno se siembra ni se automatiza.

1. **Activación por la administración de plataforma.** `PUT /plataforma/instituciones/{id}/modulos/planillas` con
   `{ "activo": true, "custodios": ["persona.uno@institucion.go.cr", "persona.dos@institucion.go.cr"] }`
   (los **correos** de las dos personas, no sus identificadores). Se exigen exactamente **dos custodios aptos**: usuarios
   activos de esa institución, sin rol de administrador, sin el permiso `roles.editar` y sin `usuarios.editar`, y que ya hayan
   cambiado su clave temporal (quien aún usa la clave asignada por la administración no es apto). Si alguno no cumple,
   el servicio responde 422 con `{ "correo", "motivo" }` del que falló. Solo una cuenta de plataforma puede invocarlo (la administración de la
   institución recibe 403). Por tanto, antes de activar la institución debe contar con dos usuarios que cumplan esa aptitud.
2. **Asignación de permisos `planilla.*` por la administración de la institución**, en los roles (`planilla.ver`,
   `planilla.configurar`, `planilla.revisar`, `planilla.calcular`). Por sí sola esta asignación **no concede acceso**: ni el
   administrador de la institución ni la plataforma entran sin confirmación.
3. **Confirmación de cada acceso por un custodio**, con *step-up* (recurso `acceso_reservado`): el custodio consulta
   `GET /accesos-reservados/planilla` y confirma cada par usuario/acción con `POST …/confirmar` y los encabezados
   `X-StepUp-Metodo` (por ejemplo, `clave`) y `X-StepUp-Codigo`. El cuerpo lleva `"verificado": true`: el custodio declara que
   verificó con la persona que ella misma cambió su clave e ingresó (queda en bitácora). **Un custodio no confirma su propio acceso.** Ser
   custodio tampoco otorga acceso a planillas.
4. **Restablecimiento de contraseña.** Cuando se restablece la clave de un usuario (`POST /usuarios/{id}/reset-clave`), sus
   accesos quedan **suspendidos** y un custodio debe confirmarlos de nuevo. Mientras una cuenta use una clave temporal
   (recién creada o restablecida), el servidor le niega todo acceso a planillas y **no permite confirmarla**
   (409). Cambiar la clave no devuelve el acceso: primero la persona cambia su clave e ingresa; después, un custodio
   confirma.
5. **Desactivar y reactivar** el módulo cierra el acceso (el servicio responde 403) sin borrar datos; al reactivar con las
   mismas custodias, los accesos ya confirmados siguen vigentes.

### Parámetros nacionales: prerrequisito operativo pendiente

La aprobación de un parámetro nacional exige **dos cuentas de plataforma distintas** (quien propone no aprueba). Una
cuenta de plataforma crea otra con `POST /plataforma/usuarios` (`{ "correo", "nombre" }`), con estas garantías:

- Exige *step-up* de quien crea (`X-StepUp-Metodo`: `clave` o `totp`, y `X-StepUp-Codigo`).
- La clave temporal **nunca** se devuelve a quien crea: se envía solo al correo de la cuenta nueva y obliga a
  cambiarla en el primer ingreso. Sin la sección `Correo` configurada (Host y remitente) responde **503** y no crea
  nada; si el correo no sale, responde **502** y la cuenta no queda creada.
- El alta queda en bitácora (`usuario_plataforma_creado`, con el correo destino) y se avisa por correo, sin clave, a
  todas las demás cuentas de plataforma activas.

**Riesgo residual:** quien crea elige el correo destino. Si escribe un correo propio, recibe la clave y controla las dos
cuentas, y la doble aprobación queda en una sola persona. Con una sola cuenta previa, el aviso le llega solo a quien
crea. Quién recibe la segunda cuenta y cómo se verifica que el correo pertenece a otra persona es una **decisión
operativa de la institución**; no se debe sembrar la cuenta.

### Producción

En producción **no se siembran** custodios, roles, permisos asignados ni aprobaciones. Son decisiones de negocio de cada
institución y se registran con las personas y aprobadores reales mediante los pasos anteriores.

## 9. Reversión (rollback)

Ejecutar en este orden (el contexto de planillas primero, porque el principal elimina los permisos `planilla.*`):

1. Detener el backend.
2. Contexto de planillas, a cero:
   ```
   dotnet ef database update 0 --context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --connection "<cadena admin>"
   ```
3. Contexto principal, hasta la última migración del Inc 27:
   ```
   dotnet ef database update 20261226083626_Inc27Recurso --context Gente360DbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura --connection "<cadena admin>"
   ```

**Qué queda tras la reversión:**

- El esquema `planilla`, con su tabla de historial `planilla.__ef_migrations_planillas` **vacía** y el `GRANT USAGE` a
  `gente360_app`. Las cinco tablas y las funciones se eliminan.
- `"planillas"` sigue en la lista de módulos (`institucion.modulos`) de las instituciones que lo tenían activo.
- Al volver a aplicar las migraciones, el módulo aparece **activo pero sin custodios**, de modo que **nadie puede entrar**
  hasta que plataforma designe nuevamente las custodias (sección 8) y estas confirmen los accesos.

**Qué se pierde (la reversión es destructiva):** todos los datos de las tablas de `planilla` (parámetros, configuración,
conceptos y versiones), las tablas `acceso_reservado` y `custodio_acceso` con sus confirmaciones y custodias, y las
asignaciones `planilla.*` en los roles. La bitácora conserva el historial de los eventos. Antes de revertir en un ambiente
con datos reales, respaldar la base.
