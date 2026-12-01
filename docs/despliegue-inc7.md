# Despliegue — Incremento 7: Reportes y tablero RH

**Rama:** `feat/gente360-inc7-reportes` · **Base:** `main`
**Alcance:** módulo de analítica de **solo lectura** (tablero RH + reportes exportables CSV).
No agrega tablas ni dominio transaccional nuevo; lee y agrega lo que los incrementos 1–6 ya registran.

## 1. Qué incluye

- **Backend**
  - `Gente360.Dominio/Reportes/`: DTOs de resumen/detalle, `IReportesConsulta`, `CsvEscribir` (helper puro RFC 4180 + BOM).
  - `Gente360.Infraestructura/Reportes/ReportesConsulta.cs`: agregados en vivo (dotación, vacaciones
    devengado-vs-consumido, permisos, incapacidades, atestados) con doble filtro `InstitucionId` + RLS.
  - Endpoints `GET /reportes/{dotacion,vacaciones,permisos,incapacidades,atestados}` (resumen JSON) y
    sus variantes `.csv` (detalle), todos gateados por el permiso **`reportes.ver`**.
  - Migración **`20261201120000_ReportesPermiso`** (solo-SQL): siembra el permiso `('reportes','ver')`.
- **Frontend**
  - `core/api/reportes.api.ts` + `ApiService.descargar(ruta, archivo)` (descarga por blob).
  - Pantalla **Tablero** (`features/tablero/`) en la ruta `/reportes`, gateada por `permisoGuard('reportes.ver')`;
    tarjetas KPI + tablas por sección, cada una con botón **Exportar CSV**.
  - El ítem de menú "Reportes" (antes `pronto`) ahora enlaza al tablero y exige `reportes.ver`.

## 2. Base de datos (por ambiente: dev, QA, prod)

> La migración es **idempotente** (`INSERT ... ON CONFLICT (recurso, accion) DO NOTHING`).

1. Aplicar las migraciones pendientes del contexto (incluye `20261201120000_ReportesPermiso`):

   ```
   dotnet ef database update --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Api
   ```

   (o el mecanismo de migración del pipeline del ambiente). Esto inserta la fila
   `permiso(recurso='reportes', accion='ver')`.

2. **Otorgar el permiso** a los roles que deben ver reportes (RH / gerencia). El permiso existe pero
   nadie lo tiene hasta asignarlo. Por rol (ejemplo, ajustar `rol_id`):

   ```sql
   INSERT INTO rol_permiso (rol_id, permiso_id)
   SELECT r.id, p.id
   FROM rol r
   CROSS JOIN permiso p
   WHERE p.recurso = 'reportes' AND p.accion = 'ver'
     AND r.nombre IN ('Recursos Humanos', 'Gerencia')   -- ajustar a los roles reales del ambiente
   ON CONFLICT DO NOTHING;
   ```

   > El administrador de institución/plataforma ya puede entrar sin esta asignación (bypass admin en
   > `IAutorizacion`). La asignación es para roles no-admin.

3. **No hay datos que sembrar**: el tablero lee lo que ya exista en el ambiente.

## 3. Reinicio

- Reconstruir y reiniciar la API (detener el proceso que bloquee el `bin` antes de compilar).
- Desplegar el frontend (`ng build` de producción; sin errores de CSS por componente).

## 4. Verificación

- `GET /reportes/dotacion` con un usuario **con** `reportes.ver` → `200` + JSON de conteos.
- El mismo endpoint con un usuario **sin** el permiso → `403`.
- `GET /reportes/dotacion.csv` → `200`, `Content-Type: text/csv; charset=utf-8`, el cuerpo empieza con
  el BOM UTF-8 y trae encabezados + filas de **su** institución (nunca de otra).
- En la UI: entrar a **Reportes** (menú Gestión Humana), ver los KPIs y tablas, y descargar un CSV.

## 5. Rollback

- `dotnet ef database update <migración anterior>` revierte `20261201120000_ReportesPermiso`
  (su `Down` borra primero las filas de `rol_permiso` del permiso y luego el permiso).
- El frontend y los endpoints son aditivos; retirar la ruta/menú si se requiere ocultar el módulo.

## 6. Notas

- **Alcance institución-completa**: quien tenga `reportes.ver` ve los agregados de **toda su institución**
  (la RLS aísla entre instituciones; no hay sub-acotado por población en esta versión).
- **A la fecha de hoy**: el devengo de vacaciones se calcula con corte = hoy; no hay series históricas.
- **Sin PDF ni gráficos** en v1 (tarjetas + tablas + CSV). Son follow-ups.
