# Gente 360 — Incremento 8: Autoservicio del funcionario (Mi expediente) — diseño

**Fecha:** 2026-12-01
**Autor:** Alberto Agüero Herrera (con Claude)
**Estado:** propuesta para aprobación
**Precede a:** el plan de implementación (`docs/superpowers/plans/2026-12-01-gente360-inc8-autoservicio.md`)

## 1. Intención y por qué

Darle al **funcionario** acceso de autoservicio a **su propio** expediente: ver sus datos, su
nombramiento y antigüedad, sus atestados (con el estado de verificación), sus documentos; **registrar
sus propios atestados** (que entran a la cola de verificación de RH); **actualizar sus datos de
contacto**; y **descargar sus documentos**. Todo unificado en un portal **"Lo mío"**.

Lo transaccional de autoservicio ya existe (desde Inc 4/5/6): `/me/vacaciones`, `/me/permisos`
(ver saldo + solicitar + cancelar) y `/me/incapacidades` (solo lectura). El hueco es que el
funcionario **no puede ver su propio expediente** (hoy solo RH lo ve, vía rutas gated por población).
Este incremento llena ese hueco y agrupa todo el autoservicio.

## 2. Objetivos

- **Mi expediente (lectura):** datos personales, nombramiento vigente + historial, antigüedad,
  atestados (con estado de verificación), documentos — **de la propia persona del usuario**.
- **Registrar atestados propios:** el funcionario da de alta sus atestados (los 5 tipos); nacen
  **Pendiente** con `CreadoPor` = su usuario, y entran a la **bandeja de verificación de RH** (Inc 3).
  Puede **editar y reenviar** los suyos que RH marque **RequiereSubsanación**.
- **Actualizar datos de contacto:** el funcionario edita **Correo, Teléfono, Dirección** (solo esos).
- **Ver y descargar sus documentos.**
- **Portal unificado "Lo mío":** un landing que agrupa Mi expediente + Mis vacaciones + Mis permisos +
  Mis incapacidades + Seguridad (MFA/clave), con resúmenes.

## 3. No-objetivos (explícitos)

- **Sin migración / sin tablas / sin permisos nuevos.** Todo son endpoints `/me/*` gateados por
  "usuario con persona ligada" (patrón existente), no por permiso. No hay cambios de esquema.
- **Sin editar identidad ni empleo.** El funcionario NO cambia cédula, nombre, apellidos, fecha de
  nacimiento, unidad, estado, fechas de ingreso/antigüedad ni programa de vacaciones. Eso es de RH.
- **Sin editar contactos de emergencia / beneficiarios en v1** (son JSON estructurados; se **muestran**
  pero no se editan todavía — follow-up).
- **Sin vista de jefatura / equipo.** Autoservicio = "lo mío". Que una jefatura vea a su unidad es un
  incremento aparte (acotado por población, RF-SEG-02).
- **Sin flujo de aprobación de cambios de contacto.** El cambio de contacto se aplica directo (con
  bitácora); no hay revisión de RH del cambio en v1.

## 4. Restricciones (heredadas del proyecto)

- .NET 10 Minimal API + EF Core 10 + Npgsql + PostgreSQL + RLS; Angular 22 standalone + signals
  (zoneless, OnPush). Pruebas xUnit + Testcontainers / Vitest.
- **Multiinstitución:** toda consulta filtra `InstitucionId == inst` además de la RLS.
- **Autorización de autoservicio (patrón `Propia`):** los `/me/*` usan `RequireAuthorization()` (sin
  permiso de RH); resuelven la persona del llamante con `actor.PersonaId` (claim `sub` → Usuario →
  PersonaId). Si el usuario **no tiene persona ligada** → **409** `{ error: "Tu usuario no está ligado
  a un funcionario." }` (idéntico a los `/me` existentes). La persona ligada **es** la autoridad; no
  hay chequeo de población.
- Encoding: en `.cs`/`.ts` nunca acentos/ñ literales (usar `\u00XX`); en `.md`/`.json`/SQL sí. Verificar
  sobre el blob commiteado.
- Enums serializan como string; DTOs exponen `.ToString()`.

## 5. Enfoques considerados

