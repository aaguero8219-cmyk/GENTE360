# Despliegue — Incremento 10: Vista de jefatura / Mi equipo

**Rama:** `feat/gente360-inc10-vista-jefatura` · **Base:** `main`
**Alcance:** tablero de **solo lectura** para una jefatura sobre **su equipo** (su unidad + descendientes,
por el motor de población existente): roster, indicadores, próximos vencimientos, bandeja consolidada de
aprobaciones, y drill al expediente de cada persona en solo lectura.

## 1. Qué incluye

- **Backend** — grupo `/equipo/*` (auth + `personas.ver`; cada endpoint resuelve la población del propio
  actor y acota todo por ella; sin población → **403**; admin → total):
  - `GET /equipo/roster` (reusa el buscador de personas acotado a la población).
  - `GET /equipo/resumen` (dotación + vacaciones del equipo, vía un `IEquipoConsulta` nuevo acotado por
    población; **no** toca los reportes institucionales de Inc 7).
  - `GET /equipo/vencimientos?dias=30` (nombramientos a plazo fijo + incapacidades que terminan, acotados).
  - `GET /equipo/pendientes` (**bandeja consolidada**: fusiona lectura de las 3 bandejas —vacaciones,
    permisos, acciones de personal— cada una con su propio contexto de aprobador).
- **Frontend** — `core/api/equipo.api.ts`; pantalla **"Mi equipo"** (`features/equipo/mi-equipo`, ruta
  `/mi-equipo`): tarjetas KPI + roster (con enlace al Expediente 360 read-only `/personas/:id`) +
  vencimientos; bandeja consolidada en `/mi-equipo/pendientes` (aprobar/rechazar **delegan** al flujo de
  cada tipo). Ambas rutas gated `personas.ver`; ítem de menú **"Mi equipo"** en el grupo Trabajo.

## 2. Base de datos
- **SIN migración, sin tablas, sin permisos nuevos.** Todo se construye sobre entidades y permisos
  existentes. Nada que aplicar ni sembrar.

## 3. Prerrequisito operativo
- Una **jefatura** = un usuario con el permiso **`personas.ver`** y un **nombramiento vigente** en una
  unidad (así el motor de población le da su unidad + descendientes). Es el caso del rol jefatura demo.
  Sin nombramiento vigente (o sin `personas.ver`), `/equipo/*` responde 403 y la pantalla muestra el
  aviso "no tienes un equipo asignado".

## 4. Reinicio
- Reconstruir/reiniciar la API; desplegar el frontend (`ng build` de producción, sin errores de CSS por
  componente).

## 5. Verificación
- Entrar como **jefatura** → **Mi equipo**: ver el roster de su unidad + descendientes (no otras unidades),
  los indicadores (dotación + saldos de vacaciones del equipo), los próximos vencimientos, y la bandeja
  consolidada con sus pendientes de los 3 tipos; aprobar/rechazar desde ahí.
- Drill: abrir el expediente de un miembro (solo lectura).
- Como **admin** de institución → ve toda la institución como "equipo".
- Un usuario **sin** nombramiento/`personas.ver` → 403 (aviso en la UI).

## 6. Rulings a confirmar con IFAM
1. "Mi equipo" = unidad del nombramiento vigente + descendientes (admin → total). No usa
   `Unidad.JefaturaPersonaId` en v1 (follow-up).
2. La **bandeja consolidada no unifica la autoridad**: muestra juntas las 3 bandejas, cada una con su
   propia elegibilidad; aprobar/rechazar delega al flujo del tipo. Un aprobador designado de
   vacaciones/permisos que **no** tenga `personas.ver` no verá el consolidado (pero sí sus bandejas por
   tipo).
3. Indicadores acotados por población en un módulo nuevo (no se tocan los reportes de Inc 7).
4. Vencimientos: default 30 días; plazo fijo + incapacidades. Ampliable (atestados por vencer, etc.) como
   follow-up.

## 7. Rollback
- Todo es aditivo (endpoints de lectura + UI, sin migración). Para ocultar el módulo: retirar las rutas
  `/mi-equipo` y `/mi-equipo/pendientes` y el ítem de menú; los endpoints `/equipo/*` quedan inertes.
