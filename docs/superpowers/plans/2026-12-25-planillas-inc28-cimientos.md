# Planillas, Inc 28: Cimientos — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dejar en Gente 360 un módulo de planillas activable, con acceso salarial protegido, parámetros legales con vigencia y conceptos versionados. No calcula ni paga.

**Architecture:** Esquema PostgreSQL `planilla` con `PlanillasDbContext` y migraciones propias. El acceso a recursos reservados exige dos condiciones: el permiso en un rol y la confirmación de una persona custodia. Los parámetros y conceptos se proponen y los aprueba otra persona; la base de datos impide traslapes y cambios posteriores.

**Tech Stack:** .NET 10 Minimal API, EF Core 10 + Npgsql/PostgreSQL con RLS nativa, Angular 22, xUnit + Testcontainers (`postgres:17-alpine`), Vitest.

**Spec:** `docs/superpowers/specs/2026-12-25-planillas-entrega1-design.md`

**Base:** `main@55000f9` (con el Inc 26 integrado). Rama `feat/planillas-inc28`, worktree `.worktrees/planillas-inc28`.

**Historias:** HU-PLA-01, 02, 04, 55, 56, 58 y 60. La cobertura exacta está al final.

---

## Global Constraints

- **Multi-tenant:** toda tabla con `institucion_id` lleva `ENABLE ROW LEVEL SECURITY`, la política `aislamiento_institucion` y `GRANT` a `gente360_app`. Además, cada consulta filtra por `ctx.InstitucionId!.Value`.
- **Sin DELETE:** ninguna tabla del esquema `planilla` otorga `DELETE` a `gente360_app`.
- **Migraciones EF Core**, nunca `EnsureCreated`.
- **Dos contextos:** desde este incremento, **todo** comando `dotnet ef` lleva `--context`. Sin él, EF falla porque encuentra dos contextos.
- **Una conexión a la vez:** nunca abrir una consulta de un contexto con una transacción abierta en el otro. Las pruebas usan `MaxPoolSize = 1` y se bloquearían.
- **Encoding:** en literales C# y templates Angular entre backticks, usar `\uXXXX`. En `.md`, `.json` y comentarios sí van tildes.
- **Angular 22:** standalone, signals, `@if`/`@for`, OnPush. Nunca `[(ngModel)]`.
- **Bitácora:** toda mutación se registra después del commit con `IBitacoraServicio.Registrar`. Nunca lleva montos salariales, cuentas ni datos judiciales.
- **Fechas y dinero:** `DateOnly`, `decimal` e `IReloj.HoyCR()`. Nunca `double` ni `DateTime.Now`. En JSON, tasas y montos viajan como texto con punto decimal.
- **Valores legales:** ninguno en el código. Se cargan como propuestos y los aprueba otra persona.
- **Producción:** no sembrar personas custodias, roles ni aprobaciones.

## Review Focus

1. **Escalamiento de acceso.** Ninguna combinación de crear rol, editar rol, asignar rol, crear usuario o restablecer clave debe dar acceso a `planilla` sin una persona custodia.
2. **Regresión de autorización.** La administración de institución y de plataforma conserva todo lo que ya podía hacer fuera de `planilla`.
3. **Fuga entre instituciones** en los dos esquemas.
4. **Inmutabilidad.** Un registro aprobado solo admite cerrar su vigencia, incluso ante SQL directo.
5. **Operación existente.** Los ocho módulos actuales no se bloquean en este incremento.

## Orden y dependencias

`T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → T9`. T2 y T3 forman una sola unidad de seguridad: no se integran por separado. El diseño listaba la activación antes de la custodia; aquí va después, porque activar exige designar a las personas custodias.

## Preparación

- [ ] `git fetch origin` y crear el worktree: `git worktree add .worktrees/planillas-inc28 -b feat/planillas-inc28 55000f9`.
- [ ] Ejecutar la batería completa antes de cambiar nada (`dotnet test backend` y `npx ng test --watch=false` en `frontend`). Anotar el total de pruebas: es la referencia de la regresión.

---

## Task 1: Esquema, contexto y prueba de no fuga

**Files:**
- Create: `backend/src/Gente360.Infraestructura/Persistencia/PlanillasDbContext.cs`, `PlanillasDbContextFactory.cs`
- Create: `backend/src/Gente360.Infraestructura/Migraciones/Planillas/<ts>_Inc28EsquemaPlanilla.cs`
- Modify: `backend/src/Gente360.Api/Program.cs`, `backend/tests/Gente360.Pruebas/Integracion/PostgresFixture.cs`, `NoFugaTests.cs`
- Create: `docs/despliegue-inc28.md`
- Test: `backend/tests/Gente360.Pruebas/Planillas/EsquemaPlanillaTests.cs`

