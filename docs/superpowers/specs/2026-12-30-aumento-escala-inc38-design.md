# Acciones de personal de aumento por escala (Inc 38) — Diseño

**Fecha:** 2026-12-30
**Historias:** RQ 08-16 (acción de personal de aumento por escala), RQ 08-26 (aumento con traslado a salario global)
y RQ 08-28 (aviso «acciones pendientes de enviar a firmar»).
**Depende de:** Inc 32 (escala, en `main`), Inc 33 (insumos por persona, en `main`) e Inc 34 (estructura salarial,
rama `feat/estructura-salarial-inc34`, aún sin mergear). Esta rama parte de la del Inc 34.
**Afecta a:** Inc 35 (motor, de otra sesión, en diseño). Ver §9.

Las restricciones generales del programa (`2026-12-27-nomina-salarial-programa-design.md` §6) y las reglas de la
unificación (`2026-12-28-unificacion-nomina-planillas-design.md` §4) aplican completas y no se repiten aquí.

## 1. Intención y el porqué

Cuando el IFAM aprueba una escala salarial, cada persona debe recibir su acción de personal: el documento formal,
firmado, que dice cuál es su salario desde esa fecha. Hoy la escala se aprueba y no pasa nada más; las acciones se
harían a mano, una por una.

Decisiones del usuario (30 de diciembre de 2026):

1. **El aumento no se paga hasta que la acción de personal esté firmada y aplicada.** La escala aprobada ya no basta
   para cambiar el salario de una persona.
2. **El traslado a salario global sigue esta regla** (escala aprobada con la marca «aplica salario global»):
   - El máximo de una persona en salario compuesto es el salario global de su categoría.
   - Si su compuesto es menor que el global, recibe el aumento. Si con el aumento lo alcanza o lo pasa, el aumento se
     topa en el global y la acción la traslada a salario global: se cierran sus pluses y su salario pasa a ser el
     monto global.
   - Si su compuesto ya es mayor que el global, no recibe aumento: la acción es de «actualización de información» y
     sigue en compuesto con el mismo salario.

## 2. Objetivos

1. Al aprobarse una escala, generar una acción de personal por cada nombramiento vigente a la fecha de aplicación:
   de **aumento** o de **actualización de información**.
2. Dejar esas acciones en un estado previo, «pendiente de enviar a firmar», avisar a Talento Humano y permitir
   enviarlas a firmar y aprobarlas **en lote**.
3. Al aplicarse la acción firmada, registrar el **salario reconocido** de la persona. Es el único dato del que el
   motor toma la base.
4. En el traslado a global, al aplicarse la acción: cerrar los pluses reconocidos a la persona y cambiar su esquema
   a Global, en la misma transacción.
5. Mostrar en la escala el avance: cuántas acciones se generaron, cuántas faltan por enviar, firmar y aplicar, y a
   quiénes no se les pudo generar y por qué.

## 3. No-objetivos

- **Retroactivo.** Si la acción se aplica después de la fecha de aplicación de la escala, la diferencia de los
  periodos ya pagados es del Inc 37. Aquí solo quedan guardadas las dos fechas (rige y aplicación).
- **Calcular o pagar.** Este incremento no calcula planilla. Entrega al motor una lectura (§9).
- Acción por vencimiento de puntos de carrera (08-27) y las mejoras de pantallas de acciones (08-19 a 08-25).
- Cambiar el módulo de carrera profesional. Con esquema Global el motor ya excluye la carrera (regla del Inc 33).
- Permisos nuevos. MFA.

## 4. Anti-objetivos

- Que una persona cobre el monto de una escala sin tener su acción aplicada.
- Que un monto salarial aparezca en el índice general de acciones, en la bitácora o en una notificación.
- Que generar dos veces produzca dos acciones para el mismo nombramiento y la misma escala.
- Que una falla al generar acciones revierta la aprobación de la escala.
- Que alguien firme la acción que él mismo envió a firmar.

## 5. Enfoques considerados

- **A. Reusar la acción de personal existente con dos clases nuevas, y guardar los montos aparte en `planilla`
  (elegido).** La acción vive donde ya viven todas (índice, cadena de aprobación, firma por clave o RÚBRICA, PDF de
  resolución). Los montos quedan en una tabla de `planilla`, protegida por `planilla.ver`. Costo: la aplicación de la
  acción debe escribir en los dos esquemas de forma atómica, y hoy ningún código comparte transacción entre
  `Gente360DbContext` y `PlanillasDbContext` (ver §7.4).
- **B. Una «acción de aumento» propia dentro de planillas.** Descartado: duplica cadena, firma, PDF e índice, y el
  requerimiento las quiere en el índice de acciones de personal.
- **C. Que la acción escriba el monto en la plaza (`MovimientoPlaza`).** Descartado: el motor calcula por
  nombramiento y no por plaza, y la plaza la ve gente sin acceso a salarios.

El cómo lo eligió quien diseña (el usuario delegó las decisiones de construcción); A es mi recomendación.

## 6. Modelo de datos

### 6.1. Acciones de personal (esquema `public`)

