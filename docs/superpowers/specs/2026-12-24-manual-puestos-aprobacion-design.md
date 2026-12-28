# Manual de Puestos (Etapa 1: Manual descriptivo + Aprobación) — Diseño

**Fecha:** 2026-12-24
**Autor:** Alberto Agüero Herrera (con Claude)
**Sistema:** Gente 360 · InnovaSoft.cr (Core HR) — repo `C:\PROYECTO\GENTE360`
**Fuente de requisitos:** RQ 08 v7 ("Mejoras en el módulo de Recursos Humanos IFAM"), sub-requerimientos 08-01, 08-02, 08-03, 08-04, 08-08, 08-09.

---

## 1. Intención y el porqué

IFAM necesita un **Manual de Puestos** administrable dentro de Gente 360: el documento institucional que describe, por **clase de puesto**, su propósito, responsabilidades, contexto, condiciones, competencias y requisitos. Hoy Gente 360 tiene la **clasificación** (clases, especialidades, categorías salariales — Inc 20) como registro estructural, pero no el **contenido descriptivo** del manual, ni su **versionado inmutable**, ni el **flujo de aprobación con firma** que un manual institucional exige.

Esta etapa construye esa columna vertebral. Es la base sobre la que después cuelgan (etapas posteriores) las competencias estructuradas para Evaluación del Desempeño, la estructura organizacional por puesto, la estructura salarial legal y los manuales específicos.

**Driver confirmado con el usuario:** el manual descriptivo con aprobación es la prioridad. **Unidad de versionado/aprobación confirmada: por clase de puesto** (cada descripción se redacta, aprueba y versiona por separado, con su propio historial).

## 2. Alcance

### Goals (esta etapa)
- **08-01** Parámetros del Manual de Puestos: configurar una **persona aprobadora** única (modal de colaborador), con fallback a su jefatura directa si está inactiva.
- **08-02** Extender el mantenimiento de **grados académicos** con el campo **Tipo de Categoría** (Profesional / No profesional). Es prerrequisito de 08-04.
- **08-03** Contenedor "Manual de Puestos" con pestañas y el check **"Nueva Versión"**. En esta etapa solo la pestaña **Estructura de la clase del puesto** es funcional; las otras tres pestañas (organizacional, salarial legal, específicos) se dibujan deshabilitadas/"próximamente".
- **08-04** Pestaña **Estructura de la clase del puesto**: el contenido descriptivo versionado por clase (la entidad nueva `DescripcionPuesto` — enfoque A).
- **08-08** **Historial inmutable** del manual: versión anterior inhabilitada + bitácora campo/valor-anterior/valor-nuevo; acción "Ver históricos"; reporte PDF descargable.
- **08-09** **Aprobación**: pantalla aprobar / rechazar / **devolver**, firma por usuario+clave (step-up) o firma digital (RUBRICA), estados, correos al remitente y al grupo de notificación.

### Non-goals (etapas posteriores, NO en esta)
- **08-05** Pestaña Estructura organizacional (puestos por clase, titular, historial de titulares). Reutiliza plazas + organigrama + nombramientos ya existentes; se ensambla como vista en la etapa 2.
- **08-06** Pestaña Estructura salarial legal.
- **08-07** Manual de puestos específicos (auto-generado por puesto).
- **08-10** Sincronizar el manual cuando una acción de personal genera vacante.
- **08-32** Modelo **estructurado** de competencias con niveles y su enlace a Evaluación del Desempeño. OJO: las **tablas** de Competencias Transversales y de Grupo Organizacional **sí** entran en 08-04 como listas ordenadas de texto (el RQ las pide así); lo que se difiere es convertirlas en un catálogo con proficiencia y cargarlas en la evaluación.

### Anti-goals (qué sería un fracaso aunque "funcione")
- Mezclar el contenido descriptivo del manual dentro de la entidad `ClasePuesto` (clasificación estructural) — rompe la separación y vuelve frágil el versionado. (Enfoque B, descartado.)
- Un histórico que se pueda editar o borrar. El RQ exige trazabilidad completa **sin** edición ni eliminación.
- Inventar una maquinaria de aprobación genérica nueva. Se replica el patrón por-feature que ya usa el sistema (ver §5).
- Fabricar datos de negocio (aprobadores, personas) en producción CRINNOVASOFT.

