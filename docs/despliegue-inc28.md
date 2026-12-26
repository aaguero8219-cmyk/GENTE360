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
