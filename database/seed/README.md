# Semilla de Gente 360

La semilla es **idempotente** y vive en código: `Gente360.Infraestructura.Semilla.Sembrador`
(catálogos globales base, institución IFAM demo con código `ifam`, rol y usuario admin de plataforma,
rol y usuario admin de la institución demo). Los catálogos globales también los siembra la migración `Catalogos`.

## Ejecutar

Con la cadena de conexión de **administrador** (no la del rol `gente360_app`), por user-secrets o variable de entorno:

```
dotnet run --project backend/src/Gente360.Api -- --sembrar
# requiere ConnectionStrings__Gente360Admin
```

## Credenciales (solo DEV)

Las contraseñas se generan al azar **solo cuando el usuario se crea** (se hashean con BCrypt) y se escriben en
`database/seed/credenciales-dev.local.txt` (ignorado por git; ruta configurable con `Semilla:RutaCredenciales`).
Volver a sembrar no reescribe ni cambia credenciales existentes. No usar estos usuarios en QA ni producción.