## 3. Restricciones (Global Constraints)

- **Stack:** .NET 10 Minimal API + EF Core 10 + Npgsql/PostgreSQL. Angular 22 standalone + signals. Tests backend xUnit + Testcontainers (`postgres:17-alpine`); frontend Vitest.
- **Multi-tenant por RLS nativa:** cada tabla nueva lleva `InstitucionId`, `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion` y `GRANT ... TO gente360_app`. El rol `gente360_app` **no** tiene BYPASSRLS. (Plantilla exacta en §9.)
- **Migraciones EF Core** (GENTE360 usa migraciones, no EnsureCreated). El SQL de RLS va dentro de la migración vía `migrationBuilder.Sql(...)`, igual que Inc 20 / Nombramientos.
- **Encoding:** en literales C# y en templates Angular (backticks `.ts`) NO tildes ni ñ directas → `\uXXXX`. HTML externo puede usar entidades. `.md`/`.json`/comentarios XML-doc pueden llevar tildes reales.
- **Angular 22:** `@if`/`@for` + signals. Nunca `[(ngModel)]`; usar `[ngModel]="x()" (ngModelChange)="x.set($event)"`. Alias `@core`, `@shared/*`, `@features/*`.
- **Firma/secretos:** RUBRICA se invoca por su cliente existente; ningún secreto en repo/BD/logs.
- **Bitácora:** toda mutación se registra con `IBitacoraServicio.Registrar(accion, entidad, id, anterior, ct)`.

## 4. Enfoques considerados

- **A — Entidad `DescripcionPuesto` versionada, ligada a `ClasePuesto` (ELEGIDO).** Tabla nueva con el contenido descriptivo + estado + número de versión; una sola versión **Vigente** por clase. La clase sigue siendo el registro estructural. Replica el patrón de versionado inmutable de `Nombramiento` (adaptado: índice único parcial en vez de rango de fechas, porque las versiones no son fechadas sino secuenciales). Encaja con el dominio existente.
- **B — Campos descriptivos dentro de `ClasePuesto` + bitácora.** Descartado: mezcla clasificación con contenido, el flujo de aprobación quedaría aprobando ediciones sobre una fila viva, y el histórico sería auditoría y no versiones de primera clase.
- **C — Documento/snapshot genérico (JSON) por clase.** Descartado: pierde consultabilidad (p.ej. "puestos que exigen colegiatura") y validación, y se aleja del estilo normalizado del dominio.

## 5. Reutilización (mapa de piezas existentes)

El hallazgo clave de la exploración: **no hay módulo genérico de aprobación**; cada feature (Vacaciones, Acciones de Personal, Permisos…) tiene su propia `Solicitud*` + enum de estado y se apoya en piezas compartidas. Replicamos ese patrón. Piezas que se reutilizan tal cual:

| Necesidad (RQ) | Pieza existente a reutilizar |
|---|---|
| Versionado "una sola vigente" | Patrón `Nombramiento` + restricción en migración. Entidad `backend/src/Gente360.Dominio/Expediente/Nombramiento.cs`; EXCLUDE en `Migraciones/20261128212811_Nombramientos.cs:127`. Adaptamos a índice único parcial. |
| Resolver jefatura/aprobador | `IResolutorCadenaAprobacion` (`Dominio/Organigrama/`) y repos de jefatura — para el fallback "aprobador inactivo → jefatura directa". |
| Firma por clave (step-up) | `IVerificadorStepUp.VerificarAsync(http, actor, inst, entidad, entidadId, ct)` (`Api/Seguridad/VerificadorStepUp.cs`). Cabeceras `X-StepUp-Metodo`/`X-StepUp-Codigo`. Config por institución `ParametrosStepUp`. |
| Firma digital | `IClienteRubrica` + `SolicitudFirma` (`Dominio/Firma/`), con `RubricaOpciones.Habilitado`. Mismo patrón que Acciones de Personal: generar PDF → crear paquete → `EnFirma` → cierre por callback. |
| Correos a remitente + grupo | Notificaciones **event-sourced** desde bitácora: `CatalogoTiposNotificacion` + `GeneradorEventos` + `ReglaDestino` (`Solicitante`, `RolConPermiso`, etc.). Envío uno-por-destinatario vía `ICanalEntrega`/`CanalCorreo`. |
| CRUD + validación + baja lógica | Patrón `ClasificacionEndpoints.cs`: `MapGroup`, `ContextoInstitucionPeticion`, `IBitacoraServicio`, `TryEnum<T>`, `CatalogosEndpoints.Guardar/Validar`. |
| Reporte PDF del histórico | QuestPDF, igual que `GeneradorResolucionAccionPdf` / `GeneradorExpedienteHistoricoPdf`. Interfaz nueva `IGeneradorHistorialManualPuestoPdf`. |
| Grados académicos (08-02) | `Dominio/Expediente/Atestados/GradoAcademico.cs` + `AtestadosEndpoints.cs`. Se extiende con `TipoCategoria`. |

