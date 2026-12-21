# Inc 23 — Formación + respaldos — Diseño

**Fecha:** 2026-12-20
**Programa:** Expediente 360 (ver `docs/estudios/2026-12-19-expediente-360-programa-roadmap.md`, sección Inc 23).
**Rama:** `feat/inc23-formacion-respaldos` (worktree, base `main`=83c132a con Inc 22 ya mergeado).

## Intención y porqué
El usuario pidió (2026-12-19): "subir a la plataforma el documento de respaldo de todo título/curso reconocido y de cualquier elemento del expediente que lo requiera", y que el reporte histórico incluya "cursos reconocidos (año de reconocimiento + período de vencimiento)". Hoy los atestados de formación no tienen fecha de reconocimiento ni (salvo `Certificacion`) fecha de vencimiento, y un `Documento` solo se liga a persona+tipo, no a la fila específica del curso que respalda. Inc 23 cierra esos huecos y agrega el aviso de vencimiento, reutilizando la infraestructura existente.

## Alcance (goals)
1. **Fechas de reconocimiento/vencimiento en cursos reconocidos.** Agregar `FechaReconocimiento` (cuándo la institución reconoció/equiparó el título o curso) a `GradoAcademico` y `Capacitacion`, y `FechaVencimiento` a `Capacitacion` (los grados académicos no vencen; `Certificacion` ya tiene `FechaVencimiento`). Todas nullable/opcionales.
2. **Amarre polimórfico de `Documento` a una fila específica.** Agregar `EntidadTipo`/`EntidadId` nullable a `Documento` (patrón `SolicitudFirma`/`Notificacion`), para colgar el respaldo de un atestado (o, sin cambios de esquema, de un nombramiento u otra fila). Subir el respaldo desde cada fila y listar los respaldos de esa fila.
3. **Aviso de vencimiento** de capacitaciones (patrón `venc_certificacion`): bloque nuevo en `GeneradorVencimientos` + tipo `venc_capacitacion` en el catálogo + plantilla. El worker y el pase diario ya existen; solo se extienden.
4. **Frontend:** campos de fecha en el formulario de atestados (capacitaciones y grados), acción "adjuntar respaldo" desde cada fila con el uploader existente, y mostrar los respaldos y el vencimiento.

## No-goals / anti-goals
- NO rehacer atestados, Documentos, el almacén de objetos, el worker de notificaciones ni QuestPDF/reportes: todo existe y se reusa.
- NO el reporte histórico XLS/PDF (eso es Inc 24).
- NO FK compuesta de `Documento` a cada tabla de atestado: el amarre es polimórfico suelto (string+long), igual que `SolicitudAccionPersonal.ResolucionDocumentoId` evita el acoplamiento de clave compuesta con RLS. Integridad referencial del amarre = responsabilidad de la app, no del esquema.
- NO tocar `Idioma.FechaVencimientoColegiatura` ni su alerta (fuera de "curso reconocido"; se puede sumar después con el mismo patrón).
- NO migrar datos existentes: las columnas nuevas nacen nullable y vacías.

## Restricciones (del proyecto)
- EF Core con **migraciones** (no EnsureCreated). Columnas nuevas = `migrationBuilder.AddColumn<DateOnly>(type:"date", nullable:true)`; regenerar el snapshot. La tabla `documento` ya tiene RLS: agregarle columnas no requiere re-crear la política.
- Multi-tenant RLS por `institucion_id` (rol `gente360_app`, `app.institucion_id`).
- C#: strings con `\uXXXX` (sin tildes literales). Angular 22 signals/OnPush, `@if`/`@for`, sin `[(ngModel)]`.
- Backend tests: xUnit + Testcontainers (Postgres). Una sola suite Testcontainers a la vez.
- Commits terminan con `Co-Authored-By: Claude Opus 4.8 <noreply@anthropic.com>`.

## Enfoques considerados
- **(A) Amarre del Documento con FK compuesta por tipo de atestado.** Rechazado: EF + RLS con clave compuesta `(institucion_id, id)` acopla mal (el propio código lo evita en `SolicitudAccionPersonal`), y no sirve para ligar a tipos heterogéneos (nombramiento, etc.).
- **(B, elegido) Amarre polimórfico suelto `EntidadTipo`/`EntidadId` nullable**, patrón ya usado por `SolicitudFirma`/`Notificacion`/`Bitacora`. Genérico (sirve para atestados y nombramientos sin cambiar esquema), barato, consistente con el código.
- **(C) Tabla puente `documento_atestado`.** Rechazado: más esquema y joins para lo mismo que (B); no hay necesidad de M:N explícita (un documento respalda una fila; una fila puede tener varios documentos, que (B) ya soporta vía múltiples filas de `documento`).

## Decisiones (rulings)
- **R-23-1:** `FechaReconocimiento DateOnly?` se agrega a `GradoAcademico` **y** `Capacitacion`; `FechaVencimiento DateOnly?` solo a `Capacitacion`. Grados no vencen; `Certificacion` ya tiene vencimiento. *Costo si mal:* una columna de más sin uso; reversible.
- **R-23-2:** El amarre polimórfico de `Documento` es `EntidadTipo string?` (HasMaxLength 60, igual que `Notificacion`) + `EntidadId long?`, ambos nullable; índice `(institucion_id, entidad_tipo, entidad_id)`. *Costo si mal:* índice/campos sin uso; reversible.
- **R-23-3:** `EntidadTipo` usa el **tipo plural de la ruta de atestados** (`grados|certificaciones|capacitaciones|experiencias|idiomas`) para alinear con el vocabulario que ya maneja el frontend y `IAtestadoRepositorio.ObtenerAsync`. Para otras entidades futuras (p.ej. `nombramientos`) se usa su nombre de recurso. *Costo si mal:* renombrar un string de convención; reversible (dato nuevo, sin histórico).
- **R-23-4:** La subida de respaldo reutiliza el endpoint multipart existente `POST /personas/{id}/documentos` con dos campos de formulario opcionales nuevos (`entidadTipo`, `entidadId`); si vienen, se validan como par (ambos o ninguno) y se persisten. El listado por fila reutiliza `GET /personas/{id}/documentos` con query opcional `?entidadTipo=&entidadId=`. *Costo si mal:* un endpoint nuevo evitado; si molesta, se separa luego.
- **R-23-5:** El aviso de vencimiento de capacitaciones replica exactamente `venc_certificacion` (umbrales 7/15/30, dedup `venc:capacitacion:{id}:{umbral}:{uid}`, destinos `[Persona, Rh]`, SoloCorreo). *Costo si mal:* un tipo de notificación mal calibrado; parametrizable después.
- **R-23-6 (proceso):** El HARD-GATE de brainstorming (aprobación del doc de diseño antes de construir) se da por cumplido por el roadmap ya aprobado del programa y la orden explícita del usuario de "desarrollar sin detenerse" (ver [[autonomia-cambios]]); procedo a plan + SDD sin pausa. *Costo si mal:* retrabajo del incremento, visible y reversible por rama/PR.

## Lo que decide el implementador
- Nombres exactos de columnas snake_case (seguir `fecha_emision`/`fecha_vencimiento` de `certificacion` → `fecha_reconocimiento`, `fecha_vencimiento`).
- Mensajes de validación (en `\uXXXX`), texto de las plantillas de notificación y etiquetas del formulario.
- Detalle de la UI de "respaldos por fila" (lista + botón), siguiendo el estilo de `documentos-ingreso.ts`.
