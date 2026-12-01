# Gente 360 — Incremento 7: Reportes y tablero RH (diseño)

**Fecha:** 2026-11-30
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan de implementación (`docs/superpowers/plans/2026-11-30-gente360-inc7-reportes.md`)

## 1. Intención y por qué

Dar a RH y gerencia una vista agregada del Core HR: un **tablero** con indicadores y
**reportes** exportables sobre todo lo ya construido (dotación, vacaciones, permisos,
incapacidades, atestados). Es un incremento de **analítica de solo lectura**: no agrega
dominio transaccional nuevo ni tablas; lee y agrega lo que los incrementos 1–6 ya registran.

## 2. Objetivos

- **Tablero RH** (reemplaza el "tablero mínimo" de Inc 1, hoy 3 conteos solo-frontend) con
  indicadores reales calculados **en el backend** con consultas agregadas.
- **Cálculo en vivo**: cada indicador se calcula al momento sobre las tablas existentes
  (sin ETL, sin snapshots, siempre fresco).
- **Alcance institución-completa**: quien tenga el permiso **`reportes.ver`** ve los agregados
  de **toda su institución** (la RLS aísla entre instituciones; no hay sub-acotado por
  población en esta versión).
- **Exportación CSV**: cada reporte de detalle se puede descargar como CSV (las filas que
  sustentan el indicador), para abrir en Excel.
- **Vacaciones: devengado vs consumido** incluido (corriendo el motor de devengo por persona,
  con consultas batch para que sea O(pocas consultas), no O(4·N)).

## 3. No-objetivos (explícitos)

- **Sin tablas nuevas.** Solo lectura; la única migración siembra el permiso `reportes.ver`.
- **Sin snapshots / series históricas.** Todo es "a la fecha" (corte = hoy). Las series
  temporales y el cacheo quedan como follow-up si el volumen lo exige.
- **Sin acotado por población** (jefatura viendo solo su unidad): v1 es institución-completa
  para `reportes.ver`. Acotar por población es follow-up.
- **Sin PDF.** La exportación es CSV; PDF membretado queda para después.
- **Sin librería de charts.** El tablero usa tarjetas numéricas + tablas simples (como el
  dashboard actual). Un gráfico vistoso puede venir luego.

## 4. Restricciones (heredadas del proyecto)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL; Angular 22 standalone + signals
  (zoneless, OnPush). Pruebas xUnit + Testcontainers / Vitest.
- **Multiinstitución:** toda consulta agregada filtra explícitamente `InstitucionId == inst`
  **además** de la RLS (el `InstitucionConnectionInterceptor` fija `app.institucion_id`); doble
  filtro, como el resto de los repos.
- **Autorización:** gate `IAutorizacion.Puede(actor, "reportes", "ver")` (bypass admin). No hay
  sub-acotado por población en v1 (ver §3).
- Migración EF solo-SQL para sembrar el permiso (precedente `20261128203430_SeguridadIntegridad`,
  100% seed); `permiso` es catálogo global.
- Encoding: en `.cs`/`.ts` nunca acentos literales (usar `\u00XX`); en `.md`/`.json`/SQL/CSV sí.
  Verificar sobre el **blob commiteado**.
- Enums serializan como string; DTOs exponen `.ToString()`.

## 5. Enfoques considerados

### 5.1 Dónde viven las consultas (elegido: `IReportesConsulta` en Infraestructura)
- **(A) Un `IReportesConsulta` (interfaz en Dominio, impl en Infraestructura)** con un método
  por reporte que devuelve un record-DTO agregado; los endpoints solo autorizan y serializan.
  **Elegido:** mantiene los agregados (GROUP BY/Sum) en la capa de datos, testeables con
  Testcontainers, y los endpoints finos. No hay dominio rico que modelar (es lectura).
- (B) Lógica de agregación en los endpoints — descartado: no testeable sin el host, mezcla
  capas.

### 5.2 Devengo institución-completa (elegido: batch + motor puro)
- **(A) Cargar en pocas consultas** todo lo necesario y correr el motor puro por persona en
  memoria: (1) personas activas de la institución; (2) todos los programas con tramos
  (`ProgramaVacacionesRepositorio.ListarAsync`, 1 consulta); (3) todos los `periodo_no_computable`
  de la institución (1 consulta, agrupados por persona en memoria); (4) reservado por persona
  (1 `GROUP BY` sobre `solicitud_vacaciones`); (5) consumido por persona/unidad (1 `GROUP BY`).
  Luego `CalculadoraAntiguedad` + `CalculadoraDevengo` **en memoria** por persona.
  **Elegido:** O(≈5 consultas) en vez de O(4·N). Costo acotado por el headcount (en memoria);
  aceptable para instituciones; cacheo/materialización = follow-up si crece.
- (B) Llamar `SaldoVacacionesServicio.CalcularAsync` en bucle (4 consultas × N personas) —
  descartado por costo.

### 5.3 CSV (elegido: text/csv servidor + descarga blob cliente)
- No existe exportación en el repo. **(A)** El endpoint de detalle devuelve `Results.Text(csv,
  "text/csv; charset=utf-8", "<archivo>.csv")` (o equivalente con `Content-Disposition`); un
  helper puro `CsvEscribir` arma el CSV (comillas/escapes correctos, BOM opcional para Excel).
  El frontend descarga con `HttpClient`/`fetch` `responseType:'blob'` + ancla (se extiende
  `ApiService` con un `descargar(url)`), que es trabajo nuevo. **Elegido** (único camino).

## 6. Indicadores y reportes (v1)

Recurso de autorización `"reportes"`, acción `"ver"`. Todos institución-completa.