**Lo que NO existe y hay que crear:** el estado/acción **"Devolver"** (hoy solo aprobar/rechazar/cancelar) — se agrega local a este feature, no global.

## 6. Modelo de datos

### 6.1 `DescripcionPuesto` (contenido descriptivo versionado — 08-04)
Una fila por **versión** de la descripción de una clase. Nunca se sobrescribe.

- `Id` (long, PK), `InstitucionId` (long), `ClasePuestoId` (long, FK → `clase_puesto`).
- `Version` (int, secuencial por clase dentro de institución).
- `Estado` (enum `EstadoDescripcionPuesto { Borrador, Pendiente, EnFirma, Aprobado, Rechazado, Devuelto, Vigente, Inhabilitada }`).
  - `Borrador`: en edición, aún sin enviar.
  - `Pendiente`: enviada a aprobación (check "Nueva Versión" marcado + guardado).
  - `EnFirma`: aprobada con firma digital RUBRICA; espera el cierre por callback (solo en la rama RUBRICA).
  - `Devuelto`: la revisión la regresó con observación; **vuelve a ser editable como `Borrador` en la misma fila/versión** (sin saltar el número de versión) y puede reenviarse.
  - `Rechazado`: **terminal**; la fila se conserva para auditoría pero no aparece en la lista de "versiones" del historial, y la versión `Vigente` actual **no se toca**. Un nuevo intento arranca una versión nueva.
  - `Aprobado`→`Vigente`: al aprobar, pasa a vigente y la versión vigente anterior pasa a `Inhabilitada` (esto ocurre **solo al aprobar**, no al enviar).
- Campos descriptivos (todos los de 08-04):
  - `CodigoClase` (texto/num, obligatorio), `Proposito` (texto, obl.), `ResultadosEsperados` (texto, obl.).
  - Responsabilidades: `ImpactoGestion` (obl.), `RelacionesTrabajo` (obl.), `ActivosEquipoMateriales` (obl.).
  - Contexto funcional: `IndependenciaFuncional` (obl.), `SupervisionEjercida` (opcional).
  - Condiciones de trabajo: `MedioAmbiente` (obl.), `ExigenciasFisicas` (opcional).
  - Requisitos: `CatalogoGradoAcademicoId` (FK al catálogo per-institución de 6.5, uno solo). (Experiencias/Capacitaciones/Legales/Otros son tablas hijas, ver 6.2.)
  - Información adicional: `PolizaFidelidad` (bool/check), `PersonalACargo` (se mantiene — texto/num según lo actual), `Categoria` (derivado **no editable** del `TipoCategoria` del grado académico seleccionado).
  - `Observacion` (texto, opcional).
- Auditoría: `CreadoPor`, `FechaCreacion`, `AprobadoPor`, `FechaAprobacion`.
- **Restricción "una sola vigente por clase":** índice único parcial
  `CREATE UNIQUE INDEX ux_descripcion_puesto_vigente ON descripcion_puesto (institucion_id, clase_puesto_id) WHERE estado = 'Vigente';`
  (Adapta el principio del EXCLUDE de nombramiento, pero por estado en vez de rango de fechas.)