- `ClaseMovimiento` suma `AumentoEscala` y `ActualizacionInformacion`. Estas dos clases **no crean nombramiento**: al
  aplicarse escriben el salario reconocido (§6.2). Los campos de destino de la solicitud se copian del nombramiento
  vigente; `PlazaIdDestino` es la plaza actual.
- `EstadoSolicitudAccion` suma `PendienteEnviar`, anterior a `Solicitada`. Solo lo usan las acciones generadas.
- `TipoAccionPersonal`: cada institución debe tener un tipo activo de cada clase nueva, con su cadena de aprobación.
  Se configuran en la pantalla que ya existe. La migración **no** los siembra (configuración de negocio).
- `solicitud_accion_personal` suma `escala_numero` (entero, nulo en las demás acciones) para mostrar «Escala 4» en el
  índice sin exponer montos.
- No se pueden crear a mano acciones de estas dos clases.

### 6.2. `planilla.salario_reconocido` (nueva)

Una fila por acción generada. Convención del Inc 28: `institucion_id`, RLS, política `aislamiento_institucion`, GRANT
sin DELETE, declarada en `NoFugaTests`.

| Campo | Notas |
| --- | --- |
| `id`, `institucion_id` | |
| `accion_id` | la solicitud de acción de personal; única |
| `persona_id`, `categoria_salarial_id` | la búsqueda es por persona y categoría |
| `nombramiento_id` | solo referencia: el nombramiento vigente al generar |
| `escala_id` | única junto con `persona_id` y `categoria_salarial_id` entre las filas no anuladas |
| `resultado` | `Aumento`, `AumentoConTraslado`, `SinCambio`, `Congelado` |
| `esquema_anterior`, `esquema_nuevo` | `Compuesto` o `Global` |
| `monto_anterior`, `monto_nuevo` | `numeric(18,2)`; base si el esquema es Compuesto, monto global si es Global |
| `compuesto_anterior`, `compuesto_proyectado`, `monto_global_categoria` | nulos si la escala no aplica salario global; explican la decisión |
| `rige_desde` | la fecha de aplicación de la escala |
| `aplicado_en`, `aplicado_por` | nulos hasta que la acción se aplica; **solo entonces la fila cuenta** |
| `anulado_en` | si la acción se rechaza o cancela, o si la fila aplicada se revierte (§7.3) |
| `motivo_anulacion` | solo al anular una fila **ya aplicada** (reversión, §7.3): obligatorio en ese caso, sin montos; una vez |
| `nombramiento_aplicado_id` | el nombramiento vigente en `rige_desde` con el que la fila se aplicó; se fija al aplicar, una vez (la reversión lo compara, §7.3) |
| `perfil_anterior_id`, `perfil_global_id`, `componentes_cerrados` | solo en `AumentoConTraslado` aplicado: el perfil Compuesto que cerró, el Global que abrió y los pluses que cerró (vínculo para acotarlo, §7.3) |
| `restituido_desde` | fin del tramo ganado desde el que el traslado se acotó; se fija una sola vez |

Una fila aplicada no se edita ni se borra (trigger, como `valor_plus_puesto`), salvo anularla **una sola vez** con
`motivo_anulacion` (reversión por cambio de categoría en o antes de `rige_desde`, decisión del 1 de enero de 2027).

**`planilla.perfil_pago` (migración `Inc38PerfilPagoAnulado`, solo agrega):** estado nuevo `Anulado` en
`ck_perfil_pago_estado`; columnas `anulado_en`, `anulado_por`, `motivo_anulacion` (`ck_perfil_pago_anulacion`: las tres
nulas salvo en `Anulado`, donde `anulado_en` y el motivo son obligatorios). El trigger `tr_perfil_pago_aprobado` pasa a
`planilla.proteger_perfil_pago()`: igual que `proteger_aprobado`, más la transición `Aprobado → Anulado` una sola vez con
todas las demás columnas intactas, **y solo si** es un Global abierto referido como `perfil_global_id` por una fila de
`salario_reconocido` de la misma institución y persona, `AumentoConTraslado`, con el mismo `rige_desde`, aplicada **y ya
anulada** (la reversión anula primero la fila y después el Global; sin SECURITY DEFINER: la consulta cruzada ve solo la
institución de la sesión); nunca se inserta `Anulado` y un `Anulado` no admite ningún cambio. Sin DELETE, sin FORCE
RLS, política y GRANT intactos. El `Down()` restaura exactamente lo anterior y falla claro si hay perfiles anulados.
**Un perfil de pago aprobado solo se anula por reversión de traslado**: ninguna ruta manual ni API lo hace (resolver exige
`Propuesto`); todo lector de perfiles vigentes filtra `Aprobado`, y la consulta de la persona muestra el anulado con su
motivo como historial.

### 6.3. Cambio a la escala salarial (Inc 32)

- Una categoría `BaseMasPluses` puede llevar también su **monto global**: `CategoriaSalarial.MontoGlobal` y
  `escala_salarial_linea.monto_global` / `monto_global_anterior` dejan de ser exclusivos de las categorías
  `Global`. Es opcional: sin monto global, la categoría no participa del traslado (§7.2).