**Interfaces:**
- Produces: `PlanillasDbContext`; función SQL `planilla.proteger_aprobado()`; `PostgresFixture.CrearPlanillasApp(IContextoInstitucion)`.

- [ ] **Step 1: Pruebas que fallan.** `Esquema_planilla_existe_y_la_app_puede_usarlo`, `App_no_puede_crear_objetos_en_planilla`, `Migrar_dos_veces_no_falla`. En `NoFugaTests`, cambiar el censo para recorrer `public` y `planilla`:

```csharp
@"SELECT c.table_schema, c.table_name FROM information_schema.columns c
  JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
  WHERE c.table_schema IN ('public', 'planilla') AND c.column_name = 'institucion_id' AND t.table_type = 'BASE TABLE'
  ORDER BY 1, 2"
```

  Las tablas de `planilla` se nombran `planilla.<tabla>` en `TablasSinSembrar`. La comprobación de `relrowsecurity` y el conteo deben usar el esquema de cada fila, no `public` fijo.

- [ ] **Step 2: Ejecutar y ver que fallan:** `dotnet test backend --filter "EsquemaPlanilla|NoFuga"`.
- [ ] **Step 3: Implementar el contexto.**

```csharp
public class PlanillasDbContext(DbContextOptions<PlanillasDbContext> options) : DbContext(options)
{
    public const string Esquema = "planilla";
    public const string TablaHistorial = "__ef_migrations_planillas";

    protected override void OnModelCreating(ModelBuilder mb) => mb.HasDefaultSchema(Esquema);
}
```

  Registro en `Program.cs`, junto al contexto actual y con el **mismo interceptor**:

```csharp
builder.Services.AddDbContext<PlanillasDbContext>((sp, o) => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Gente360"),
        n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema))
    .AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>()));
```

  La fábrica de diseño y `PostgresFixture` repiten `MigrationsHistoryTable`; si difieren, EF volvería a aplicar migraciones.

- [ ] **Step 4: Crear la migración** y agregar el SQL:

```bash
dotnet ef migrations add Inc28EsquemaPlanilla --context PlanillasDbContext \
  --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura \
  --output-dir Migraciones/Planillas
```

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE SCHEMA IF NOT EXISTS planilla;
GRANT USAGE ON SCHEMA planilla TO gente360_app;

CREATE FUNCTION planilla.proteger_aprobado() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.estado <> 'Aprobado' THEN RETURN NEW; END IF;
    IF OLD.vigente_hasta IS NULL AND NEW.vigente_hasta IS NOT NULL
       AND (to_jsonb(NEW) - 'vigente_hasta') = (to_jsonb(OLD) - 'vigente_hasta') THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'registro aprobado: solo se puede cerrar su vigencia' USING ERRCODE = 'check_violation';
END $$;
```

  `Down` elimina la función, no el esquema: allí vive el historial de migraciones.

- [ ] **Step 5: `PostgresFixture`** migra primero `Gente360DbContext`, porque crea el rol `gente360_app`, y después `PlanillasDbContext`.
- [ ] **Step 6: `docs/despliegue-inc28.md`.** Dos comandos, en este orden: `dotnet ef database update --context Gente360DbContext …` y `dotnet ef database update --context PlanillasDbContext …`. Advertir que las guías anteriores necesitan `--context`.
- [ ] **Step 7: Ejecutar; pasan.** Commit `feat(planillas): esquema, contexto y censo de no fuga (Inc28EsquemaPlanilla)`.

---

## Task 2: Recursos reservados en la autorización

Hoy `AutorizacionServicio.Puede` aprueba todo a `EsAdmin` y a la plataforma. Esta tarea retira esa excepción **solo** para los recursos reservados.

**Files:**
- Create: `backend/src/Gente360.Dominio/Seguridad/RecursosReservados.cs`, `AccesoReservado.cs`, `CustodioAcceso.cs`
- Modify: `Dominio/Seguridad/Usuario.cs`, `Infraestructura/Seguridad/AutorizacionServicio.cs`, `PermisosEfectivos.cs`, `Infraestructura/Persistencia/Gente360DbContext.cs`
- Modify (cargar accesos): `Api/Seguridad/ActorHelper.cs:19`, `Api/Endpoints/AutenticacionEndpoints.cs:52` y `:77`, `CuentaEndpoints.cs:24`
- Create: `Infraestructura/Migraciones/<ts>_Inc28AccesosReservados.cs` (contexto `Gente360DbContext`)
- Modify: `frontend/src/app/core/auth/autorizacion.ts`
- Test: `backend/tests/Gente360.Pruebas/Unidad/AutorizacionReservadaTests.cs`, `frontend/src/app/core/auth/autorizacion.spec.ts`

**Interfaces:**
- Produces: `RecursosReservados.Es(string)`, `AccesoReservado`, `CustodioAcceso`, `Usuario.AccesosReservados`; permisos `planilla.ver|calcular|configurar|revisar`.

**Ubicación:** estas dos tablas quedan en `public`, porque son seguridad general y las usarán después `judicial`, `dietas` y `viaticos`.

- [ ] **Step 1: Pruebas unitarias que fallan.** Cubren la tabla completa:

| Usuario | Permiso en rol | Confirmado | `Puede("planilla","ver")` |
| --- | --- | --- | --- |
| Rol `EsAdmin` | No | No | `false` |
| Rol `EsAdmin` | No | Sí | `false` |
| Rol común | Sí | No | `false` |
| Rol común | Sí | Sí | `true` |
| Rol común | Sí | Suspendido | `false` |
| Rol común, otra acción confirmada | Sí | Solo `calcular` | `false` |
| Plataforma | — | — | `false` |
| Rol común, otra institución | Sí | Sí | `false` |

  Agregar `Admin_conserva_bypass_en_recursos_no_reservados` y `PermisosEfectivos_admin_devuelve_asterisco_mas_reservados_confirmados`. `AutorizacionTests` existente debe seguir verde **sin modificarse**.

- [ ] **Step 2: Implementar.**

```csharp
/// <summary>Recursos a los que NO aplica el bypass de administracion: exigen permiso explicito y confirmacion de custodia.</summary>
public static class RecursosReservados
{
    public const string Planilla = "planilla";
    private static readonly HashSet<string> _todos = new(StringComparer.Ordinal) { Planilla };
    public static bool Es(string recurso) => _todos.Contains(recurso);
}
```

```csharp
// AutorizacionServicio.Puede: justo despues de comprobar Activo y ANTES del bypass de plataforma.
if (RecursosReservados.Es(recurso)) return PuedeReservado(usuario, recurso, accion, institucionId);