- **Candado de concurrencia "una sola versión abierta por clase":** índice único parcial que impide dos borradores/pendientes simultáneos y por tanto dos cálculos de `Version = anterior+1` en paralelo:
  `CREATE UNIQUE INDEX ux_descripcion_puesto_abierta ON descripcion_puesto (institucion_id, clase_puesto_id) WHERE estado IN ('Borrador','Pendiente','Devuelto');`
  El `POST .../nueva-version` también valida que no haya ya una versión abierta antes de crear.

### 6.2 Tablas hijas de ítems (listas ordenadas — 08-04)
El RQ pide varias "tablas que permiten agregar más de uno, sin campos vacíos". Una sola tabla polimórfica por tipo, hija de `DescripcionPuesto`:
- `ItemDescripcionPuesto`: `Id`, `InstitucionId`, `DescripcionPuestoId` (FK, cascade), `Tipo` (enum `TipoItemDescripcion { CompetenciaTransversal, CompetenciaGrupo, Experiencia, Capacitacion, Legal, Otro }`), `Orden` (int), `Texto` (texto, no vacío).
- Validación: al menos uno por los tipos obligatorios; `Texto` no vacío; `Orden` preserva el orden de visualización (relevante porque Evaluación del Desempeño leerá las transversales en ese orden).

### 6.3 `HistorialManualPuesto` (08-08)
Cabecera + detalle inmutables, generados al aprobarse una "Nueva Versión".
- Cabecera `HistorialManualPuesto`: `Id`, `InstitucionId`, `ClasePuestoId`, `Numero` (secuencial por clase), `DescripcionPuestoId` (la versión que quedó vigente), `Fecha` (DateTimeOffset), `UsuarioId` (quien hizo el cambio).
- Detalle `CambioHistorialManualPuesto`: `Id`, `HistorialId` (FK), `Campo` (texto), `ValorAnterior` (texto/null), `ValorNuevo` (texto/null). **Solo** los campos modificados.
- Sin endpoints de UPDATE/DELETE. Append-only.

### 6.4 `ParametrosManualPuestos` (08-01)
- `Id`, `InstitucionId` (único por institución), `PersonaAprobadoraId` (FK → persona/colaborador, obligatorio).
- Resolución del aprobador efectivo: si la persona configurada está **inactiva**, se resuelve su **jefatura directa** vía organigrama (`IResolutorCadenaAprobacion`/repos de jefatura) y a ella van la aprobación y la notificación.

### 6.5 `CatalogoGradoAcademico` — catálogo nuevo per-institución (08-02)
Decisión del usuario (2026-12-25): el "mantenimiento de grados académicos" del RQ es un catálogo **editable por institución**, distinto del catálogo global de solo lectura `Catalogos.NivelAcademico` y del atestado por persona `GradoAcademico`.
- `CatalogoGradoAcademico { Id, InstitucionId, Nombre, TipoCategoria (enum `TipoCategoriaGrado { Profesional, NoProfesional }`), Activo }`; tabla `catalogo_grado_academico` con RLS; CRUD editable por RH.
- El campo `Categoria` (no editable) de `DescripcionPuesto` se deriva del `TipoCategoria` del `CatalogoGradoAcademico` seleccionado.
- Semilla inicial solo en QA demo; en prod CRINNOVASOFT lo gestiona RH (no fabricar).

## 7. Flujo

1. **Editar** la descripción de una clase (pestaña Estructura de la clase). Mientras no se marque "Nueva Versión", es `Borrador`.
2. **Marcar "Nueva Versión" + Guardar** (08-03/08-08): el sistema
   - crea la nueva `DescripcionPuesto` en estado `Pendiente` (Version = anterior+1), validando el candado de concurrencia (§6.1),
   - registra en bitácora la acción `manual_puesto_nueva_version` (dispara notificación al aprobador resuelto),
   - **no** crea aún el `HistorialManualPuesto` ni inhabilita la vigente: ambos ocurren al aprobar (ver abajo). El diff se guarda de forma consolidada cuando la versión se aprueba, recalculado contra la versión que reemplaza.
   - Resolución del **aprobador**: la persona configurada en Parámetros; si está **inactiva** **o** si es la **misma persona que redactó** la versión (separación de deberes), la aprobación y la notificación caen a su **jefatura directa** vía organigrama.