- Al armar una escala, el aumento se aplica también a ese monto global, con la misma regla de la línea; se puede
  corregir a mano como cualquier otro monto.
- Una escala con «aplica salario global» no se puede enviar a aprobar si alguna categoría `BaseMasPluses` con
  personas nombradas no tiene monto global: se listan las categorías que faltan.
- `IEscalaSalarial.MontoAprobadoAsync` no cambia (sigue devolviendo la base para `BaseMasPluses`). Se agrega una
  lectura que devuelve los dos montos de la línea, para §7.1 y §7.2.
- La pantalla de la escala y la de categorías muestran la columna de monto global también en esas categorías.

## 7. Reglas

### 7.1. Salario reconocido a una fecha

Para un nombramiento y una fecha F, el salario base es:

1. `monto_nuevo` de la fila aplicada, no anulada, con mayor `rige_desde <= F` de **esa persona en la categoría del
   nombramiento**; o
2. si no hay ninguna, el monto de la **escala de partida**: la vigente a la fecha mayor entre el inicio de la
   permanencia de la persona en esa categoría y la fecha de aplicación de la primera escala aprobada.

La permanencia en la categoría es la cadena de nombramientos consecutivos de la persona en la misma categoría: un
traslado, una prórroga o un cambio de jornada crean otro nombramiento pero **no** cambian el salario reconocido ni
quitan un congelamiento. Un ingreso o un cambio de categoría (ascenso, reasignación) parten de la escala vigente a
su inicio.

La permanencia termina el día en que la persona cambia de categoría (o el día del hueco, si sale): desde esa fecha el
nombramiento viejo ya no da base y la da el de la categoría nueva. Por eso una fila aplicada cuenta solo en
[`rige_desde`, día del cambio) aunque nunca se anule: es el **tramo ganado** (decisión del usuario, 31 de diciembre de
2026; ver §7.3). No hace falta una columna de fin en `salario_reconocido`: el fin sale del historial de nombramientos.

Así el personal actual parte de la escala inicial, quien ingresa entra con la escala de su día sin acción de
aumento, y nadie sube de escala sin acción aplicada.

### 7.2. Qué acción le toca a cada persona

Se evalúa a la fecha de aplicación A de la escala E, por cada nombramiento vigente en A (`IFuenteInsumos`).
«Anterior» es el salario reconocido en A−1 (§7.1), no las columnas «anterior» de la línea.

- **Persona en esquema Global:** monto nuevo = monto global de su categoría en E. Mayor que el anterior → `Aumento`;
  igual → `SinCambio`.
- **Persona en Compuesto, y E no aplica salario global o su categoría no tiene monto global:** base nueva = base de
  su categoría en E. Mayor → `Aumento`; igual → `SinCambio`.
- **Persona en Compuesto y E aplica salario global**, con G = monto global de su categoría en E:
  - compuesto anterior > G → `Congelado`: conserva su base anterior y sigue en Compuesto.
  - compuesto proyectado < G → `Aumento`, sigue en Compuesto.
  - en otro caso → `AumentoConTraslado`: esquema Global, monto nuevo = G.

**Compuesto** = base + los componentes reconocidos a la persona vigentes en A (`componente_persona` aprobados, con el
calculador del Inc 34; los porcentuales se recalculan sobre la base que corresponda; los de plus tipo `Puntos` no se
suman aquí porque la carrera entra aparte) + la carrera profesional vigente en A (por reconocimiento, la última novedad
de carrera recibida con rige ≤ A; una baja aporta 0). **Los puntos de carrera se valoran con el valor del punto vigente
en la fecha de aplicación A de la escala** (decisión del usuario, 30 de diciembre de 2026). El **proyectado** usa la
base nueva. Si algún componente o la carrera no se pueden calcular (por ejemplo, no hay valor del punto vigente en A),
no se genera la acción y se informa `compuesto_incalculable`.

`Aumento` y `AumentoConTraslado` generan una acción de clase `AumentoEscala`; `SinCambio` y `Congelado`, una de
`ActualizacionInformacion`. Los montos se redondean a 2 decimales, mitad lejos de cero.

### 7.3. Generación

- Ocurre al aprobarse la escala, **después** del commit de la aprobación y en su propia transacción. Si falla, la
  escala queda aprobada y la pantalla ofrece «Generar acciones» (`planilla.calcular`).
- Es repetible: la llave (`escala_id`, `persona_id`, `categoria_salarial_id`) impide duplicados; volver a generar solo agrega las que
  faltan (por ejemplo, tras corregir un dato).
- La escala inicial (sin escala base) no genera acciones.
- No se genera acción, y se informa el motivo sin montos, cuando: falta el tipo de acción de esa clase, la persona
  no tiene perfil de pago, el nombramiento no tiene plaza o categoría, la categoría no está en la escala, el esquema
  de la persona no calza con el tipo de la categoría, la persona tiene pendiente de aplicar la acción de una
  escala anterior, o su compuesto no se puede calcular (§7.2). Códigos: `sin_tipo_accion`, `sin_perfil_pago`,
  `sin_plaza`, `sin_categoria`, `categoria_fuera_de_escala`, `esquema_no_calza`, `accion_anterior_pendiente`,
  `compuesto_incalculable`.
