# Despliegue — Incremento 8: Autoservicio del funcionario (Mi expediente)

**Rama:** `feat/gente360-inc8-autoservicio` · **Base:** `main`
**Alcance:** autoservicio de **lectura** del expediente propio + registrar atestados propios + actualizar
datos de contacto + descargar documentos propios, unificado en el portal **"Lo mío"**.

## 1. Qué incluye

- **Backend** (endpoints `/me/*`, todos **solo auth** — la autoridad es la persona ligada al usuario;
  409 si el usuario no tiene persona ligada):
  - Lecturas: `GET /me/persona`, `/me/expediente`, `/me/nombramientos`, `/me/antiguedad`,
    `/me/documentos` (solo `Confidencialidad = normal`).
  - `PUT /me/persona/contacto` (actualiza **solo** Correo/Telefono/Direccion; con bitácora).
  - Atestados propios: `GET /me/atestados`, `POST /me/atestados/{tipo}` (nace Pendiente, va a la bandeja
    de verificación de RH), `PUT /me/atestados/{tipo}/{aid}` y `POST .../reenviar` (solo los propios y
    solo en estado RequiereSubsanación).
  - Descarga: `GET /me/documentos/{docId}` (propio + `normal`) y, cerrando un hueco general,
    `GET /personas/{id}/documentos/{docId}` para RH (gated `personas.ver` + población).
- **Frontend**: `core/api/autoservicio.api.ts`; portal **"Lo mío"** (`features/portal`) con tarjeta de
  Mi expediente; pantalla **Mi expediente** (`features/mi-expediente`, ruta `/mi-expediente`,
  solo auth) con datos+contacto, nombramientos, antigüedad, atestados (alta + editar/reenviar en
  subsanación) y documentos (descargar); ítem de menú "Mi expediente" en el grupo Autoservicio.

## 2. Base de datos

- **SIN migración.** No hay cambios de esquema ni permisos nuevos. Nada que aplicar ni sembrar.

## 3. Prerrequisito operativo (IMPORTANTE)

- Cada funcionario debe tener su **usuario ligado a su persona** (`usuario.persona_id`). Hoy se liga
  por RH (`PUT /usuarios/{id}/persona`, Inc 1.2) o por la semilla demo. **Sin liga, todo `/me/*`
  responde 409** con el aviso "Tu usuario no está ligado a un funcionario", y la pantalla Mi expediente
  muestra ese aviso en vez de las secciones. Un flujo de invitación/onboarding masivo es follow-up.

## 4. Reinicio

- Reconstruir y reiniciar la API (detener el proceso que bloquee el `bin` antes de compilar).
- Desplegar el frontend (`ng build` de producción; sin errores de CSS por componente).

## 5. Verificación

- Con un usuario **ligado** a una persona: entrar a **Mi expediente** (menú Autoservicio) → ver datos,
  nombramientos, antigüedad, atestados y documentos propios; actualizar un dato de contacto (guarda y
  refresca); registrar un atestado (queda Pendiente y aparece en la bandeja de RH); descargar un
  documento `normal`.
- `GET /me/persona` con un usuario **sin** persona ligada → **409** (aviso en la UI).
- `GET /me/documentos` no lista documentos `confidencial`/`reservado`.

## 6. Rulings a confirmar con IFAM

1. **Documentos en autoservicio = solo `normal`** (confidencial/reservado ocultos al funcionario).
2. **Contacto editable = Correo/Teléfono/Dirección** (contactos de emergencia y beneficiarios se
   muestran pero no se editan en v1).
3. **Cambio de contacto directo** (con bitácora), sin aprobación de RH.
4. **Autoservicio = "lo mío"**; la vista de jefatura/equipo (acotada por población) es otro incremento.

## 7. Rollback

- Todo es aditivo (endpoints + UI, sin migración). Para ocultar el módulo: retirar la ruta
  `/mi-expediente` y el ítem de menú; los endpoints `/me/*` quedan inertes sin frontend que los use.