3. **Aprobación** (08-09), pantalla "Aprobación de Manual de Puestos" con columnas Consecutivo, Nombre del cargo, Acciones, Estado:
   - **Aprobar** → modal de firma con **dos opciones a elección del aprobador** (el RQ pide ambas): firma por **usuario+clave** (step-up, `IVerificadorStepUp`) y firma **digital** (RUBRICA). RUBRICA se ofrece solo si `RubricaOpciones.Habilitado` para la institución; si está deshabilitada, el modal solo muestra step-up.
     - Rama **step-up**: al pasar `VerificarAsync`, la aprobación es síncrona: estado `Aprobado`→`Vigente`, la vigente anterior pasa a `Inhabilitada`, se **consolida el `HistorialManualPuesto`** (cabecera + detalle con el diff recalculado), se aplican los campos, correo a remitente + grupo.
     - Rama **RUBRICA**: mismo patrón que Acciones de Personal — se genera el PDF del manual, se crea el paquete (`IClienteRubrica.CrearPaqueteAsync`), la versión pasa a `EnFirma` y el `aprobar` por clic devuelve `urlFirma` (409). El cierre autoritativo (→`Vigente` + consolidación del historial + correos) llega por el **callback** de RUBRICA (`RubricaCallbackEndpoints`/`ICierreFirma`). Esto agrega un estado intermedio `EnFirma` al enum.
     - Correo de aprobación: asunto `Aprobación de Manual de Puesto: [Nombre del cargo]`; cuerpo con fecha/hora/usuario.
   - **Rechazar** → modal con justificación obligatoria (máx. media página). Estado `Rechazado` (terminal; la Vigente no se toca); correo a remitente + grupo con la justificación.
   - **Devolver** → modal con justificación obligatoria. Estado `Devuelto` → la versión vuelve a `Borrador` editable; correo a remitente + grupo con la observación. (Acción/estado **nuevos** en el sistema.)
   - Estados visibles: `Pendiente`, `EnFirma`, `Aprobado`, `Rechazado`, `Devuelto`.
4. **Ver históricos** (08-08): tabla de versiones (Número, Modificado, Modificado por, Acción=descargar PDF, Filtro). Detalle por versión = solo campos modificados (Fecha, Usuario, Campo, Valor anterior, Valor nuevo). Sin edición ni borrado. Solo lista versiones que llegaron a `Vigente`/`Inhabilitada` (las `Rechazado` no figuran).

## 8. Backend — endpoints (patrón `ClasificacionEndpoints`)

Grupo `/manual-puestos` (registrado junto a los demás `MapGroup`):
- `GET /manual-puestos/clases/{claseId}/descripcion` — versión vigente (o borrador en curso) de una clase.
- `PUT /manual-puestos/clases/{claseId}/descripcion` — guardar borrador.
- `POST /manual-puestos/clases/{claseId}/descripcion/nueva-version` — marca "Nueva Versión": crea `Pendiente` + historial + bitácora.
- `GET /manual-puestos/clases/{claseId}/historial` — lista de versiones (08-08).
- `GET /manual-puestos/historial/{numero}` — detalle (campos modificados).
- `GET /manual-puestos/historial/{numero}/pdf` — reporte PDF (QuestPDF).
- `GET/POST/PUT /manual-puestos/aprobacion` — bandeja de pendientes (08-09).
- `POST /manual-puestos/aprobacion/{id}/aprobar` — exige step-up (`VerificarAsync(..., "manual_puesto", id, ...)`) **o** rama de firma digital RUBRICA.
- `POST /manual-puestos/aprobacion/{id}/rechazar` — body con justificación obligatoria.
- `POST /manual-puestos/aprobacion/{id}/devolver` — body con justificación obligatoria.
- `GET/PUT /manual-puestos/parametros` — aprobador (08-01).
- Extensión en Atestados: `GradoAcademico` gana `TipoCategoria` en su POST/PUT (08-02).

Reglas comunes: `ContextoInstitucionPeticion`, `IBitacoraServicio` en cada mutación, `TryEnum<T>` para enums por string, permisos (ver §11), transiciones de estado validadas (p.ej. aprobar solo desde `Pendiente`), separación de deberes (quien redacta no se auto-aprueba, salvo bypass admin).