### 5.1 Modelo de acceso (elegido: endpoints `/me/*` dedicados)
- **(A) `/me/*` dedicados** que resuelven `actor.PersonaId` y reusan los servicios/repos de negocio
  existentes, cada uno con el patrón `Propia`/409. **Elegido:** es el patrón ya establecido
  (`/me/vacaciones`, `/me/permisos`, `/me/incapacidades`); mantiene la autoridad "self" separada y
  limpia de la autoridad "RH" (permisos + población).
- (B) Hacer que el funcionario pegue a los mismos `/personas/{id}` con `id` = su persona, agregando un
  alcance "self" — **descartado:** esos endpoints están gated por `personas.ver`/`editar` + población;
  doblarlos para self debilita el modelo de autorización de RH y mezcla dos autoridades.
- (C) Un mega-endpoint `/me/expediente` que devuelva todo — **descartado:** los reads por recurso ya
  son reutilizables y el frontend carga por pestañas; se replican los reads finos + un resumen.

### 5.2 Descarga de documentos (nuevo, hueco general)
Hoy **no existe** ningún endpoint de descarga (ni para RH): `IAlmacenObjetos.AbrirAsync(referencia)`
existe pero no está conectado, y `IDocumentoRepositorio` no tiene `ObtenerAsync(id)`. Se construye:
- `IDocumentoRepositorio.ObtenerAsync(inst, id, ct)` (nuevo).
- Descarga **self** `GET /me/documentos/{docId}` (verifica `doc.PersonaId == actor.PersonaId`) y
  descarga **RH** `GET /personas/{id}/documentos/{docId}` (gated `personas.ver` + población), que
  comparten un helper de streaming (`IAlmacenObjetos.AbrirAsync` + `Content-Disposition`). *Ruling: se
  agrega también la descarga de RH porque es el mismo handler y cierra el mismo hueco en el Expediente
  360 de RH.*

### 5.3 Actualización de contacto (nuevo)
No hay PUT/PATCH de persona ni método de update en el repo (solo alta/reingreso). Se agrega
`IPersonaRepositorio.ActualizarContactoAsync(inst, personaId, correo, telefono, direccion, usuarioId,
ct)` que hace un `ExecuteUpdate` **solo** de `Correo/Telefono/Direccion` + bitácora
`persona_contacto_actualizado`, y `PUT /me/persona/contacto`. Nunca toca identidad/empleo.

## 6. API (endpoints nuevos, todos bajo `RequireAuthorization()` + patrón `Propia`/409)

**Lectura (reusan los servicios/repos de RH, pasando `actor.PersonaId`):**
- `GET /me/persona` → datos propios completos para mostrar: identidad (solo lectura), **contacto**
  (Correo/Telefono/Direccion), `contactosEmergencia`/`beneficiarios` (solo lectura, desde los JSON),
  unidad, estado, fechas. Incluye el **nombre** (hoy el JWT no lo trae; esta es la fuente del nombre
  propio para el front).
- `GET /me/expediente` → `ExpedienteResumen` (reusa `IExpedienteConsulta.ObtenerResumenAsync`): persona
  resumida, nombramiento vigente, antigüedad, conteo de atestados por estado, # documentos. Para los
  KPIs del portal.
- `GET /me/nombramientos` → historial propio (reusa `INombramientoRepositorio.ListarAsync`).
- `GET /me/antiguedad` → antigüedad propia (reusa `CalculadoraAntiguedad` / el servicio actual).
- `GET /me/atestados` → mis atestados (los 5 tipos) con `estadoVerificacion` + `observacion` (reusa
  `IAtestadoRepositorio.ListarAsync`).
- `GET /me/documentos` → mis documentos (metadatos), **solo `Confidencialidad == "normal"`** (ver §7).

**Escritura (reusan los servicios de negocio existentes, con scope self):**
- `PUT /me/persona/contacto` → actualiza Correo/Telefono/Direccion (validación: correo con formato;
  teléfono/dirección con topes de longitud). 200 con la persona actualizada.
- `POST /me/atestados/{tipo}` → alta de atestado propio (reusa `AtestadoAlta` + `Construir` +
  `AtestadoRepositorio.AgregarAsync(inst, actor.Id, x)`). Nace Pendiente, `CreadoPor` = el funcionario.
- `PUT /me/atestados/{tipo}/{aid}` → editar **el propio** atestado, **solo** si está en
  **RequiereSubsanación** (reusa la validación del alta; scope `CreadoPor == actor.Id &&
  PersonaId == actor.PersonaId`).