private static bool PuedeReservado(Usuario u, string recurso, string accion, long? institucionId)
{
    if (u.InstitucionId is not { } inst || (institucionId ?? inst) != inst) return false;
    var enRol = u.Roles.Select(r => r.Rol)
        .Where(r => r.InstitucionId == inst && r.Activo)
        .Any(r => r.Permisos.Any(p => p.Permiso.Recurso == recurso && p.Permiso.Accion == accion));
    return enRol && u.AccesosReservados.Any(a => a.InstitucionId == inst
        && a.Estado == EstadoAccesoReservado.Confirmado && a.Recurso == recurso && a.Accion == accion);
}
```

  Falla cerrada: si una consulta olvida cargar `AccesosReservados`, la lista está vacía y se deniega. Agregar `.Include(u => u.AccesosReservados)` en los cuatro puntos indicados.

  `PermisosEfectivos.De` usa la misma regla para los reservados. Para administración devuelve `["*", ...reservados confirmados]`; para plataforma, `["*"]`.

- [ ] **Step 3: Tablas y migración.**

| Tabla | Columnas | Restricciones |
| --- | --- | --- |
| `acceso_reservado` | `id`, `institucion_id`, `usuario_id`, `recurso`, `accion`, `estado` (`Confirmado`, `Suspendido`), `confirmado_por`, `confirmado_en`, `motivo_suspension` | Única `(institucion_id, usuario_id, recurso, accion)`; `CHECK (confirmado_por <> usuario_id)` |
| `custodio_acceso` | `id`, `institucion_id`, `usuario_id`, `recurso`, `designado_por`, `designado_en`, `retirado_en` | Índice único parcial `(institucion_id, usuario_id, recurso) WHERE retirado_en IS NULL` |

  Llevan RLS y `GRANT SELECT, INSERT, UPDATE`; `acceso_reservado` también `DELETE`, para revocar. La FK a `usuario` es simple, igual que en `usuario_rol`, porque `usuario.institucion_id` admite nulos; por eso el servicio valida que el usuario sea de la institución. Sembrar los cuatro permisos con `ON CONFLICT (recurso, accion) DO NOTHING`.

- [ ] **Step 4: Frontend.** En `tienePermiso`, `*` no cubre los reservados, y un token antiguo sin el claim tampoco los concede:

```ts
const RECURSOS_RESERVADOS = ['planilla'];

