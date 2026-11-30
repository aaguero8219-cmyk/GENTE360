# Diseño — Incremento 3: Verificación/aprobación de atestados

## Intención y por qué
Los atestados (grado académico, certificación, capacitación, experiencia laboral,
idioma) hoy **nacen `Pendiente` y se quedan ahí**: existe el enum de 5 estados pero
ninguna transición, ni bandeja, ni permiso de verificación, ni auditoría. Este
incremento construye la **verificación documental**: un revisor toma un atestado,
lo verifica, lo rechaza o lo devuelve para subsanación, con trazabilidad — de modo
que el expediente distinga lo "declarado" de lo "verificado".

## Decisiones ya tomadas (con el usuario)
- **Autoridad + alcance:** un permiso nuevo **`atestados.verificar`**; quien lo tenga
  verifica, **acotado por población** (solo atestados de personas de su unidad +
  descendientes, vía `AlcancePoblacion`/`AlcanceHelper`), salvo que tenga alcance
  total (admin o `personas.ver.todas`). **Separación de deberes:** nadie verifica un
  atestado que él mismo cargó (`CreadoPor == actor` → 409).
- **Flujo completo con subsanación** sobre el enum existente:
  `Pendiente → EnRevisión → Verificado | Rechazado | RequiereSubsanación`.

## Flujo de estados (máquina)
- **Tomar:** `Pendiente → EnRevisión`, fija `EnRevisionPor = actor`. Lock **suave**:
  otro revisor puede re-tomarlo (se le avisa quién lo tenía); es informativo, no un
  candado duro.
- **Verificar:** `Pendiente|EnRevisión → Verificado`; fija `VerificadoPor`,
  `FechaVerificacion`, limpia `EnRevisionPor`. Sin motivo obligatorio.
- **Rechazar:** `→ Rechazado`; **motivo obligatorio** (`Observacion`). Terminal.
- **Pedir subsanación:** `→ RequiereSubsanación`; **motivo obligatorio**. El atestado
  queda **editable** (ver abajo).
- **Subsanar (lado de quien lo cargó):** editar el contenido y **reenviar** →
  vuelve a `Pendiente` (se limpia `Observacion`/`EnRevisionPor`).
- **Editar un `Verificado`** (corrección posterior) → **regresa a `Pendiente`**
  (integridad: un dato verificado no se cambia en silencio).
- Las transiciones válidas se validan en el servidor; una transición ilegal → 409.

## Rulings (decido yo; corregir si no cuadra)
1. **Campos de auditoría en la base `Atestado`** (y por tanto en las 5 tablas vía
   `ConfigurarAtestado<T>`): `CreadoPor long?`, `EnRevisionPor long?`,
   `VerificadoPor long?`, `FechaVerificacion DateTimeOffset?`, `Observacion string?
   (max 1000)`. Una migración idempotente (AddColumn ×5 tablas, sin GRANT/policy; las
   tablas de atestados ya son RLS y el app role ya tiene los GRANT de escritura — a
   confirmar en el plan). `CreadoPor` se setea al crear (el repo ya recibe `usuarioId`).
2. **Permiso `atestados.verificar`** sembrado por migración (`ON CONFLICT DO NOTHING`).
   Lectura de la bandeja: mismo permiso.
3. **Bandeja** `GET /atestados/bandeja`: lista los atestados `Pendiente` + `EnRevisión`
   de la institución del actor, **acotados por población**, con tipo, persona, estado,
   quién lo tiene en revisión y fecha. Paginada. (Los `Verificado/Rechazado` se ven en
   el expediente de la persona, no en la bandeja.)
3. **Transiciones** como acciones POST idempotentes por atestado, identificado por
   `(tipo, id)` dado que son 5 tablas: p. ej. `POST /atestados/{tipo}/{id}/tomar`,
   `/verificar`, `/rechazar`, `/subsanacion`, `/reenviar`. Todas: gate
   `atestados.verificar` (salvo `reenviar`, que es de quien gestiona el expediente —
   `expediente.editar`), alcance por población, separación de deberes donde aplica,
   bitácora (`atestado_verificado`, etc.), validación de transición.
4. **Edición para subsanación.** Hoy los atestados no se pueden editar. Este
   incremento agrega edición (PUT por tipo) **reutilizando los formularios de alta**
   del expediente en "modo edición". La edición solo se permite cuando el atestado
   está en `RequiereSubsanación` (o `Verificado`, con el reset a Pendiente); un
   `Pendiente/EnRevisión/Rechazado` no se edita libremente. Es la parte más pesada del
   incremento; si se quiere un primer pase más chico, se puede diferir la edición y
   que "subsanar" sea recargar/recrear — **a confirmar en la aprobación**.
5. **Frontend:** (a) una **Bandeja de verificación** (ruta nueva, gateada por
   `atestados.verificar`) con la lista y las acciones tomar/verificar/rechazar/pedir
   subsanación (motivo en un diálogo); (b) en el **Expediente 360** de la persona,
   mostrar el estado de cada atestado + observación + quién/ cuándo verificó, y las
   mismas acciones para quien tenga el permiso; (c) la edición de subsanación.
6. **Nunca** borrado en duro de atestados; Rechazado/Verificado quedan como registro.

## Cambios de esquema (una migración)
5 columnas nuevas en cada una de las 5 tablas de atestados + siembra del permiso
`atestados.verificar`. Sin tablas nuevas.

## No-goals (este incremento)
- Verificación por firma digital / QR / validación con el emisor (futuro).
- Autoservicio del funcionario para cargar/subsanar sus propios atestados (hoy lo
  hace RH; llega con Autoservicio).
- Flujos multi-nivel de aprobación (un solo revisor).
- Notificaciones por correo (no hay correo en GENTE360); la bandeja + bitácora son el
  canal.

## Verificación (qué prueba que funciona)
- Un revisor con `atestados.verificar` ve en la bandeja solo atestados de su población;
  toma uno (EnRevisión), lo verifica → queda Verificado con quién/cuándo.
- Rechazar/subsanar sin motivo → 400; con motivo → estado + observación visibles.
- Separación de deberes: el creador de un atestado no puede verificarlo → 409.
- Subsanación: pedir subsanación → editar → reenviar → vuelve a Pendiente.
- Editar un Verificado → vuelve a Pendiente.
- Aislamiento: un revisor de la institución A no ve ni toca atestados de B.