- No hay proceso diario. Quien ingresa entre la aprobación y la fecha de aplicación recibe su acción al volver a
  pulsar «Generar acciones»; el reporte de datos faltantes suma el aviso `sin_accion_de_escala` (persona vigente
  en la fecha de aplicación sin fila para la escala vigente).
- Una acción pendiente sigue a la persona: si mientras tanto otro movimiento le crea un nombramiento nuevo en la
  misma categoría, la acción se aplica igual. Si cambió de categoría (ascenso, reasignación), decide la **fecha efectiva
  del cambio** frente al `rige_desde` de la fila (decisión del usuario, 31 de diciembre de 2026, que reemplaza la regla
  anterior de anular siempre):
  - **Cambio con fecha posterior a `rige_desde`:** el aumento **no se anula**. La persona conserva el tramo ganado
    [`rige_desde`, día anterior al cambio]: la acción sigue viva (se puede enviar, firmar, aprobar y aplicar) y, aplicada,
    su fila cuenta en ese tramo (§7.1). Desde la fecha del cambio rige lo que dé la categoría nueva. Una fila ya aplicada
    tampoco se anula. Al aplicar se revisa la categoría del nombramiento **vigente en `rige_desde`**, no la de hoy; vale
    también si la persona luego vuelve a la categoría (X → Y → X): la fila cuenta solo en su permanencia original.
  - **`AumentoConTraslado`: el traslado se acota al tramo ganado** (decisión del usuario, 31 de diciembre de 2026, opción
    a). El perfil Global rige solo en [`rige_desde`, fin), con fin = fecha efectiva del cambio de categoría (fin de la
    permanencia, §7.1), y el cierre de los pluses incompatibles vale solo en ese tramo. Desde fin la persona vuelve a lo que
    tenía antes del traslado: su perfil de pago anterior (mismo esquema y datos) y los pluses que el traslado cerró, con
    **filas de continuación** desde fin (mismos valores que la fila cerrada, respaldo que cita la fila original y la acción,
    y bitácora `accion_personal_traslado_acotado` con los ids). Las continuaciones nacen aprobadas **solo porque copian una
    fila ya aprobada**, con su mismo proponente y resolutor: no se salta la segregación de la aprobación de componentes. No se
    inventa pago ni se agrega nada para la categoría nueva (eso lo evalúa la escala siguiente). Como el traslado solo cierra
    pluses y perfil abiertos (si no, choca al aplicar), las continuaciones también quedan abiertas.
    - El estado final es el mismo en los dos órdenes: si el cambio de categoría ya estaba registrado, lo acota la propia
      aplicación del traslado; si el traslado ya estaba aplicado, lo acota el movimiento de cambio de categoría al aplicarse,
      en su misma transacción, sea una acción de personal o un **alta directa de nombramiento** contigua a uno cerrado
      (`NombramientoRepositorio.CrearAsync`, mismo orden de bloqueo: plaza → nombramiento → persona → salario → insumos).
      Cada traslado se acota en **su** fin derivado (no en la fecha del movimiento que dispara el barrido), así que cualquier
      movimiento posterior repara un cambio de categoría que haya entrado sin barrido. El vínculo se guarda en la fila de `salario_reconocido` (`perfil_anterior_id`,
      `perfil_global_id`, `componentes_cerrados`) y `restituido_desde` se fija una sola vez (idempotente: un segundo
      cambio de categoría no vuelve a acotar).
    - **Orden de la restitución:** primero se acota el Global. Si el Global sigue rigiendo en fin (Recursos Humanos lo
      cerró a mano en una fecha posterior, o la base rechazó el cierre), **no se restituye ningún plus** (un plus que no
      admite el salario global no convive con un Global vigente; sería pago doble) ni el perfil anterior.
    - **Conflicto al restituir:** nada registrado se pisa. Cada continuación que no procede no se crea y queda en la
      bitácora con ids y un código, sin montos: `perfil_global_modificado` (el Global ya no estaba abierto),
      `componente_choca_con_global` (un Global sigue rigiendo en fin), `componente_traslapado` / `perfil_traslapado` (ya
      hay algo aprobado que se traslapa desde fin; el del perfil es defensivo), `componente_origen_invalido` /
      `perfil_origen_invalido` (la fila del vínculo ya no es la que cerró el traslado) y `resolutor_es_la_persona` (quien
      resolvió la fila original hoy está ligado a la persona: el trigger `impedir_resolver_propio` la rechazaría; se contiene
      en un SAVEPOINT). El movimiento o la acción **nunca fallan** por la restitución; lo que queda en conflicto lo
      regulariza Recursos Humanos por las rutas manuales (con su doble control).
    - Solo acota un **cambio de categoría** (un nombramiento de otra categoría que empieza en fin); un cese, un hueco o un
      nombramiento con fin fijo no lo acotan. Sin cambio de categoría posterior el traslado sigue abierto como siempre.
  - Si la persona no tenía nombramiento vigente el día de `rige_desde` (cese en o antes de esa fecha), la acción tampoco se
    aplica: queda `FirmadaPendienteAplicar` con el motivo propio `SinVigenteEnRigeAlAplicar`.
  - **Cambio con fecha igual o anterior a `rige_desde`:** la persona nunca estuvo en esa categoría en la fecha del
    aumento: la acción se anula sola al aplicarse el movimiento (salvo la que está `EnFirma`: su paquete de RÚBRICA sigue
    en curso, y al aplicarse detecta el cambio de categoría y se anula), como antes. **Si la acción ya estaba aplicada, se revierte** (decisión del usuario del 1 de enero de 2027, §11 ter,
    punto 4) **solo si el nombramiento vigente en `rige_desde` es otro que aquel con el que la fila se aplicó
    (`nombramiento_aplicado_id`) y su categoría difiere de la de la fila**. Si es el mismo nombramiento y su plaza hoy dice
    otra categoría, la plaza se reclasificó en sitio (reclasificación o cambio de presupuesto): no hubo cambio de categoría
    de la persona y no se revierte ni se acota; queda una sola vez la bitácora `accion_personal_salario_no_revertido`
    (código `categoria_de_plaza_cambiada`, solo ids). Tampoco se revierte ni se acota cuando la categoría no se puede
    establecer (plaza sin clasificar, o reclasificada o con cambio de presupuesto después de crearse el nombramiento):
    ver §11 ter, punto 3. La reversión ocurre en los mismos dos puntos de disparo (movimiento de acción de personal y alta directa de nombramiento), en la
    misma transacción y con el mismo orden de candados: la fila de salario se anula con `motivo_anulacion` (sin montos) y
    la acción **sigue Aprobada**; si era un traslado a Global, su Global pasa a `Anulado` (con motivo, sin montos; no rige
    en ninguna fecha) y desde `rige_desde` vuelven a regir el perfil anterior y los pluses cerrados con filas de
    continuación (mismas reglas de conflicto que el acote: no pisar, SAVEPOINT ante `impedir_resolver_propio`, nada se
    restituye si otro Global sigue rigiendo). Bitácora `accion_personal_salario_revertido` (ids, resultado, código
    `cambio_categoria_en_o_antes_de_rige`, nombramiento en rige y su inicio, fecha del movimiento que disparó el barrido,
    Global anulado, continuaciones y conflictos), que además genera el aviso `accion_personal_salario_revertido` (sin
    montos) a quien tiene `planilla.ver`; el detalle de la acción y la pestaña de la escala la muestran «Revertido» con su
    motivo. **Si la reversión queda en conflicto** (Global cerrado a mano, resolutor ligado a la persona, traslapes), la
    fila queda anulada igual y no se reintenta: lo que no se pudo anular o restituir lo regulariza Recursos Humanos por las
    rutas manuales (con su doble control), guiado por la bitácora y por el aviso de datos faltantes, que sigue mientras el
    Global rija. El resultado completo es el mismo
    que en el orden inverso. Es idempotente y, por derivarse del nombramiento vigente en `rige_desde`, un movimiento
    posterior repara un cambio que entró sin barrido. El reporte de datos faltantes avisa `traslado_global_otra_categoria`
    (Alerta, sin montos) mientras el Global de ese traslado siga siendo el perfil vigente y la persona no esté en esa
    categoría: se calla sola con la reversión completa y sigue si quedó en conflicto; también cubre el reingreso en otra
    categoría tras un hueco (no se revierte ni acota: solo aviso).
  - Mientras la acción de la categoría vieja siga pendiente, la escala siguiente no le genera acción a la persona
    (`accion_anterior_pendiente`), aunque ya esté en otra categoría: no se inventa salario.
