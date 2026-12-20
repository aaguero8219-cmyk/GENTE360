# Inc 22 — Step-up en aprobaciones (diseño)

> Programa Expediente 360. Consolida el requisito #3 del usuario ("Toda aprobación debe
> exigir clave del usuario o firma electrónica") con el mapeo real del código
> (exploración 2026-12-20). Insumo roadmap:
> `docs/estudios/2026-12-19-expediente-360-programa-roadmap.md` (V5, Inc 22, R5).

## Intención y porqué

Hoy cualquier aprobación en Gente360 se resuelve con un solo clic autenticado por JWT: basta
la sesión abierta. El usuario exige que **toda aprobación** re-verifique la identidad del
aprobador en el momento del acto — "clave del usuario o firma electrónica" — para que una
sesión olvidada abierta no pueda aprobar nombramientos, vacaciones, horas extra, permisos ni
verificar atestados, y para dejar **traza auditable del método** usado.

## Alcance (goals)

- Un **gate de step-up reutilizable** que cada handler de aprobación invoca justo antes de
  escribir el cambio de estado: exige re-verificación por **clave** (contraseña del usuario)
  o, si la institución lo habilita, **TOTP** (código del autenticador ya existente).
- **Configuración por institución** del método exigido (`Clave` | `ClaveOTotp`), con default
  seguro que ya cumple el requisito sin configuración previa.
- **Bitácora** de cada step-up: `stepup_confirmado` (con el método) y `stepup_fallido`.
- Cobertura del gate en **los 8 puntos de aprobación** reales: acciones de personal,
  actualizaciones de datos, asistencia, horas extra, permisos, vacaciones individuales,
  vacaciones colectivas y verificación de atestados.
- Frontend: diálogo único que pide la credencial y la adjunta a cada aprobación/rechazo que
  la requiera, reutilizado por todas las bandejas.

## No-goals / anti-goals

- **No** se añade RUBRICA (firma documental asíncrona) como método de step-up a los tipos que
  hoy no la tienen (vacaciones, permisos, HE, atestados, actualizaciones, asistencia). Ver R-D3.
- **No** se toca el flujo de acciones de personal `EnFirma` (ahí la firma RUBRICA YA es la
  aprobación; el gate clave/TOTP queda exento en esa rama). Ver R-D5.
- **No** se implementa el enrutamiento por organigrama (quién aprueba) — eso es Inc 21,
  diferido. El gate es ortogonal: verifica identidad, no decide elegibilidad.
- **No** se añade un modo `Totp`-solo en v1 (riesgo de bloqueo para aprobadores sin MFA). Ver R-D4.
- **No** se usa 401 en ningún fallo (el front cierra sesión ante 401 fuera de `/auth`).

## Constraints (del repo)

- .NET 10 Minimal API; cada `/aprobar` es `.RequireAuthorization()` y hace su propia
  autorización dentro del handler (no hay filtro común).
- PostgreSQL con RLS por `app.institucion_id`; tablas con `institucion_id` llevan política
  `aislamiento_institucion` por SQL crudo dentro de la migración (patrón `ParametrosHoraExtra`).
- Migraciones EF (no EnsureCreated); el snapshot acumulativo es la autoridad.
- Encoding: strings C# y templates Angular (backticks) sin tildes/ñ literales → `\u00XX`;
  `.md`/`.json` con tildes reales.
- Contraseña: `HashContrasena.Verificar(clave, hash)` (BCrypt). TOTP: `TotpServicio.Verificar(
  secretoDescifrado, codigo, ultimoStep, out step)` con anti-replay (persistir `TotpUltimoStep`
  atómicamente). Secreto TOTP cifrado con `IProtectorSecretos`.
- Bitácora: `IBitacoraServicio.Registrar(accion, entidad, entidadId, detalleJson?, ct)` (4º
  parámetro es JSON libre; no hay `valorNuevo` ni metadata estructurada). Las acciones nuevas
  **no** deben terminar en `_rechazada` ni colisionar con el mapeo de `GeneradorEventos`.
