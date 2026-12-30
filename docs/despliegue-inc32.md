# Despliegue del Inc 32: escala salarial

La escala salarial (categorías y líneas con vigencia) la arma el personal de planilla, otra persona la aprueba con reautenticación y,
llegada su fecha de aplicación, un paso diario del worker la copia al catálogo de categorías. Todavía no calcula ni paga.
Base: `docs/despliegue-inc28.md` y `docs/despliegue-inc33-2.md`.

## 1. Antes de desplegar

- Respaldar la base de datos de cada ambiente con `pg_dump`:
  `docker exec gente360-pg-{qa,prod} pg_dump -U postgres -d gente360 -Fc > respaldo-pre-inc32.dump`.

## 2. Migraciones

Aplicar en este orden:

1. `Gente360DbContext`: `20261230025735_Inc32CategoriaProfesional` (columna `categoria_salarial.profesional`).
2. `PlanillasDbContext`: `20261230031600_Inc32EscalaSalarial` (tablas `planilla.escala_salarial` y `planilla.escala_salarial_linea`, con sus triggers).

Cómo se aplican: compilar primero (con `--no-build` sale el binario viejo) y generar un script idempotente por contexto, con
proyecto y arranque `backend/src/Gente360.Infraestructura`, canalizado a cada contenedor:

```
dotnet build backend
dotnet ef migrations script --idempotent --context Gente360DbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura | docker exec -i gente360-pg-qa psql -U postgres -d gente360 -v ON_ERROR_STOP=1
dotnet ef migrations script --idempotent --context PlanillasDbContext --project backend/src/Gente360.Infraestructura --startup-project backend/src/Gente360.Infraestructura | docker exec -i gente360-pg-qa psql -U postgres -d gente360 -v ON_ERROR_STOP=1
```

Repetir con `gente360-pg-prod` (QA primero, producción después de verificar). El contexto principal va antes que el de planillas.

## 3. Comprobaciones posteriores

- `planilla.escala_salarial` y `planilla.escala_salarial_linea`: RLS habilitado y política `aislamiento_institucion` presente.
- `gente360_app` tiene SELECT, INSERT y UPDATE sobre ambas tablas, y no tiene DELETE.
- Triggers `tr_*` de las dos tablas presentes (`\dS+` o `pg_trigger`).
- Columna `categoria_salarial.profesional` presente.
- Paridad QA-prod: mismas migraciones aplicadas en ambos.

## 4. Permisos y notificaciones

Sin permisos nuevos: armar la escala exige `planilla.configurar`; aprobarla, `planilla.revisar` con step-up (reautenticación).
Tipo de notificación nuevo: `planilla_escala_por_aprobar` (aviso a quienes tienen `planilla.revisar`, sin notificar a quien la envió).

## 5. Puesta en marcha

1. Antes de la primera escala, marcar las categorías que son profesionales (`profesional`), porque determinan los aumentos.
2. **Producción:** nosotros NO armamos ni aprobamos ninguna escala; la arma y aprueba el personal real de planilla.
3. **QA:** se puede armar la escala inicial de demostración.
4. Mientras no haya una escala aprobada nada cambia: los montos del catálogo siguen editables, `IEscalaSalarial` devuelve nulo y el
   reporte de datos faltantes sigue indicando `escala_sin_monto`.
5. Una vez aprobada, el paso diario del worker copia la escala al catálogo en su `fecha_aplicacion`; desde entonces el catálogo queda gobernado por la escala.

## 6. Reversión

Revertir en orden inverso: `Inc32EscalaSalarial` (planillas) y luego `Inc32CategoriaProfesional` (principal), con el
`database update` de `docs/despliegue-inc28.md` hacia la migración previa. `Down` elimina las tablas de escala con sus datos y la columna `profesional`.