- Cada acción nace en `PendienteEnviar`. Se envía **un solo aviso por generación** (tipo nuevo
  `acciones_pendientes_enviar_firmar`, con la cantidad y el número de escala, sin montos) a quienes tienen
  `planilla.calcular`, que son también quienes ven el filtro «Pendientes de enviar».

### 7.4. Envío, firma y aplicación

- «Enviar a firmar» acepta una o varias acciones en `PendienteEnviar` y las pasa al flujo existente del tipo (cadena
  por clave o RÚBRICA). Quien envía queda como proponente y **no puede ser firmante** de esas acciones. Tampoco puede
  firmar la persona a quien va dirigida. Si el proponente o esa persona están en la cadena del tipo, esa acción no
  se envía y queda en `PendienteEnviar` con el motivo; se resuelve con otro remitente o con una delegación de
  aprobación (Inc 21).
- La bandeja permite aprobar varias acciones de estas clases a la vez con una sola confirmación de clave (step-up).
  Con RÚBRICA cada acción es un documento y se firma allá.
- Al quedar firmada, la acción se **aplica** de forma atómica en los dos esquemas. Hace falta un mecanismo nuevo
  (una conexión compartida por los dos contextos con la institución fijada), que también funcione desde el cierre de
  firma de RÚBRICA, donde no hay usuario. Pasos:
  1. marca `aplicado_en` en su fila de `salario_reconocido`;
  2. si es `AumentoConTraslado`: cierra con fecha `rige_desde` los componentes vigentes de la persona y deja un
     perfil de pago Global desde `rige_desde`, ambos ya aprobados y con la acción como respaldo. Figura como
     proponente quien envió a firmar y como quien resuelve el último firmante; si coinciden, o el firmante es la
     misma persona, la acción queda `FirmadaPendienteAplicar`.
  Si algo choca, la acción queda `FirmadaPendienteAplicar` y se reintenta con «Aplicar», como hoy.
  En el traslado se cierran los pluses cuyo concepto, vigente en `rige_desde`, no permite salario global, y también los
  de un plus sin concepto; si un plus tiene concepto pero sin versión aprobada vigente en `rige_desde`, no se adivina:
  la aplicación choca (`FirmadaPendienteAplicar`). La separación de deberes se revisa por usuario **y por persona**.