- `POST /me/atestados/{tipo}/{aid}/reenviar` → reenviar el propio (RequiereSubsanación → Pendiente).
- `GET /me/documentos/{docId}` → descarga del propio documento (verifica `PersonaId == actor.PersonaId`
  y `Confidencialidad == "normal"`; stream con `Content-Disposition`).

**RH (cierra el hueco de descarga, fuera del grupo `/me`):**
- `GET /personas/{id}/documentos/{docId}` → descarga (gated `personas.ver` + población). Comparte el
  helper de streaming con el `/me`.

## 7. Rulings y notas (a confirmar con IFAM)

1. **Contacto editable = Correo, Teléfono, Dirección** únicamente. Contactos de emergencia y
   beneficiarios se **muestran** pero no se editan en v1 (editar listas JSON = follow-up).
2. **Documentos en autoservicio = solo `Confidencialidad == "normal"`.** Los `confidencial` y
   `reservado` **no** se listan ni se descargan en `/me` (pueden ser internos de RH — p. ej.
   investigaciones). *Flag para IFAM: confirmar si el funcionario debe ver también los `confidencial`.*
3. **Atestados self-service** reusan el flujo de Inc 3: nacen Pendiente, `CreadoPor` = funcionario, y
   la **separación de deberes** ya impide que el mismo usuario que registró verifique (RH es otro
   usuario, verifica normal). El funcionario edita/reenvía solo en RequiereSubsanación.
4. **El cambio de contacto se aplica directo** (con bitácora), sin aprobación de RH en v1.
5. **Sin migración**: no hay esquema ni permisos nuevos. El acceso es "auth + persona ligada".
6. **Autoservicio = "lo mío"**; la vista de jefatura/equipo (acotada por población) es otro incremento.
7. **Prerrequisito operativo:** cada funcionario necesita su **usuario ligado a su persona**
   (`usuario.persona_id`), hoy vía RH/semilla (`PUT /usuarios/{id}/persona` de Inc 1.2). Sin liga, el
   autoservicio responde 409. Un flujo de invitación/onboarding masivo es follow-up.

## 8. Frontend (Angular 22)

- `core/api/autoservicio.api.ts` (o extender los api existentes): métodos para los nuevos `/me/*`
  (persona, expediente, nombramientos, antigüedad, atestados, documentos, contacto, alta/edición de
  atestado, descarga de documento). La descarga reusa `ApiService.descargar` (Inc 7).
- **Portal unificado "Lo mío"** (reorganiza `features/portal`): landing con tarjetas/resúmenes de Mi
  expediente (nombre + nombramiento vigente + antigüedad + conteo de atestados), Mis vacaciones (saldo),
  Mis permisos, Mis incapacidades, y Seguridad (MFA/clave, lo que ya tiene). Accesos a cada sección.
- **Mi expediente** (`features/mi-expediente/`): pantalla read-mostly con secciones: Datos personales
  (identidad read-only + **formulario de contacto** editable), Nombramientos (historial + vigente),
  Antigüedad, Atestados (lista con estado + **formulario de alta** + editar/reenviar en subsanación),
  Documentos (lista + **descargar**). Signals, OnPush, `@if`/`@for`, nunca `[(ngModel)]`. Reusa los
  formularios de atestado existentes (`features/atestados`) en modo self si es práctico, o unos propios.
- **Nav:** el grupo **"Autoservicio"** ya existe (Mi portal, Mis vacaciones, Mis permisos, Mis
  incapacidades); se agrega **"Mi expediente"** (`/mi-expediente`, solo auth, sin permiso). El portal
  queda como landing del grupo.
- Todos los ítems de autoservicio son visibles para cualquier autenticado; si el usuario no tiene
  persona ligada, las pantallas muestran el aviso del 409 (como hoy en mis-vacaciones).

## 9. Despliegue

- **Sin migración.** Nada que sembrar, ningún permiso que otorgar.
- Prerrequisito: que los usuarios estén **ligados a su persona** (RH, hoy ya posible).
- Runbook `docs/despliegue-inc8.md` (breve: desplegar código, verificar que un usuario ligado ve su
  expediente y uno sin ligar recibe el aviso).