### 6.1 Dotación (headcount)
- Resumen: conteo de personas por **Estado** (`Activo`/`Pasivo`/`Preingreso`); activos por
  **unidad**; activos por **condición** del nombramiento vigente
  (Propiedad/Interino/Confianza/PlazoFijo).
- Detalle CSV: personas activas con `nombre`, `unidad`, `estado`, `condición`,
  `fechaIngreso`, `antigüedad` (años/meses).

### 6.2 Vacaciones (devengado vs consumido) — **a la fecha de hoy**
- Resumen por **unidad** y total institución: Σ `devengado`, Σ `reservado`, Σ `disponible`,
  y Σ `consumido` del año (días hábiles de solicitudes **Aprobadas** cuyo inicio cae en el año
  en curso). Solo personas con programa asignado cuentan al devengado.
- Detalle CSV: por persona — programa, devengado, reservado, disponible, consumido.

### 6.3 Permisos (consumo del año)
- Resumen: por **tipo de permiso** — Σ cantidad y # solicitudes **Aprobadas** del año (en la
  unidad del tipo: días u horas); y # por **estado** (Solicitada/Aprobada/Rechazada/Cancelada).
- Detalle CSV: solicitudes del año (persona, tipo, fechas/horas, cantidad, estado).

### 6.4 Incapacidades (del año)
- Resumen: por **tipo** y **emisora** (CCSS/INS) — # incapacidades **Registradas** y Σ días.
- Detalle CSV: incapacidades del año (persona, tipo, emisora, fechas, días, boleta, estado).

### 6.5 Atestados (pendientes de verificación)
- Resumen: # atestados por **estado de verificación**
  (Pendiente/EnRevisión/RequiereSubsanación/Verificado/Rechazado), sumando los 5 tipos.
- Detalle CSV: atestados Pendiente+EnRevisión (persona, tipo de atestado, estado, creado).

## 7. API (endpoints)

Grupo `app.MapGroup("/reportes").RequireAuthorization()` con gate `reportes.ver` en cada
endpoint (helper como en PersonasEndpoints). Dos formas por reporte: **resumen** (JSON) y
**CSV** (detalle).

- `GET /reportes/dotacion` → resumen JSON · `GET /reportes/dotacion.csv` → CSV detalle.
- `GET /reportes/vacaciones` · `GET /reportes/vacaciones.csv`.
- `GET /reportes/permisos?anio=` · `GET /reportes/permisos.csv?anio=`.
- `GET /reportes/incapacidades?anio=` · `GET /reportes/incapacidades.csv?anio=`.
- `GET /reportes/atestados` · `GET /reportes/atestados.csv`.
- (Opcional) `GET /reportes/resumen` → un solo JSON con los KPIs de cabecera para el tablero,
  para una sola llamada al cargar.

`anio` default = año actual (vía `IReloj`). Los `.csv` devuelven `text/csv; charset=utf-8` con
`Content-Disposition: attachment; filename="<reporte>-<fecha>.csv"` y BOM UTF-8 (para que Excel
respete los acentos).

## 8. Frontend (Angular 22)

- `core/api/reportes.api.ts` + extensión de `ApiService` con `descargar(url, archivo)` (blob +
  ancla; maneja el Bearer como el resto).
- **Tablero RH** (`features/tablero/` o reemplazo de `features/dashboard`): reemplaza el
  tablero mínimo. Secciones con tarjetas numéricas (KPIs de cabecera: activos, solicitudes de
  vacaciones/permisos del año, incapacidades del año, atestados pendientes) y tablas por
  sección (dotación por unidad, vacaciones por unidad, permisos por tipo, incapacidades por
  tipo/emisora, atestados por estado), cada tabla con botón **Exportar CSV**. Signals, OnPush,
  `@if`/`@for`, nunca `[(ngModel)]`. Gateado por `permisoGuard('reportes.ver')`; ítem de menú
  "Tablero"/"Reportes".
- El dashboard de "Inicio" existente puede quedar como landing o enlazar al tablero; no se
  rompe (sus 3 conteos siguen).

## 9. Rulings y notas

1. **Alcance institución-completa** para `reportes.ver` (sin sub-acotado por población en v1).
   *Si el IFAM quiere que una jefatura vea solo su unidad, es follow-up (se aplica
   `AlcanceVisible` a cada agregado).*
2. **Devengo a la fecha de hoy** (corte = `IReloj.HoyCR()`), con el enfoque batch §5.2. El
   costo escala con el headcount (en memoria); aceptable para instituciones. *Cacheo/snapshot
   = follow-up.*
3. **"Consumido" = días de solicitudes Aprobadas** cuyo inicio cae en el año en curso
   (vacaciones: días hábiles; permisos: cantidad en la unidad del tipo). Consistente con el
   "reservado/consumo" de los módulos de origen.
4. **CSV con BOM UTF-8** y acentos reales (archivo de datos, no código). El helper `CsvEscribir`
   es puro y testeado (comillas, comas, saltos de línea).
5. **Sin tablas nuevas**; una migración solo-siembra `('reportes','ver')`.
6. El permiso se otorga a RH/gerencia; sin él, 403.

## 10. Despliegue

- **Una migración** `*_ReportesPermiso` (solo-SQL: siembra `('reportes','ver')` con
  `ON CONFLICT DO NOTHING`; `Down` limpia `rol_permiso` + `permiso`).
- Otorgar `reportes.ver` a los roles de RH/gerencia. Runbook `docs/despliegue-inc7.md`.
- Sin datos a sembrar (el tablero lee lo que ya exista).