- **Bloqueo por acción.** Toda transición que resuelve la acción (aprobar, rechazar, aplicar, cerrar la firma,
  cancelar) bloquea primero la fila de la acción (`FOR UPDATE`) y revalida su estado, de modo que dos resoluciones
  concurrentes se serializan; el envío a firmar es un `UPDATE` condicional sobre `PendienteEnviar` (solo el primero de
  dos envíos concurrentes la encuentra en ese estado). Orden global de candados, sin ciclos: acción → persona (candado de planilla) → fila de salario reconocido
  → componentes y perfil. Quien ya tiene la persona (el ascenso que anula las acciones de escala que rigen en su fecha o después, por cambio de
  categoría) toma las filas de esas acciones con `FOR UPDATE SKIP LOCKED` y nunca las espera.
- **Elegibilidad para aprobar y rechazar** (cadena por clave, una y en lote): solo el aprobador del nivel actual, **sin
  excepción para el administrador de la institución**; la persona destinataria recibe 409; el proponente tampoco
  resuelve. En el lote, cada acción informa su resultado: `aprobada`, `no_encontrada`, `clase_no_admitida`,
  `no_es_aprobador`, `estado_invalido`, `misma_persona` o `error` (falla inesperada de esa acción; las demás siguen).
- **Códigos por acción del envío a firmar:** `no_encontrada`, `estado_invalido`, `sin_pasos`, `remitente_en_cadena`,
  `destinatario_en_cadena`, `sin_salario_reconocido` (su fila se anuló o no existe), `sin_cedula`, `rubrica_error`
  (RÚBRICA rechazó o no respondió) y `error_interno` (no se pudo registrar el envío; el paquete se cancela). En todos los
  casos la acción sigue `PendienteEnviar` y el lote continúa.
- Rechazar o cancelar la acción anula su fila. La persona sigue con su salario anterior y la escala muestra el caso;
  «Generar acciones» puede crearle una nueva. Cancelar una acción `PendienteEnviar` exige `planilla.calcular`. Una
  acción salarial que quedó `FirmadaPendienteAplicar` sin salida legal la puede cancelar quien tiene `planilla.calcular`
  (sin excepción para el administrador), con motivo obligatorio; su fila se anula y libera a la persona.
- Bitácora después del commit, con ids y número de escala, nunca montos. Si la bitácora de una generación falla, las
  acciones generadas se informan igual (no se oculta la generación); solo se pierde el aviso.

## 8. API, permisos y pantallas

Sin permisos nuevos.

| Ruta | Permiso |
| --- | --- |
| `GET /planillas/escalas/{id}/acciones` — avance, lista por persona con su resultado y montos, y las no generadas con su motivo | `planilla.ver` |
| `POST /planillas/escalas/{id}/acciones/generar` | `planilla.calcular` |
| `POST /acciones-personal/enviar` — lote de ids en `PendienteEnviar` | `planilla.calcular` (hoy proponer una acción no exige permiso propio) |
| `POST /acciones-personal/aprobar-lote` — solo clases nuevas, un step-up | ser aprobador del paso actual de cada una (sin excepción para el administrador) |
| `GET /acciones-personal/{id}` — suma el bloque de salario (anterior, nuevo, esquema) | la acción salarial la ven también quienes tienen `planilla.calcular`; el bloque de montos solo con `planilla.ver` (sin excepción para el administrador) o siendo aprobador de la cadena; el enlace y el código de firma de RÚBRICA solo los recibe un aprobador de la cadena |
| `POST /acciones-personal/{id}/cancelar` — `PendienteEnviar`, o salarial `FirmadaPendienteAplicar` con motivo | `planilla.calcular` |

La pestaña de la escala cuenta cada fila en un solo balde: **generadas = pendientes de enviar + en firma + pendientes de
aplicar + aplicadas**; las anuladas se muestran aparte y **no** cuentan como generadas.

Pantallas (Angular 22, signals):