## 9. RLS y migración

Nueva migración EF `Inc26ManualPuestos` que crea `descripcion_puesto`, `item_descripcion_puesto`, `historial_manual_puesto`, `cambio_historial_manual_puesto`, `parametros_manual_puestos`, añade `tipo_categoria` a `grado_academico`, y aplica la plantilla RLS exacta a cada tabla nueva:

```csharp
foreach (var tabla in new[] { "descripcion_puesto", "item_descripcion_puesto",
    "historial_manual_puesto", "cambio_historial_manual_puesto", "parametros_manual_puestos" })
{
    migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
    migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
    migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
}
```
Más el índice único parcial de §6.1. (`grado_academico` ya tiene su RLS; solo se agrega columna.)

## 10. Notificaciones (event-sourced — 3 pasos por tipo)

Tipos nuevos en `CatalogoTiposNotificacion._todos`, con sus `ReglaDestino`:
- `manual_puesto_nueva_version` → **nueva** `ReglaDestino.AprobadorManualPuestos` (ver abajo). Correo al aprobador resuelto.
- `manual_puesto_aprobado` → `Solicitante` + grupo.
- `manual_puesto_rechazado` → `Solicitante` + grupo, cuerpo con justificación.
- `manual_puesto_devuelto` → `Solicitante` + grupo, cuerpo con observación.

Mapear cada acción de bitácora → tipo en `GeneradorEventos.MapaAccionTipos`, y añadir plantilla (título/cuerpo/ruta deep-link) en el `switch` de `Plantilla(...)`.

**Decisiones resueltas (eran "a definir"; anotadas para revisión):**

1. **Enrutar al aprobador único (`AprobadorManualPuestos`):** se agrega una `ReglaDestino` nueva y su caso en `ResolutorDestinatarios`. Resuelve a la `PersonaAprobadoraId` de `ParametrosManualPuestos`; si esa persona está **inactiva** o **es el redactor** (`DescripcionPuesto.CreadoPor`), cae a su **jefatura directa** (organigrama). No se usa `AprobadorActual` (hoy resuelve `[]`). El **"grupo de notificación Aprobación Manual de Puestos"** es un conjunto posiblemente más amplio = `ReglaDestino.RolConPermiso("manual-puestos","aprobar")`, usado en aprobado/rechazado/devuelto junto con `Solicitante`.
2. **Justificación en el correo:** el modelo event-sourced arma el cuerpo en `Plantilla(...)`, que hoy es estática y **no** recibe el detalle de la bitácora. Se extiende la firma de `Plantilla(...)` (y el paso previo en `GeneradorEventos`) de forma **retrocompatible**: un parámetro de detalle **opcional** (el detalle de la entrada de bitácora, que guarda la justificación). Los tipos existentes ignoran el parámetro y conservan su salida exacta; solo los tipos nuevos `manual_puesto_rechazado`/`_devuelto` lo leen para renderizar la justificación. Así se evita regresión en vacaciones/acciones/permisos/HE. (Fallback si resultara inviable: canal de correo directo solo para estos tipos — marcado como riesgo, no bloqueante.)
3. **Resolver al remitente (`Solicitante`):** `ResolutorDestinatarios.SujetoAsync` no tiene caso para el manual. Se agrega uno que resuelve el redactor desde `DescripcionPuesto.CreadoPor`. `CreadoPor` se declara como **id de usuario**; para notificar se hace el lookup usuario→persona. (Consistente con la regla del motor "nunca el actor de la bitácora", porque al aprobar el actor es el aprobador, no el redactor.)

## 11. Seguridad / permisos

- Recurso nuevo `manual-puestos` con acciones `.ver`, `.gestionar`, `.aprobar`. (Admin de institución = bypass, como en el resto.)
- `/manual-puestos/parametros` (PUT) y la configuración: `.gestionar` (o admin).
- Aprobar/Rechazar/Devolver: `.aprobar` + ser el aprobador resuelto (o admin).
- Grants a roles reales = **configuración de negocio**: se siembran en QA demo, **no** en prod CRINNOVASOFT (no fabricar).

## 12. Frontend (Angular 22, signals)