- Límite CSS 8 KB error / 4 KB warn por componente (angular.json de Gente360).

## Enfoques considerados

**(A) `IEndpointFilter` por ruta.** Un filtro `.AddEndpointFilter<StepUpFilter>()` en cada
ruta de aprobación. Corre **antes** del handler, por lo que verificaría step-up incluso antes
de saber si el actor es aprobador (reta a no-aprobadores), y no distingue fácilmente la rama
`EnFirma` de acciones. Descartado por el orden: el filtro no ve el estado de la entidad.

**(B) Servicio-gate llamado dentro del handler (elegido).** `IVerificadorStepUp.VerificarAsync(
http, actor, inst, entidad, entidadId, ct)` invocado dentro de cada handler, **después** de la
elegibilidad y **antes** del write. Permite: correr autorización barata primero, exentar la
rama `EnFirma` de acciones, y leer la credencial de forma uniforme por headers. Es lo que la
estructura del código permite de forma más limpia (cada handler ya carga el actor y conoce
`inst`). Toca los mismos 8 sitios que tocaría el filtro.

**(C) Re-arquitectura a un `IAprobable` común + servicio único de aprobación.** Unificaría los
8 flujos heterogéneos bajo una abstracción con step-up incorporado. Correcto a largo plazo pero
desestabiliza 8 repos/endpoints probados; fuera de alcance de este incremento.

**Elegido: (B).**

## Decisiones (rulings)

- **R-D1 Gate como servicio dentro del handler** (no filtro). Firma:
  `Task<IResult?> VerificarAsync(HttpContext http, Usuario actor, long inst, string entidad,
  long entidadId, CancellationToken ct)` — devuelve `null` si pasa, o un `IResult` 400/403 si
  falla (y registra la bitácora). *Costo si mal*: 8 inserciones de una línea; reversible.
- **R-D2 Credencial por headers**, uniforme e independiente del body de cada endpoint:
  `X-StepUp-Metodo` ∈ {`clave`, `totp`} y `X-StepUp-Codigo` (la contraseña o el código TOTP).
  *Costo si mal*: headers menos convencionales que un campo en body; evita reescribir los
  contratos de 8 endpoints heterogéneos (varios `/aprobar` hoy no tienen body).
- **R-D3 Métodos v1 = clave y TOTP; RUBRICA NO se extiende.** El requisito #3 dice "clave del
  usuario **o** firma electrónica": el step-up por **clave** disponible en TODA aprobación ya
  satisface el "o". TOTP es un refuerzo para usuarios con MFA. RUBRICA (firma) ya existe donde
  corresponde formalmente: la resolución de **acciones de personal**. Extender RUBRICA (flujo
  asíncrono de paquete + callback) a vacaciones/permisos/HE/atestados es otro incremento.
  *Costo si mal*: si el usuario quiere firma RUBRICA obligatoria también en esos tipos, es un
  Inc posterior; se señala explícitamente en el PR para su veto.
- **R-D4 Config por institución = tabla tipada `ParametrosStepUp`** (patrón `ParametrosHoraExtra`:
  una fila por institución, RLS, default efímero sin sembrado, `PUT` admin, guardado auditado).
  Campo `Modo` ∈ {`Clave`, `ClaveOTotp`}; **default efímero = `Clave`** (el requisito #3 se
  cumple sin configurar nada). Sin modo "desactivado" ni "Totp-solo" en v1. *Costo si mal*: una
  institución que quiera apagar el step-up debe esperar a una opción futura; coincide con el
  requisito explícito de obligatoriedad.