- **Detalle de la escala:** pestaña «Acciones de personal» con el avance y la lista; botón «Generar acciones».
- **Índice de acciones:** filtro «Pendientes de enviar», selección múltiple y «Enviar a firmar»; columna «Escala».
- **Bandeja de aprobación:** selección múltiple para las clases nuevas.
- **Resolución en PDF:** dos plantillas nuevas (aumento y actualización de información). Llevan el salario anterior
  y el nuevo, porque son el documento legal; se generan al enviar a firmar con RÚBRICA (con la cadena por clave no hay
  PDF) y, firmadas, se archivan en el expediente como documento confidencial de tipo
  `resolucion-accion-salarial-firmada`. Ese tipo tiene su propia regla de visibilidad, que reemplaza a la de
  confidencialidad: en el expediente la ve quien tiene `planilla.ver` (sin excepción para el administrador y con el
  módulo de planillas activo) o es firmante (aprobador de la cadena) de su acción; `discapacidad.ver` no hace falta ni
  alcanza. **La persona destinataria ve su propia resolución en su autoservicio una vez que la acción está `Aprobada`**
  (decisión del usuario, 30 de diciembre de 2026); antes no, y el resto de lo confidencial sigue sin salir por
  autoservicio.

## 9. Lo que cambia para el motor (Inc 35)

Este incremento entrega `ISalarioReconocido.BaseAsync(institucionId, nombramientoId, fecha)` con la regla de §7.1.
**El motor debe pedir la base con el nombramiento vigente en cada fecha**: desde el fin de la permanencia (cambio de
categoría) `BaseAsync` con el nombramiento viejo devuelve null, y con el nuevo da la base de la categoría nueva. Así el
tramo ganado [`rige_desde`, cambio) se paga sin columna de fin (decisión del usuario, 31 de diciembre de 2026).
**El motor debe tomar de ahí la base de cada nombramiento, y no directamente de `IEscalaSalarial`.** El esquema
(Compuesto o Global) lo sigue leyendo del perfil de pago, que este incremento actualiza en el traslado. La pestaña de
estructura salarial del puesto (Inc 34) no cambia: muestra el puesto, no a la persona.

Hay que comunicarlo a la sesión que diseña el Inc 35 antes de que construya.

## 10. Casos que deben pasar

Categoría con base 800.000 y global 1.000.000 en la escala anterior; escala nueva con 5 % y «aplica salario global»
(base 840.000, global 1.050.000).

| Persona | Antes | Resultado | Después |
| --- | --- | --- | --- |
| Compuesto, pluses por 100.000 | 900.000 | `Aumento` | base 840.000, sigue en Compuesto (940.000) |
| Compuesto, pluses por 220.000 | 1.020.000 | `AumentoConTraslado` | Global 1.050.000, pluses cerrados |
| Compuesto, pluses por 300.000 | 1.100.000 | `Congelado` | base 800.000, sigue en Compuesto |
| Global | 1.000.000 | `Aumento` | Global 1.050.000 |

Además:

- Antes de aplicarse la acción, `ISalarioReconocido` devuelve el monto anterior; después, el nuevo desde `rige_desde`.
- Generar dos veces no duplica. Una falla al generar no revierte la aprobación.
- Quien envía a firmar no puede aprobar. Un usuario sin `planilla.ver` ve la acción en el índice sin ningún monto.
- Aislamiento: otra institución no ve acciones ni salarios reconocidos.
- Persona nombrada después de la fecha de aplicación: sin acción, cobra con la escala vigente a su ingreso.

## 11. Decisiones mías (revisables)

1. Los montos viven en `planilla`, no en la acción; el PDF sí los lleva y se archiva como confidencial.
2. La escala inicial no genera acciones.
3. Un aviso por generación, no uno por acción.
4. El traslado deja el perfil Global y el cierre de pluses ya aprobados, sin segundo control: la cadena de firma de
   la acción es ese control.
5. Persona con la acción de una escala anterior aún sin aplicar: no se le genera la nueva hasta resolver la anterior.
6. Compuesto igual al global cuenta como traslado, no como congelado.
7. Este incremento se numera 38 (36 y 37 ya están asignados).
8. El salario reconocido se busca por persona y categoría, no por nombramiento (§7.1).
9. Enviar a firmar y recibir el aviso exigen `planilla.calcular`.
10. Ni el remitente ni la persona destinataria firman la acción; no se salta el paso, se bloquea el envío.
11. Sin proceso diario: «Generar acciones» es repetible y el reporte de datos faltantes avisa.

## 11 bis. Resuelto con el usuario (30 de diciembre de 2026)

1. **El salario global de una categoría de salario compuesto va en la escala** (decisión del usuario). Ver §6.3.
2. **Pluses en el traslado** (mi propuesta, pendiente de su aval): para decidir se suman todos los componentes de la
   persona; al trasladar se cierran los que su concepto no permite con salario global
   (`ConceptoVersion.PermiteSalarioGlobal = false`); los compatibles siguen.
3. **La persona ve su propia resolución salarial una vez aprobada** (decisión del usuario). Ver §8.
4. **Los puntos de carrera se valoran con el valor del punto vigente en la fecha de aplicación de la escala**
   (decisión del usuario). Ver §7.2.

## 11 ter. Resuelto con el usuario (31 de diciembre de 2026)