- Feature `@features/manual-puestos`: contenedor con tabs (08-03). Solo "Estructura de la clase del puesto" activa; las otras deshabilitadas.
- Formulario de la clase (08-04) con subtítulos (Responsabilidades, Contexto funcional, Condiciones, Competencias, Requisitos, Información adicional), tablas editables para los ítems, selección de grado académico, `Categoria` de solo lectura derivada.
- Check "Nueva Versión" con tooltip "Se marca si genera una nueva versión."
- Acción "Ver históricos" (tabla + filtro + descargar PDF) y detalle de versión.
- Pantalla "Aprobación de Manual de Puestos": bandeja + modales de firma (clave/digital), rechazo y devolución (justificación obligatoria).
- Pantalla "Parámetros del Manual de Puestos": modal de selección de colaborador (ID, Nombre, Puesto, Unidad).

## 13. Lo que queda a criterio del constructor

- Tipos C# exactos de campos de texto largo (`string` + longitud) y si `CodigoClase` es numérico o texto (el RQ dice "numérico"; se valida como tal pero se persiste del modo que calce con `ClasePuesto.Codigo`).
- Forma exacta de serializar el diff en el historial (qué etiqueta de "Campo" se muestra por cada propiedad).
- Layout visual (el RQ dice "se espera la propuesta de diseño"): seguir la identidad Gente 360 / InnovaSoft.
- Tests: por tarea, siguiendo TDD; foco en RLS (aislamiento por institución), "una sola vigente", inmutabilidad del histórico, transiciones de estado, y separación de deberes.

## 14. Mapa RQ → cobertura

| RQ v7 | Cubierto en esta etapa | Dónde |
|---|---|---|
| 08-01 Parámetros (aprobador) | Sí | §6.4, §8 |
| 08-02 Tipo de categoría en grados | Sí | §6.5, §8 |
| 08-03 Estructura con pestañas + check | Sí (solo tab clase activa) | §7, §12 |
| 08-04 Pestaña Estructura de la clase | Sí | §6.1, §6.2, §12 |
| 08-08 Historial inmutable + PDF | Sí | §6.3, §8 |
| 08-09 Aprobación (aprobar/rechazar/devolver + firma) | Sí (agrega "Devolver") | §7, §8 |
| 08-05 Estructura organizacional | No (etapa 2) | — |
| 08-06 Estructura salarial legal | No (etapa 2) | — |
| 08-07 Manual de puestos específicos | No (etapa 2) | — |
| 08-10 Sync por acción de personal | No (etapa 2) | — |
| 08-32 Competencias en Evaluación | No (solo se capturan las tablas) | §2 |

## 15. Decisiones del builder-check (para revisión)

Tras la revisión del diseño se resolvieron estos puntos. Los dos primeros los decidió el usuario; el resto son decisiones de diseño anotadas para que se revisen.

**Decididas por el usuario:**
- **Firma digital RUBRICA: dentro de esta etapa.** La pantalla de aprobación ofrece step-up y RUBRICA (esta última solo si está habilitada). Agrega el estado `EnFirma` y el cierre por callback (§7).
- **Autoaprobación (único aprobador == redactor): cae a la jefatura directa.** Reutiliza el fallback de "aprobador inactivo" (§6.4, §7, §10).

**Resueltas por diseño (mi decisión):**
- **Momento del historial y ciclo de vida:** el `HistorialManualPuesto` se consolida **al aprobar**; `Devuelto` vuelve a `Borrador` editable (misma versión); `Rechazado` es terminal y no toca la Vigente (§6.1, §7).
- **Justificación en el correo:** extensión **retrocompatible** del motor de notificaciones (parámetro de detalle opcional), sin regresión para otros features (§10.2).
- **Enrutado al aprobador y al grupo:** nueva `ReglaDestino.AprobadorManualPuestos` + caso en el resolutor; el grupo = `RolConPermiso("manual-puestos","aprobar")` (§10.1).
- **Remitente:** nuevo caso en `SujetoAsync` resolviendo `CreadoPor` (id de usuario → persona) (§10.3).
- **Concurrencia:** índice único parcial que impide dos versiones abiertas por clase (§6.1).