- **R-D5 Exención de acciones `EnFirma`.** En `POST /acciones-personal/{id}/aprobar`, la rama
  `EstadoSolicitudAccion.EnFirma` (que ya devuelve 409 con `urlFirma`) **no** pasa por el gate
  clave/TOTP: la firma digital RUBRICA ya es el step-up más fuerte. El gate aplica solo a la
  rama de aprobación por clic (`AprobarAsync`). *Costo si mal*: ninguno; evita doble reto.
- **R-D6 Bitácora**: `stepup_confirmado` y `stepup_fallido`, `entidad` = tipo de la aprobación
  (p.ej. `vacaciones`, `accion_personal`, `horas_extra`, `permiso`, `atestado`, `asistencia`,
  `actualizacion`, `vacaciones_colectiva`), `entidadId` = id de la solicitud, detalle JSON
  `{ metodo, ruta }`. No terminan en `_rechazada`; verificado que no colisionan con
  `GeneradorEventos`. Vía `IBitacoraServicio` (fuera de la transacción del write; aceptable para
  auditoría). Las filas `*_aprobada` existentes siguen siendo el registro de la aprobación; estas
  son el registro del método. *Costo si mal*: una fila de bitácora extra por aprobación.
- **R-D7 Rechazos NO exigen step-up en v1.** El requisito es sobre *aprobaciones*. Rechazar
  (`/rechazar`) y anular no cambian el expediente a favor; se dejan fuera del gate para no
  introducir fricción donde el requisito no la pide. *Costo si mal*: si el usuario quiere
  step-up también al rechazar, es una línea por endpoint; se señala en el PR.
- **R-D8 Anti-replay TOTP**: el gate, al aceptar un TOTP, avanza `TotpUltimoStep` con el mismo
  `ExecuteUpdateAsync` atómico de `POST /auth/mfa` (un código vale una vez por ventana). *Costo
  si mal*: un aprobador que recién hizo login con MFA debe esperar el siguiente código para
  aprobar por TOTP en la misma ventana; puede usar clave. Documentado.

## Modelo de datos

Nueva entidad `Dominio/Seguridad/ParametrosStepUp.cs`:

```csharp
public sealed class ParametrosStepUp {
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public ModoStepUp Modo { get; set; } = ModoStepUp.Clave;
}
public enum ModoStepUp { Clave, ClaveOTotp }
```

- Tabla `parametros_step_up` con `institucion_id` NOT NULL, único por `institucion_id`, RLS
  `aislamiento_institucion` por SQL crudo en la migración. Sin sembrado: el repositorio devuelve
  una fila efímera `Modo=Clave` cuando no existe (patrón `ObtenerOEfimeroAsync`).
- `ModoStepUp` persistido como texto (`HasConversion<string>()`).

## API

- `GET /aprobaciones/config/step-up` → `{ modo }` (lectura autenticada; admin para ver/editar,
  alinear con `/horas-extra/config/parametros`). `.RequiereAdminInstitucion()`.
- `PUT /aprobaciones/config/step-up` `{ modo }` → persiste y audita `parametros_step_up_guardado`.
- Los 8 endpoints de aprobación no cambian su ruta ni su body; leen los headers `X-StepUp-*`.
- Fallos del gate: **400** `step_up_requerido` (falta credencial o método inválido), **400**
  `step_up_invalido` (clave/TOTP incorrecto), **403** `step_up_mfa_no_habilitado` (modo exige
  TOTP y el usuario no tiene MFA y no envió clave). Nunca 401.

## Comportamiento del gate (`VerificadorStepUp`)

1. Leer `ParametrosStepUp` de la institución (`ObtenerOEfimeroAsync`).
2. Leer `X-StepUp-Metodo` / `X-StepUp-Codigo`. Sin header → 400 `step_up_requerido`.
3. Si `metodo=clave`: `HashContrasena.Verificar(codigo, actor.ContrasenaHash)`. OK → continuar.
4. Si `metodo=totp`: solo válido si `Modo=ClaveOTotp`. Requiere `actor.MfaHabilitado`,
   `TotpServicio.Verificar(protector.Descifrar(actor.TotpSecret), codigo, actor.TotpUltimoStep,
   out step)` y avance atómico de `TotpUltimoStep` (`ExecuteUpdateAsync`, filas==1).