tienePermiso(permiso: string): boolean {
  const u = this.sesion.usuario();
  if (!u || u.institucionId === null) return false;
  if (RECURSOS_RESERVADOS.includes(permiso.split('.')[0])) return u.permisos?.includes(permiso) ?? false;
  if (u.permisos) return u.permisos.includes('*') || u.permisos.includes(permiso);
  return this.esAdminInstitucion();
}
```

- [ ] **Step 5: Regresión.** Ejecutar la batería **completa**; debe dar la cifra de referencia más las pruebas nuevas. Commit `feat(seguridad): recursos reservados sin bypass de administracion (Inc28AccesosReservados)`.

---

## Task 3: Custodia de accesos

La autoridad está en `Puede`, no en cada pantalla que asigna roles. Así, cualquier vía presente o futura para otorgar el permiso queda sin efecto hasta la confirmación.

**Files:**
- Create: `Dominio/Seguridad/ICustodiaAccesos.cs`, `Infraestructura/Seguridad/CustodiaAccesos.cs`, `Api/Endpoints/AccesosReservadosEndpoints.cs`
- Modify: `Api/Endpoints/RolesEndpoints.cs`, `UsuariosEndpoints.cs`, `Program.cs`
- Test: `backend/tests/Gente360.Pruebas/Planillas/CustodiaAccesosTests.cs`; ayudante `UsuarioPlanilla` en `DatosTenant`

**Interfaces:**
- Produces:

```csharp
public interface ICustodiaAccesos
{
    Task<bool> EsCustodioAsync(long inst, long usuarioId, string recurso, CancellationToken ct);
    Task<string?> ValidarCandidatoAsync(long inst, long usuarioId, CancellationToken ct); // null = apto
    Task<IReadOnlyList<AccesoPorConfirmar>> PendientesAsync(long inst, string recurso, CancellationToken ct);
    Task<ResultadoConfirmacion> ConfirmarAsync(long inst, long custodioId, long usuarioId, string recurso, string accion, CancellationToken ct);
    Task SuspenderAsync(long inst, long usuarioId, string motivo, CancellationToken ct);
    Task RevocarSinRespaldoAsync(long inst, CancellationToken ct);
}
public sealed record AccesoPorConfirmar(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion, string Rol);
public enum ResultadoConfirmacion { Confirmado, NoEsCustodio, EsPropio, SinPermisoEnRol, UsuarioInactivo }
```

- Endpoints: `GET /accesos-reservados/{recurso}`, `POST /accesos-reservados/{recurso}/confirmar`, `POST /accesos-reservados/{recurso}/revocar`.

**Reglas:**
- Una persona custodia activa no puede tener un rol `EsAdmin`, ni los permisos `roles.editar` o `usuarios.editar`. Se valida al designarla **y en cada confirmación**. Así, quien asigna nunca confirma.
- Nadie confirma su propio acceso.
- Confirmar exige reautenticación con `IVerificadorStepUp.VerificarAsync(http, actor, inst, "acceso_reservado", usuarioId, ct)`.
- Ser custodia no da acceso a planillas.
- `reset-clave` suspende los accesos del usuario. Sin esto, quien administra podría restablecer la clave de un analista e ingresar con su cuenta.
- Quitar el permiso de un rol o el rol a una persona revoca la confirmación; volver a otorgarlo exige confirmar otra vez.

- [ ] **Step 1: Pruebas que fallan.**
  - `Admin_que_se_asigna_el_permiso_sigue_recibiendo_403`
  - `Custodio_confirma_y_el_acceso_funciona`
  - `Custodio_no_confirma_su_propio_acceso`
  - `Custodio_que_recibe_rol_admin_deja_de_poder_confirmar`
  - `Confirmar_sin_reautenticacion_no_aplica`
  - `Restablecer_clave_suspende_el_acceso_confirmado`
  - `Quitar_y_devolver_el_rol_exige_nueva_confirmacion`
  - `Crear_usuario_con_rol_reservado_no_da_acceso`
  - `Custodio_no_ve_accesos_de_otra_institucion`
- [ ] **Step 2: Implementar** servicio y endpoints. En `RolesEndpoints` (`PUT` y `DELETE`) y `UsuariosEndpoints` (`PUT` y `PUT /roles`), llamar `RevocarSinRespaldoAsync` después del commit; en `reset-clave`, `SuspenderAsync` **antes** de devolver la clave temporal.
- [ ] **Step 3: Bitácora:** `acceso_reservado_confirmado`, `acceso_reservado_suspendido`, `acceso_reservado_revocado`.
- [ ] **Step 4: Ayudante de pruebas** `UsuarioPlanilla(inst, correo, params string[] acciones)`: crea rol, permiso y confirmación. Lo usan las tareas siguientes.
- [ ] **Step 5: Ejecutar; pasan.** Commit `feat(seguridad): custodia de accesos reservados`.

---

## Task 4: Activación del módulo

**Files:**
- Create: `Dominio/Instituciones/ModulosInstitucion.cs`, `Api/Seguridad/FiltroModulo.cs`, `Api/Endpoints/PlanillasEndpoints.cs`
- Modify: `Api/Endpoints/InstitucionesEndpoints.cs`, `ParametrizacionEndpoints.cs`
- Modify: `frontend/src/app/core/auth/roles.guard.ts`, `core/institucion/institucion-actual.service.ts`, `shared/layout/shell.ts`
- Test: `Planillas/ActivacionModuloTests.cs`, `roles.guard.spec.ts`, `shell.spec.ts`

**Interfaces:**
- Produces: `ModulosInstitucion.Activo(string json, string clave)`, `RouteGroupBuilder.RequiereModulo(string clave)`, `moduloGuard(clave)`; `PUT /plataforma/instituciones/{id}/modulos/planillas` con `{ activo, custodios: [correo, correo] }`; `GET /planillas/estado`.

- [ ] **Step 1: Pruebas que fallan.**
  - `Modulo_inactivo_responde_403_aunque_haya_permiso_confirmado`
  - `Activar_exige_dos_custodios_distintos_y_aptos`
  - `Activar_no_otorga_permisos_a_nadie`
  - `Institucion_no_puede_activar_ni_desactivar_planillas` (`PUT /parametrizacion/modulos`)
  - `Institucion_si_puede_cambiar_los_otros_modulos`
  - `Desactivar_conserva_datos_y_reactivar_los_muestra`
  - `Json_de_modulos_invalido_equivale_a_inactivo`
  - `Alta_de_institucion_con_planillas_en_la_lista_se_rechaza`
  - `Los_ocho_modulos_existentes_no_se_bloquean`
- [ ] **Step 2: Filtro.** Orden en el grupo: autenticación → módulo → permiso.

```csharp
public static RouteGroupBuilder RequiereModulo(this RouteGroupBuilder g, string clave) =>
    g.AddEndpointFilter(async (ctx, next) =>
    {
        var sp = ctx.HttpContext.RequestServices;
        if (sp.GetRequiredService<ContextoInstitucionPeticion>().InstitucionId is not { } inst)
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        var json = await sp.GetRequiredService<Gente360DbContext>().Instituciones.AsNoTracking()
            .Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ctx.HttpContext.RequestAborted);
        return ModulosInstitucion.Activo(json ?? "[]", clave)
            ? await next(ctx)
            : Results.Json(new { error = "El m\u00f3dulo no est\u00e1 activo para la instituci\u00f3n." }, statusCode: 403);
    });