1. **Un cambio de categoría posterior al `rige_desde` del aumento no lo anula** (decisión del usuario; resuelve la
   decisión abierta I2 / M-5 de la revisión final). La persona conserva el tramo ganado [`rige_desde`, día anterior al
   cambio]; desde el cambio rige la categoría nueva. Un cambio con fecha igual o anterior a `rige_desde` sigue anulando la
   acción. Mecanismo: sin cambio de esquema; el fin del tramo se deriva al leer, del historial de nombramientos (fin de la
   permanencia en la categoría). Ver §7.1, §7.3 y §9.
2. **Traslado a Global con cambio de categoría posterior: se acota al tramo ganado** (decisión del usuario, 31 de
   diciembre de 2026, opción a; reemplaza la falla cerrada provisional). Perfil Global y cierre de pluses solo en
   [`rige_desde`, fin); desde fin, continuación del perfil anterior y de los pluses cerrados; conflictos sin pisar y con
   constancia. Ver §6.2 y §7.3.
3. **Categoría que no se puede establecer: ni se anula ni se acota** (N-1). La categoría de cada tramo se lee de la plaza
   actual, y la plaza puede editarse en sitio. La de un nombramiento es confiable si la plaza tiene categoría y no hay en
   `movimiento_plaza` una `Reclasificacion` o un `CambioPresupuesto` registrado (`fecha_creacion`) después de crearse el
   nombramiento. Cuenta cualquiera de esos movimientos, aunque no cambie la categoría. Anular es irreversible, así que la
   duda se resuelve sin escribir: la fila y el Global quedan como están, con una bitácora por acción y código (ids, sin
   montos), y Recursos Humanos lo regulariza a mano. En un traslado, el aviso `traslado_global_otra_categoria` sigue
   mientras el Global rija y la persona no esté en esa categoría.
   - `accion_personal_salario_no_revertido`: `categoria_no_determinada` (el nombramiento en rige no tiene plaza o su plaza
     no tiene categoría) o `categoria_de_plaza_cambiada` (su plaza cambió después de crearse, o es el mismo nombramiento
     con que se aplicó la fila).
   - `accion_personal_traslado_no_acotado` (en el barrido y al aplicar): `categoria_sucesora_no_determinada` o
     `categoria_de_plaza_sucesora_cambiada` (nombramiento que empieza en fin), o `categoria_de_plaza_cambiada` (el de rige,
     si no es aquel con el que se aplicó la fila; a ese no se le cuestiona, porque la aplicación ya comprobó su categoría).

   Residuales: (a) una fila omitida no se reintenta con otro criterio: mientras la duda exista, un cambio de categoría real
   posterior tampoco la acota; (b) si la plaza editada es la de un nombramiento **intermedio** de la permanencia (ni el de
   rige ni el sucesor), el fin derivado puede no ser el real; (c) si la plaza reclasificada en sitio queda en la misma
   categoría de la fila, la permanencia parece continuar y no se revierte ni acota; (d) una edición de la plaza por SQL
   directo no deja `movimiento_plaza` y no se detecta; (e) el orden se decide por hora de registro: un cambio de plaza que
   se registra a la vez que el nombramiento, y se confirma después, puede no detectarse.
4. **Decisión cerrada (1 de enero de 2027) — acción ya aplicada y cambio de categoría con fecha igual o anterior a
   `rige_desde`: se revierte.** No se puede «acotar a cero» (el Global no admite `vigente_hasta = vigente_desde`), así que
   el usuario autorizó la opción mínima con migración (`Inc38PerfilPagoAnulado`): el Global del traslado pasa a `Anulado`
   (con motivo, sin montos), el perfil anterior y los pluses cerrados vuelven a regir desde `rige_desde`, y la fila de
   salario se anula con motivo propio; la acción queda Aprobada. Regla nueva: **un perfil de pago aprobado solo se anula
   por reversión de traslado**. Un aumento simple (o `SinCambio`/`Congelado`) ya aplicado también queda anulado con
   motivo. El reingreso en otra categoría tras un hueco sigue sin revertirse (solo aviso). Ver §6.2 y §7.3.
5. **Límites de la reversión (revisión de b98ca35, M-3):** (a) un traslado ya acotado (`restituido_desde` fijado) no es
   candidato: un cambio retroactivo posterior con fecha ≤ rige no lo revierte; (b) X → Y → X entrado retroactivamente:
   el traslado de la escala 1 se revierte, pero una fila aplicada de la escala 2 con esquema nuevo Global para la segunda
   estadía en X sigue viva con un perfil Compuesto. Ambos quedan para regularización manual por Recursos Humanos.

## 12. Lo que queda al constructor

- Cómo se identifica al proponente entre la generación y el envío.
- La forma exacta de leer la carrera vigente desde las novedades aprobadas.
- El orden de bloqueos al aplicar. Resuelto en la construcción: acción → persona → fila de salario reconocido →
  componentes → perfil (§7.4), con el candado por persona de `ReglaSalarioGlobal.BloquearPersonaAsync`.
- El tamaño de lote al generar y al enviar.