5. Éxito → `bitacora.Registrar("stepup_confirmado", entidad, id, {metodo,ruta})`, devolver null.
6. Fallo → `bitacora.Registrar("stepup_fallido", entidad, id, {metodo,ruta})`, devolver el
   `Results.Problem` 400/403 correspondiente.
7. Rate limiting: reutilizar la política `mfa` (`RequireRateLimiting`) en los endpoints de
   aprobación sería invasivo; en v1 el gate NO añade rate-limit propio (los endpoints ya están
   autenticados y la credencial se verifica contra el actor). *Nota de revisión*: fuerza bruta de
   clave vía aprobación está acotada por el JWT + la elegibilidad por aprobación concreta.

## Frontend

- Servicio `step-up.service.ts` + componente `step-up-dialog` (standalone, signals): pide método
  (clave/TOTP según `GET .../config/step-up`) y código; devuelve los headers.
- Helper `aprobarConStepUp(url, body?)` en `ApiService` (o un wrapper) que abre el diálogo, toma
  la credencial y hace el POST con los headers `X-StepUp-*`; en 400 `step_up_invalido` re-pregunta.
- Reutilizado por las bandejas: vacaciones, permisos, acciones de personal (rama no-firma),
  horas extra, atestados (verificar), actualizaciones, asistencia, vacaciones colectivas.
- Config UI: en administración, pantalla para fijar `Modo` (sección de parametrización).

## Review Focus (entradas que ningún test de tarea ejercita y que más duelen)

- **Credencial ausente o método no soportado** → 400 `step_up_requerido`, nunca 401, nunca el
  write. (Test en la tarea del gate.)
- **TOTP reusado dentro de la misma ventana** (anti-replay) → segundo intento 400. (Tarea TOTP.)
- **Modo=Clave y el usuario envía `metodo=totp`** → rechazado (TOTP no permitido en modo Clave).
- **Acción en `EnFirma`** → el gate no se aplica; sigue devolviendo 409 `urlFirma`. (Tarea acciones.)
- **Aprobador sin `ContrasenaHash` real** (usuarios sembrados con "x") → el seed de test debe
  fijar hash real; un hash inválido nunca debe "pasar" como válido (`Verificar` devuelve false).

## Estrategia de pruebas

- Los tests de aprobación usan el factory de **header-auth** (`FabricaApi` + `DatosTenant`), que
  hoy siembra `ContrasenaHash="x"`. El gate verifica contra el **actor cargado de BD**,
  independiente de cómo se autenticó la petición → basta extender el seed de usuario para fijar
  `ContrasenaHash = HashContrasena.Hash(clave)` y, para TOTP, `TotpSecret = protector.Cifrar(
  secreto)` + `MfaHabilitado=true`, obteniendo el protector del factory bajo prueba.
- Añadir overload `DatosTenant.Usuario(..., string? clave = null, string? totpSecretoBase32 = null)`.
- Cada endpoint de aprobación gana al menos un test: aprueba con header de clave válido (200),
  falla sin header (400), falla con clave incorrecta (400). Acciones añade: `EnFirma` ignora el
  gate (sigue 409). TOTP: un test de modo `ClaveOTotp` que aprueba con código válido y rechaza su
  reuso.
- Suite completa (Testcontainers Postgres) verde como finish-gate.

## Lo que queda al implementador

- Idiomas C#/Angular del repo, nombres de DTO internos de cada endpoint, estilo de los tests
  existentes (`AccionesPersonalAprobacionTests`, `VacacionesAprobacionTests`, etc.).
- La disposición visual exacta del diálogo de step-up dentro de la estética Gente 360.