```

- [ ] **Step 3: Activación por plataforma.** Política `PoliticaAdminPlataforma`. La sesión de plataforma no tiene institución y la RLS le devuelve cero usuarios; el endpoint llama `contexto.Establecer(id)` **antes de la primera consulta**, solo para validar y designar custodios. No devuelve datos de usuarios: ante un correo no apto, responde cuál falló y por qué regla.
- [ ] **Step 4: Protección de la lista.** `PUT /parametrizacion/modulos` compara la presencia de `planillas` antes y después; si cambia, responde 409. Los demás módulos se guardan como hoy. `POST /plataforma/instituciones` también rechaza `planillas` en la lista inicial, para que ninguna institución nazca con el módulo activo y sin custodios.
- [ ] **Step 5: Frontend.** `GrupoNav` admite `modulo?: string`; `navVisible` exige que esté en `InstitucionActualService.modulos()`. `moduloGuard` espera a que termine de cargar la institución antes de decidir; de lo contrario, al recargar la página redirigiría siempre a `/inicio`.
- [ ] **Step 6: Ejecutar; pasan.** Commit `feat(planillas): activacion por plataforma con control en servidor, rutas y menu`.

---

## Task 5: Parámetros nacionales

**Files:**
- Create: `Dominio/Planillas/Parametros/{ParametroNacional,TipoParametro,EstadoPropuesta,ValorParametro}.cs`, `IParametrosLegales.cs`
- Create: `Infraestructura/Planillas/ParametrosLegales.cs`, `Infraestructura/Notificaciones/GeneradorNormativaPlanillas.cs`
- Create: `Api/Endpoints/PlanillasNormativaEndpoints.cs`, migración `Inc28ParametroNacional` (contexto `PlanillasDbContext`)
- Modify: `CatalogoTiposNotificacion.cs`, `Api/Notificaciones/NotificacionesWorker.cs`, `CatalogoTiposNotificacionTests.cs`
- Create: `docs/planillas/planillas-parametros-nacionales-2027.json`
- Test: `Planillas/ParametroNacionalTests.cs`, `Unidad/ValorParametroTests.cs`

**Interfaces:**
- Produces: `enum TipoParametro { Tasa, Monto, Tramos }`, `enum EstadoPropuesta { Propuesto, Aprobado, Rechazado }`, `IParametrosLegales.VigenteAsync(codigo, fecha, ct)`.
- Endpoints en `/plataforma/planillas/parametros`, con `PoliticaAdminPlataforma`: `GET`, `POST`, `POST /importar`, `POST /{id}/aprobar`, `POST /{id}/rechazar`.

- [ ] **Step 1: Pruebas de validación que fallan.** `Tasa` entre 0 y 1; `Monto` no negativo; `Tramos` ordenados, continuos, iniciados en 0 y solo el último abierto. Rechazan número JSON en lugar de texto, notación científica y coma decimal.
- [ ] **Step 2: Pruebas de integración que fallan.**
  - `Proponer_exige_norma_y_vigencia`
  - `Quien_propone_no_aprueba`
  - `Aprobar_cierra_la_vigencia_anterior_en_la_misma_transaccion`
  - `Traslape_responde_409_y_no_cambia_nada`
  - `Aprobado_no_se_edita_ni_por_sql_directo`
  - `Vigente_en_31_dic_y_1_ene_devuelve_valores_distintos`
  - `Sesion_de_institucion_lee_pero_no_escribe`
  - `Importar_valida_todo_antes_de_guardar_y_no_duplica`
  - `Sin_tramos_del_anio_siguiente_alerta_desde_el_17_de_diciembre` (faltan 15 días o menos para el 1 de enero)
- [ ] **Step 3: Migración.** Después de `CreateTable`:

```sql
ALTER TABLE planilla.parametro_nacional
  ADD CONSTRAINT ck_parametro_nacional_vigencia CHECK (vigente_hasta IS NULL OR vigente_hasta > vigente_desde),
  ADD CONSTRAINT ck_parametro_nacional_dos_personas CHECK (resuelto_por IS NULL OR resuelto_por <> propuesto_por),
  ADD CONSTRAINT ex_parametro_nacional_sin_solape EXCLUDE USING gist (
    codigo WITH =, daterange(vigente_desde, vigente_hasta, '[)') WITH &&) WHERE (estado = 'Aprobado');
CREATE TRIGGER tr_parametro_nacional_aprobado BEFORE UPDATE ON planilla.parametro_nacional
  FOR EACH ROW EXECUTE FUNCTION planilla.proteger_aprobado();

-- Toda institucion lee; solo escribe una sesion SIN institucion (plataforma).
ALTER TABLE planilla.parametro_nacional ENABLE ROW LEVEL SECURITY;
CREATE POLICY lectura_general ON planilla.parametro_nacional FOR SELECT USING (true);
CREATE POLICY alta_plataforma ON planilla.parametro_nacional FOR INSERT
  WITH CHECK (NULLIF(current_setting('app.institucion_id', true), '') IS NULL);
CREATE POLICY cambio_plataforma ON planilla.parametro_nacional FOR UPDATE
  USING (NULLIF(current_setting('app.institucion_id', true), '') IS NULL);
GRANT SELECT, INSERT, UPDATE ON planilla.parametro_nacional TO gente360_app;
```

- [ ] **Step 4: Aprobar.** En una transacción: cerrar la vigencia abierta anterior con `vigente_hasta = nueva.vigente_desde`, guardar, y **después** aprobar la nueva. En el orden inverso la exclusión la rechaza. Traducir `23P01` a 409 y `23514` a 409.
- [ ] **Step 5: Aviso a instituciones.** `GeneradorNormativaPlanillas` corre en el pase diario por institución, solo si planillas está activo, y notifica una vez por parámetro a `RolConPermiso("planilla", "configurar")`. Tipos nuevos: `planilla_normativa_publicada` y `planilla_normativa_faltante`. El texto indica código, norma y fecha.
- [ ] **Step 6: Archivo inicial.** Copiar el JSON entregado con este plan. Importarlo crea 17 propuestas; ninguna queda aprobada. `MINIMO_INEMBARGABLE` no se aprueba hasta contar con la confirmación escrita del MTSS.
- [ ] **Step 7: Ejecutar; pasan.** Commit `feat(planillas): parametros nacionales con vigencia y doble aprobacion (Inc28ParametroNacional)`.

---

## Task 6: Configuración de la institución

**Files:**
- Create: `Dominio/Planillas/Configuracion/{ConfiguracionPlanilla,TipoInstitucionPublica,PaqueteInstitucional,FrecuenciaPago}.cs`, `Dominio/Planillas/Parametros/ParametroInstitucion.cs`
- Create: `Api/Endpoints/PlanillasConfiguracionEndpoints.cs`, migración `Inc28ConfiguracionPlanilla`
- Modify: `Infraestructura/Planillas/ParametrosLegales.cs`
- Test: `Planillas/ConfiguracionPlanillaTests.cs`

**Interfaces:**
- Produces: `enum TipoInstitucionPublica { GobiernoCentral, Autonoma, Semiautonoma, Municipalidad }`; `IParametrosLegales.VigenteParaAsync(inst, codigo, fecha, ct)`, que devuelve la excepción institucional aprobada o, si no existe, el valor nacional, e indica el origen.
- Endpoints: `GET|PUT /planillas/configuracion`, `GET /planillas/configuracion/pendientes`, `GET|POST /planillas/parametros`, `POST /planillas/parametros/{id}/aprobar|rechazar`.

- [ ] **Step 1: Pruebas que fallan.**
  - `Autonoma_semiautonoma_y_municipalidad_proponen_aguinaldo_desde_diciembre`
  - `Gobierno_central_propone_aguinaldo_desde_noviembre`
  - `Excepcion_exige_norma_y_segunda_persona`
  - `Excepcion_aprobada_prevalece_y_al_vencer_vuelve_el_valor_nacional`
  - `Cambio_nacional_conserva_la_excepcion_y_la_marca_para_revision`
  - `Pendientes_enumera_lo_que_falta`
  - `Otra_institucion_recibe_404_por_id_ajeno`
  - `Configurar_requiere_planilla_configurar_y_aprobar_requiere_planilla_revisar`
- [ ] **Step 2: Migración** de `configuracion_planilla` (única por institución) y `parametro_institucion`. Esta última repite las restricciones y el trigger de la Task 5, con `institucion_id WITH =` como primer término de la exclusión, y usa la política `aislamiento_institucion`. FK a `public.institucion` mediante SQL.
- [ ] **Step 3: Implementar.** `PaqueteInstitucional` solo propone valores iniciales; quedan pendientes hasta que la institución los valide.
- [ ] **Step 4: Pendientes.** Lista tipo de institución, periodo de aguinaldo, frecuencia de pago, parámetros nacionales sin aprobar para el año, conceptos sin aprobar y custodios activos menores que dos.
- [ ] **Step 5: Ejecutar; pasan.** Commit `feat(planillas): configuracion institucional y excepciones (Inc28ConfiguracionPlanilla)`.

---

## Task 7: Conceptos versionados

**Files:**
- Create: `Dominio/Planillas/Conceptos/{Concepto,ConceptoVersion,NaturalezaConcepto,TipoCalculo}.cs`
- Create: `Api/Endpoints/PlanillasConceptosEndpoints.cs`, migración `Inc28Conceptos`
- Test: `Planillas/ConceptosTests.cs`

**Interfaces:**
- Produces: `enum NaturalezaConcepto { Pago, Rebajo, CargaPatronal }`; `enum TipoCalculo { MontoMensual, Porcentaje, CantidadPorValor, Formula }`; `ConceptoVersion { Version, Cotiza, GravaRenta, SumaAguinaldo, SumaSalarioEscolar, PermiteSalarioGlobal, TipoCalculo, ParametroCodigo?, Orden, Norma, VigenteDesde, VigenteHasta?, Estado }`.
- Endpoints: `GET|POST /planillas/conceptos`, `GET /planillas/conceptos/{id}`, `POST /planillas/conceptos/{id}/versiones`, `POST /planillas/conceptos/versiones/{id}/aprobar|rechazar`.

- [ ] **Step 1: Pruebas que fallan.**
  - `Crear_concepto_exige_los_cuatro_efectos_y_la_norma` (los efectos llegan como `bool?`; `null` da 400, nunca `false` por omisión)
  - `Cambiar_un_efecto_crea_version_2_y_conserva_la_1`
  - `Version_vigente_depende_de_la_fecha`
  - `Solo_una_version_propuesta_a_la_vez`
  - `Quien_propone_la_version_no_la_aprueba`
  - `Parametro_inexistente_se_rechaza`
  - `Tipo_formula_responde_400_hasta_el_Inc_30`
  - `Codigo_unico_por_institucion_y_repetible_entre_instituciones`
- [ ] **Step 2: Migración.** `concepto` con clave alterna `(id, institucion_id)`; `concepto_version` con FK compuesta, las restricciones de la Task 5 por `(institucion_id, concepto_id)`, el trigger e índice único parcial `(institucion_id, concepto_id) WHERE estado = 'Propuesto'`.
- [ ] **Step 3: Implementar y ejecutar; pasan.** Agregar las cuatro tablas institucionales de `planilla` a la prueba de aislamiento con filas de ambas instituciones, no a `TablasSinSembrar`.
- [ ] **Step 4: Commit** `feat(planillas): conceptos versionados (Inc28Conceptos)`.

---

## Task 8: Pantallas

**Files:**
- Create: `frontend/src/app/core/api/planillas.api.ts`, `core/api/accesos-reservados.api.ts`
- Create en `frontend/src/app/features/planillas/`: `normativa`, `configuracion`, `parametros`, `conceptos` y `accesos`, cada una con `.ts`, `.html` y `.spec.ts`
- Modify: `app.routes.ts`, `shared/layout/shell.ts`, `features/parametrizacion/instituciones.ts/.html`, `parametrizacion.ts/.html`

| Ruta | Guard | Contenido |
| --- | --- | --- |
| `/planillas/normativa` | `adminPlataformaGuard` | Parámetros nacionales, importar, aprobar |
| `/planillas/configuracion` | `moduloGuard` + `planilla.configurar` | Tipo, periodo, frecuencia y pendientes |
| `/planillas/parametros` | `moduloGuard` + `planilla.ver` | Valor vigente, origen nacional o institucional, propuestas |
| `/planillas/conceptos` | `moduloGuard` + `planilla.ver` | Conceptos, versiones y comparación |
| `/planillas/accesos` | `moduloGuard`; la API valida custodia | Accesos por confirmar, confirmados y suspendidos |

- [ ] **Step 1: Pruebas que fallan.** El botón de aprobar no aparece en una propuesta propia; una respuesta 409 muestra el motivo y conserva lo escrito; las tasas se muestran como porcentaje y se envían como texto exacto (`0.0433`); un formulario sin efecto elegido no se envía; el menú de planillas no aparece con el módulo inactivo.
- [ ] **Step 2: Implementar** con los patrones de `features/clasificacion` y `features/manual-puestos`. En Parametrización, `planillas` aparece en solo lectura con la nota «Lo activa la administración de la plataforma»; `guardarModulos` conserva su valor.
- [ ] **Step 3: Accesibilidad.** Etiqueta en cada campo, errores vinculados con `aria-describedby`, uso completo con teclado y estado comunicado con texto, no solo con color.
- [ ] **Step 4: Ejecutar** `npx ng test --watch=false` y `npx ng build`; pasan. Commit `feat(planillas): pantallas de normativa, configuracion, conceptos y accesos`.

---

## Task 9: Verificación e integración

- [ ] **Step 1: Batería completa** de backend y frontend. Ninguna prueba previa debe haberse modificado, salvo `NoFugaTests`, `PostgresFixture` y `CatalogoTiposNotificacionTests`; a `DatosTenant` solo se le agrega el ayudante.
- [ ] **Step 2: Recorrido manual** en QA, con seis cuentas (dos de plataforma, administración, custodia, analista y revisión):
  1. Plataforma activa planillas y designa dos custodios.
  2. Administración asigna el permiso a la persona analista y se lo asigna a sí misma: ambas reciben 403.
  3. Custodia confirma solo a la analista, quien ahora ingresa; administración sigue con 403.
  4. Administración restablece la clave de la analista: su acceso queda suspendido.
  5. Una cuenta de plataforma importa los parámetros y la otra aprueba una tasa.
  6. La analista propone un concepto; no puede aprobarlo; otra persona sí.
  7. Plataforma desactiva y reactiva el módulo; los datos permanecen.
- [ ] **Step 3: Revisión de seguridad** de las tareas 2, 3 y 4 por una persona que no las programó, con el Review Focus como lista.
- [ ] **Step 4: Migración sobre copia de QA.** Aplicar ambos contextos, ejecutar el sistema y probar `Down` de cada migración nueva.
- [ ] **Step 5: Actualizar documentos.** Marcar en `docs/estudios/` que la exclusión de nómina quedó sin efecto.
- [ ] **Step 6: PR** hacia `main`. Si el Inc 27 se integró antes, rehacer `Inc28AccesosReservados` sobre el nuevo snapshot; las migraciones de `planilla` no se afectan.

---

## Cobertura de historias

| Historia | En este incremento | Queda para |
| --- | --- | --- |
| HU-PLA-01 Parámetros legales | Completa: vigencia, norma, segunda persona, valor por fecha y alerta de fin de año | — |
| HU-PLA-02 Conceptos | Completa | — |
| HU-PLA-04 Configurar institución | Completa | — |
| HU-PLA-55 Incorporar institución | Paquete, validación y lista de pendientes | Impedir el cierre: entrega 2, donde existe el cierre |
| HU-PLA-56 Aislar datos | Aislamiento y plataforma sin acceso a salarios | Acceso temporal de soporte y archivos exportados: entrega 2 |
| HU-PLA-58 Normativa nacional | Publicar, avisar y conservar excepciones | Simular su efecto: Inc 30, porque requiere el motor |
| HU-PLA-60 Activar módulo | Menú, rutas, API y sin permisos automáticos | Comprobantes tras desactivar: entrega 2 |

## Riesgos que recibe el Inc 29

- `PUT /usuarios/{id}/persona` permite a la administración ligar una cuenta con otra persona. Antes de publicar «Mi planilla», ese cambio debe suspender el acceso salarial y exigir confirmación; de lo contrario, permitiría ver el salario de otra persona.
- `GET /planillas/estado` y los avisos no deben incluir montos cuando existan datos salariales.

## Qué se comprobó al redactar este plan

- Rutas, firmas y líneas citadas se leyeron en `main@55000f9`.
- El SQL de protección, exclusión, aislamiento y permisos se ejecutó en PostgreSQL 16 con tablas mínimas: rechazó autoaprobación, traslape, edición, borrado, reapertura y escritura desde otra institución. El repositorio usa PostgreSQL 17; la Task 1 lo repite allí.
- El código C# y TypeScript **no se compiló**; es la guía de cada tarea y sus pruebas lo validan.
