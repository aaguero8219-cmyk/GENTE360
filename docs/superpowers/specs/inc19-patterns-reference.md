# Inc 19 — Referencia de patrones (Documentos de ingreso)

Fuente: codigo existente en el worktree (analogo mas cercano: Inc 18). Rutas relativas a la raiz del worktree.
Abreviaturas: `API` = `backend/src/Gente360.Api`, `DOM` = `backend/src/Gente360.Dominio`, `INF` = `backend/src/Gente360.Infraestructura`, `TEST` = `backend/tests/Gente360.Pruebas`, `FE` = `frontend/src/app`.

Convenciones transversales (verificadas):
- Backend: `net10.0`, `Nullable` + `ImplicitUsings` activos (`backend/Directory.Build.props`). Sin tildes literales en `.cs`: usar `\u00e1` etc.
- Tablas/columnas en snake_case (nombre de columna explicito con `HasColumnName`).
- El proyecto de dominio (`DOM`) NO depende de EF; las interfaces de repositorio viven en `DOM`, las implementaciones en `INF`, el DI se cablea a mano en `API/Program.cs`.

---

## 1. Entidad de dominio

Las entidades de dominio viven en `DOM/<Modulo>/` (Inc 18: `DOM/Expediente/`). Son POCOs planos: **sin clase base**, `long Id`, `long InstitucionId`, `{ get; set; }`, strings no nulos con `= ""`, nulables con `?`. Namespace por carpeta (`Gente360.Dominio.Expediente`).

`backend/src/Gente360.Dominio/Expediente/DependienteFamiliar.cs:1-20`
```csharp
namespace Gente360.Dominio.Expediente;

/// <summary>Dependiente / familiar de una persona (RLS por institucion).</summary>
public class DependienteFamiliar
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public string Nombre { get; set; } = "";
    public string TipoIdentificacion { get; set; } = "";
    public string NumeroIdentificacion { get; set; } = "";
    public string Parentesco { get; set; } = "";
    public DateOnly? FechaNacimiento { get; set; }
    public bool EsCargaFamiliar { get; set; }
    public bool TieneDiscapacidad { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset? FechaBaja { get; set; }
    public long? CreadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
```

`backend/src/Gente360.Dominio/Expediente/CondicionDiscapacidad.cs:1-19`
```csharp
namespace Gente360.Dominio.Expediente;

/// <summary>Condicion de discapacidad de una persona (una fila por persona; dato sensible, RLS por institucion).</summary>
public class CondicionDiscapacidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public bool TieneDiscapacidad { get; set; }
    public string? Tipo { get; set; }
    public string? Descripcion { get; set; }
    public string? AjustesRazonables { get; set; }
    public long? DocumentoDictamenId { get; set; }
    public string Confidencialidad { get; set; } = "confidencial";
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaRegistro { get; set; }
    public long? ActualizadoPor { get; set; }
    public DateTimeOffset FechaActualizacion { get; set; }
}
```

Notas:
- Estados/enums del dominio: o `enum` convertido a string en EF (`HasConversion<string>()`, p.ej. `Persona.Estado`) o **string + clase de constantes** (patron Inc 18; ver seccion 10). Inc 18 uso strings + constantes.
- `DocumentoDictamenId` es un `long?` simple, **sin FK** declarada en el Fluent (ver 1315 de `Gente360DbContext.cs`); es el unico enlace Condicion -> Documento.
- Interfaces de repositorio: `DOM/Expediente/ICondicionDiscapacidadRepositorio.cs`, `IDependienteFamiliarRepositorio.cs`; implementaciones `INF/Expediente/CondicionDiscapacidadRepositorio.cs`, `DependienteFamiliarRepositorio.cs`. DI en `API/Program.cs:~70-71`:
```csharp
builder.Services.AddScoped<Gente360.Dominio.Expediente.IDependienteFamiliarRepositorio, Gente360.Infraestructura.Expediente.DependienteFamiliarRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.ICondicionDiscapacidadRepositorio, Gente360.Infraestructura.Expediente.CondicionDiscapacidadRepositorio>();
```
- Interfaz de repo (verbatim) `DOM/Expediente/ICondicionDiscapacidadRepositorio.cs`:
```csharp
public interface ICondicionDiscapacidadRepositorio
{
    Task<CondicionDiscapacidad?> ObtenerDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default);
    /// <summary>Upsert de la unica fila por persona ...; con bitacora.</summary>
    Task GuardarAsync(long institucionId, CondicionDiscapacidad c, long actorId, CancellationToken ct = default);
}
```
  Convencion: todo metodo recibe `institucionId` primero (doble barrera: filtro explicito por institucion + RLS) y `actorId`/`usuarioId` para la bitacora.

---

## 2. Registro en DbContext + RLS / GRANT / clave alterna

**Es AMBAS cosas, repartidas asi:**
- **Modelo (Fluent en `Gente360DbContext`)**: `DbSet`, columnas, **clave alterna `(Id, InstitucionId)`** (`HasAlternateKey`) y **FK compuesta** `(PersonaId, InstitucionId) -> persona(Id, InstitucionId)`. Esto es lo que EF vuelca a la migracion (`UniqueConstraint("AK_..._id_institucion_id")` + `ForeignKey(... columns: persona_id, institucion_id ...)`).
- **SQL crudo en la migracion**: `ENABLE ROW LEVEL SECURITY`, `CREATE POLICY aislamiento_institucion ...` y `GRANT ... TO gente360_app`. **NO hay convencion de modelo para RLS/GRANT**: EF no los genera; hay que escribirlos a mano en cada migracion (bloque `foreach` en la seccion 3).

DbSets — `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs:40-41`
```csharp
    public DbSet<DependienteFamiliar> DependientesFamiliares => Set<DependienteFamiliar>();
    public DbSet<CondicionDiscapacidad> CondicionesDiscapacidad => Set<CondicionDiscapacidad>();
```
(Con `using Gente360.Dominio.Expediente;` en la linea 5; el DbContext usa constructor primario: `public class Gente360DbContext(DbContextOptions<Gente360DbContext> options) : DbContext(options)`, linea 20.)

Fluent — `Gente360DbContext.cs:1277-1329` (dentro de `private static void ConfigurarExpediente(ModelBuilder mb)`, definido en :1241)
```csharp
        mb.Entity<DependienteFamiliar>(e =>
        {
            e.ToTable("dependiente_familiar");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.TipoIdentificacion).HasColumnName("tipo_identificacion").HasMaxLength(20);
            e.Property(x => x.NumeroIdentificacion).HasColumnName("numero_identificacion").HasMaxLength(50);
            e.Property(x => x.Parentesco).HasColumnName("parentesco").HasMaxLength(20);
            e.Property(x => x.FechaNacimiento).HasColumnName("fecha_nacimiento");
            e.Property(x => x.EsCargaFamiliar).HasColumnName("es_carga_familiar");
            e.Property(x => x.TieneDiscapacidad).HasColumnName("tiene_discapacidad");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.Property(x => x.FechaBaja).HasColumnName("fecha_baja");
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        mb.Entity<CondicionDiscapacidad>(e =>
        {
            e.ToTable("condicion_discapacidad");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.TieneDiscapacidad).HasColumnName("tiene_discapacidad");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(20);
            e.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(1000);
            e.Property(x => x.AjustesRazonables).HasColumnName("ajustes_razonables").HasMaxLength(2000);
            e.Property(x => x.DocumentoDictamenId).HasColumnName("documento_dictamen_id");
            e.Property(x => x.Confidencialidad).HasColumnName("confidencialidad").HasMaxLength(20);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaRegistro).HasColumnName("fecha_registro");
            e.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
            e.Property(x => x.FechaActualizacion).HasColumnName("fecha_actualizacion");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId }).IsUnique();
        });
```
`Persona` ya tiene su AK `(Id, InstitucionId)` (`Gente360DbContext.cs:1267`), requerido por la FK compuesta.

FK compuesta a OTRA entidad con AK (patron para `documento_ingreso.documento_id` -> `documento`): `Documento` hoy **NO** declara `HasAlternateKey(Id, InstitucionId)` (ver su Fluent en `Gente360DbContext.cs:1391-1421`: solo `HasKey(Id)`, FK compuestas hacia persona y tipo_documental, indice `(InstitucionId, PersonaId)`). **Si Inc 19 quiere FK compuesta hacia `documento`, hay que anadir `e.HasAlternateKey(x => new { x.Id, x.InstitucionId });` a `Documento`** (modifica la migracion generada: `AddUniqueConstraint`). `TipoDocumental` lo hace asi (`:1235`): `mb.Entity<TipoDocumental>().HasAlternateKey(x => new { x.Id, x.InstitucionId });`. Inc 18 evito el problema dejando `documento_dictamen_id` sin FK.

---

## 3. Migracion EF (Inc 18, completa)

Ubicacion: `INF/Migraciones/`. Ultima migracion = `20261215165721_Inc18DatosPersona` (+ `.Designer.cs` + `Gente360DbContextModelSnapshot.cs`). La nueva se genera con `dotnet ef migrations add` y se **edita a mano** el `Up`/`Down` para agregar RLS/GRANT/permisos (el plan Inc 18 lo indica: "copiar de `VacacionesPeriodos.cs` 302-308").

`backend/src/Gente360.Infraestructura/Migraciones/20261215165721_Inc18DatosPersona.cs` (archivo comienza con BOM; cabecera `using System; using Microsoft.EntityFrameworkCore.Migrations; using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata; #nullable disable; namespace Gente360.Infraestructura.Migraciones`)
```csharp
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "estado_civil", table: "persona", type: "character varying(20)", maxLength: 20, nullable: true);
            migrationBuilder.AddColumn<string>(name: "nacionalidad", table: "persona", type: "character varying(100)", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(name: "sexo", table: "persona", type: "character varying(20)", maxLength: 20, nullable: true);

            migrationBuilder.CreateTable(
                name: "condicion_discapacidad",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    tiene_discapacidad = table.Column<bool>(type: "boolean", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ajustes_razonables = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    documento_dictamen_id = table.Column<long>(type: "bigint", nullable: true),
                    confidencialidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registrado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_registro = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_actualizacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_condicion_discapacidad", x => x.id);
                    table.UniqueConstraint("AK_condicion_discapacidad_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_condicion_discapacidad_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_condicion_discapacidad_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dependiente_familiar",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    institucion_id = table.Column<long>(type: "bigint", nullable: false),
                    persona_id = table.Column<long>(type: "bigint", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo_identificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    numero_identificacion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    parentesco = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fecha_nacimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    es_carga_familiar = table.Column<bool>(type: "boolean", nullable: false),
                    tiene_discapacidad = table.Column<bool>(type: "boolean", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_baja = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    creado_por = table.Column<long>(type: "bigint", nullable: true),
                    fecha_creacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependiente_familiar", x => x.id);
                    table.UniqueConstraint("AK_dependiente_familiar_id_institucion_id", x => new { x.id, x.institucion_id });
                    table.ForeignKey(
                        name: "FK_dependiente_familiar_institucion_institucion_id",
                        column: x => x.institucion_id,
                        principalTable: "institucion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_dependiente_familiar_persona_persona_id_institucion_id",
                        columns: x => new { x.persona_id, x.institucion_id },
                        principalTable: "persona",
                        principalColumns: new[] { "id", "institucion_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_condicion_discapacidad_institucion_id_persona_id",
                table: "condicion_discapacidad",
                columns: new[] { "institucion_id", "persona_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_condicion_discapacidad_persona_id_institucion_id",
                table: "condicion_discapacidad",
                columns: new[] { "persona_id", "institucion_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependiente_familiar_institucion_id_persona_id",
                table: "dependiente_familiar",
                columns: new[] { "institucion_id", "persona_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependiente_familiar_persona_id_institucion_id",
                table: "dependiente_familiar",
                columns: new[] { "persona_id", "institucion_id" });

            // --- RLS por institucion (mismo patron que el kernel) y DML para el rol de la app. ---
            foreach (var tabla in new[] { "dependiente_familiar", "condicion_discapacidad" })
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
            }

            migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('discapacidad','ver'),('discapacidad','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM rol_permiso USING permiso WHERE rol_permiso.permiso_id = permiso.id AND permiso.recurso = 'discapacidad';");
            migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'discapacidad';");

            migrationBuilder.DropTable(name: "condicion_discapacidad");
            migrationBuilder.DropTable(name: "dependiente_familiar");

            migrationBuilder.DropColumn(name: "estado_civil", table: "persona");
            migrationBuilder.DropColumn(name: "nacionalidad", table: "persona");
            migrationBuilder.DropColumn(name: "sexo", table: "persona");
        }
```
(Lineas reales: Up 13-141, Down 144-166, bloque RLS 132-138, INSERT permiso 140. Se abreviaron los `AddColumn`/`DropTable` a una linea; el resto es literal.)

Detalles del patron:
- NO hay `FORCE ROW LEVEL SECURITY`: el rol de app (`gente360_app`, NOSUPERUSER NOBYPASSRLS, creado en `20261128200821_Inicial.cs:33-34`) no es propietario, asi que la politica aplica.
- La politica no tiene `WITH CHECK` explicito (el `USING` se aplica tambien a INSERT/UPDATE).
- Tablas con inmutabilidad (bitacora) usan GRANT solo `SELECT, INSERT`; las de datos usan `SELECT, INSERT, UPDATE, DELETE`.
- Permisos: se siembran en la migracion con `INSERT INTO permiso (recurso, accion) VALUES (...) ON CONFLICT (recurso, accion) DO NOTHING;` (el rol de app NO puede insertar en `permiso`). Down borra `rol_permiso` por join y luego `permiso`. Otro ejemplo: `20261213021334_VacacionesPeriodos.cs:310`. Los admins pasan por bypass (no hace falta otorgar el permiso); a roles no-admin hay que otorgarlos aparte (operacion de despliegue, no migracion).
- Nombre de la tabla ligada a TipoDocumental/Documento: `documento`, `tipo_documental`.

### Comandos EF (convencion del repo)

Se ejecutan **desde `backend/`**. Hay `IDesignTimeDbContextFactory` (`INF/Persistencia/Gente360DbContextFactory.cs`: usa `Host=localhost;Database=gente360_diseno`, solo para herramientas; **`migrations add` no necesita conexion real**).

Crear (plan Inc 18 paso 4, `docs/superpowers/plans/2026-12-15-gente360-inc18-datos-persona.md:52`; plan 1.2 `...inc1.2-cierres-y-demo.md:15`):
```
cd backend
dotnet ef migrations add Inc19DocumentosIngreso -p src/Gente360.Infraestructura -s src/Gente360.Api
```
Forma larga equivalente usada en planes anteriores: `--project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura` (ambos funcionan: el DbContextFactory vive en Infraestructura).

Aplicar a una BD (runbooks `docs/despliegue-inc12.md:17`, `docs/despliegue-inc1.2.md:26-38`):
```
dotnet ef database update --project src/Gente360.Infraestructura --startup-project src/Gente360.Api --connection "<cadena-admin>"
```
- Usar la cadena del superusuario/owner (no la del rol de app) para que corran `GRANT`/`ALTER`.
- Script idempotente para DBA: `dotnet ef migrations script --idempotent --project src/Gente360.Infraestructura --startup-project src/Gente360.Infraestructura --output inc-pendientes.sql`.
- Rollback: `dotnet ef database update <migracion-anterior> ...` (ej. `20261215165721_Inc18DatosPersona`).
- En pruebas NO se corre `database update`: `PostgresFixture.InitializeAsync` hace `admin.Database.MigrateAsync()` contra un Postgres de Testcontainers (`TEST/Integracion/PostgresFixture.cs`).
- Hay 1 migracion por incremento; la migracion nueva debe sobrevivir a `MigrateAsync` limpio. El Designer + el `ModelSnapshot` se regeneran con `migrations add` (no tocar a mano).

---

## 4. Endpoints persona-scoped (discapacidad y dependientes)

Registro: `API/Program.cs:319-320` (`app.MapDiscapacidad(); app.MapDependientes();`), `MapMiExpediente()` en :332, `MapDocumentos()` en :353, `MapFotoPersona()` en :354. Cada archivo es `public static class XEndpoints` con `public static void MapX(this IEndpointRouteBuilder app)`.

**Hallazgo clave**: los endpoints de Inc 18 NO usan `RequierePermiso`/`RequierePermisoEscritura` (esos filtros existen en `API/Seguridad/ActorHelper.cs:32-61` y los usan los modulos de *configuracion*: `MapGroup(...).RequireAuthorization().RequierePermiso(Recurso, Accion)`, p.ej. `IncapacidadesEndpoints.cs:44`, `EquipoEndpoints.cs:42`). Los endpoints persona-scoped hacen el chequeo **inline** con un helper `ActorCon`/`Puede` que devuelve 403, y luego el alcance (404). `.RequireAuthorization()` va en el grupo/endpoint (solo exige JWT valido).

Orden fijo: (1) institucion en contexto + actor + permiso -> **403**; (2) alcance de poblacion / persona inexistente -> **404**; (3) validacion -> **422** (`ValidationProblem` con `statusCode: 422`).

Filtros reutilizables (`API/Seguridad/ActorHelper.cs`):
```csharp
public static class ActorHelper
{
    public static async Task<Usuario?> CargarAsync(HttpContext http, CancellationToken ct = default)  // :13
    {
        var uid = http.RequestServices.GetRequiredService<IContextoUsuario>().UsuarioId;
        if (uid is null) return null;
        var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
        return await db.Usuarios.AsNoTracking()
            .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
            .FirstOrDefaultAsync(u => u.Id == uid, ct);
    }
    public static RouteGroupBuilder RequierePermisoEscritura(this RouteGroupBuilder g, string recurso, string accion) =>  // :32 (solo no-GET)
    public static RouteGroupBuilder RequierePermiso(this RouteGroupBuilder g, string recurso, string accion) =>           // :45 (todos los metodos)
    public static RouteGroupBuilder RequiereAdminInstitucion(this RouteGroupBuilder g) =>
}
```
Ambos filtros responden `Results.StatusCode(StatusCodes.Status403Forbidden)` si falla. `IAutorizacion.Puede(Usuario, recurso, accion, long? institucionId = null)` (`DOM/Seguridad/IAutorizacion.cs`) incluye el bypass de admin.

Helpers de alcance (`API/Seguridad/AlcanceHelper.cs`):
```csharp
public static async Task<bool> EnAlcanceAsync(Usuario actor, long institucionId, long personaId,
    IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct)
{
    var visible = await alcance.ResolverAsync(actor, institucionId, ct);
    if (visible.EsTotal) return true; // la existencia la resuelve el endpoint (404 si no existe)
    return await personas.ObtenerAsync(institucionId, personaId, ct) is { } p && visible.Permite(p.UnidadId);
}
public static async Task<bool> PersonaVisibleAsync(HttpContext http, long institucionId, Persona persona, CancellationToken ct)
{
    var actor = await ActorHelper.CargarAsync(http, ct);
    if (actor is null) return false;
    var visible = await http.RequestServices.GetRequiredService<IAlcancePoblacion>().ResolverAsync(actor, institucionId, ct);
    return visible.Permite(persona.UnidadId);
}
```

### 4.1 Discapacidad (lectura + escritura con permisos separados) — `API/Endpoints/DiscapacidadEndpoints.cs` (completo, 80 lineas)
```csharp
public static class DiscapacidadEndpoints
{
    public const string Recurso = "discapacidad";

    public sealed record CondicionAlta(bool? TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables);

    public sealed record CondicionDto(bool TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables,
        long? DocumentoDictamenId, string Confidencialidad, DateTimeOffset FechaActualizacion);

    public static CondicionDto Dto(CondicionDiscapacidad c) => new(c.TieneDiscapacidad, c.Tipo, c.Descripcion, c.AjustesRazonables,
        c.DocumentoDictamenId, c.Confidencialidad, c.FechaActualizacion);

    public static void MapDiscapacidad(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/discapacidad").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                || await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            return await repo.ObtenerDePersonaAsync(inst, id, ct) is { } c ? Results.Ok(Dto(c)) : Results.NotFound();
        });

        g.MapPut("", async (long id, CondicionAlta dto, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "gestionar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                || await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();

            if (dto.TieneDiscapacidad is not { } tiene) return Invalido("tieneDiscapacidad", "Indic\u00e1 si la persona tiene una condici\u00f3n de discapacidad.");
            var tipo = Limpio(dto.Tipo)?.ToLowerInvariant();
            if (tipo is not null && !TipoDiscapacidad.Validos.Contains(tipo))
                return Invalido("tipo", "El tipo de discapacidad no es v\u00e1lido.");
            if (tiene && tipo is null) return Invalido("tipo", "El tipo de discapacidad es obligatorio.");
            var descripcion = Limpio(dto.Descripcion);
            var ajustes = Limpio(dto.AjustesRazonables);
            if (descripcion?.Length > 1000) return Invalido("descripcion", "M\u00e1ximo 1000 caracteres.");
            if (ajustes?.Length > 2000) return Invalido("ajustesRazonables", "M\u00e1ximo 2000 caracteres.");

            // Si declara que no tiene condicion, no se conserva detalle alguno.
            var c = new CondicionDiscapacidad
            {
                PersonaId = id, TieneDiscapacidad = tiene,
                Tipo = tiene ? tipo : null, Descripcion = tiene ? descripcion : null, AjustesRazonables = tiene ? ajustes : null,
            };
            await repo.GuardarAsync(inst, c, actor.Id, ct);
            return Results.NoContent();
        });
    }

    private static async Task<Usuario?> ActorCon(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == inst
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] }, statusCode: StatusCodes.Status422UnprocessableEntity);
}
```
Usings: `Gente360.Api.Seguridad`, `Gente360.Dominio.Expediente`, `Gente360.Dominio.Seguridad`, `Gente360.Infraestructura.Persistencia`. `ContextoInstitucionPeticion` (tenant de la peticion) esta en `Gente360.Infraestructura.Persistencia`; `ctx.InstitucionId` es `long?`.
Notas: el PUT responde **204 NoContent** (aunque el front TS tipa `Promise<CondicionDiscapacidad>`); el sentinel 404 vs 403 depende del permiso: sin permiso -> 403 aunque la persona exista; fuera de alcance -> 404.

### 4.2 Dependientes (lectura; la escritura NO tiene endpoint propio) — `API/Endpoints/DependientesEndpoints.cs` (completo)
```csharp
public static class DependientesEndpoints
{
    public sealed record DependienteDto(string Nombre, string TipoIdentificacion, string NumeroIdentificacion, string Parentesco,
        DateOnly? FechaNacimiento, bool EsCargaFamiliar, bool TieneDiscapacidad);

    public static DependienteDto Dto(DependienteFamiliar d) => new(d.Nombre, d.TipoIdentificacion, d.NumeroIdentificacion,
        d.Parentesco, d.FechaNacimiento, d.EsCargaFamiliar, d.TieneDiscapacidad);

    public static void MapDependientes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/dependientes", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDependienteFamiliarRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "personas", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct))
                return Results.NotFound();
            return Results.Ok((await repo.ListarActivosAsync(inst, id, ct)).Select(Dto));
        }).RequireAuthorization();

        app.MapGet("/me/dependientes", async (HttpContext http, ContextoInstitucionPeticion ctx, IDependienteFamiliarRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            return Results.Ok((await repo.ListarActivosAsync(inst, personaId, ct)).Select(Dto));
        }).RequireAuthorization();
    }
}
```
- Los dependientes se escriben **solo via el flujo de actualizacion de datos aprobada por RH** (`SolicitudActualizacionRepositorio` -> `DependienteFamiliarRepositorio.AplicarReemplazoAsync`, `INF/Expediente/DependienteFamiliarRepositorio.cs`); no hay POST/PUT directo. Patron de **baja logica** (`Activo=false`, `FechaBaja`) y reemplazo de conjunto.
- Dato "normal": basta `personas.ver` + alcance. El endpoint de discapacidad (confidencial) usa permiso propio.
- Patron DTO: `public sealed record XxxDto(...)` + `public static XxxDto Dto(Entidad e)` dentro de la clase de endpoints (la reutilizan `MiExpedienteEndpoints` y los tests).

Patron "grupo con filtro de permiso" (alternativo, usado en config/incapacidades): `var g = app.MapGroup("/personas/{id:long}/incapacidades").RequireAuthorization().RequierePermiso(Recurso, Accion);` (`IncapacidadesEndpoints.cs:44`). Si Inc 19 quiere permisos distintos para GET/POST, seguir el patron inline de `DiscapacidadEndpoints` (ya cubierto por tests de 403/404).

---

## 5. Carga multipart -> Documento (foto)

Archivo: `API/Endpoints/FotoPersonaEndpoints.cs` (110 lineas). Es la forma "ligera" (tipo fijo, 5 MB, solo imagenes). La forma generica (tipo documental elegido, 10 MB configurable) esta en `API/Endpoints/DocumentosEndpoints.cs:53-115`.

Constantes/limites (`FotoPersonaEndpoints.cs:16-18`):
```csharp
    private const long TamanoMaximo = 5 * 1024 * 1024;
    private static readonly Dictionary<string, string> Tipos = new(StringComparer.OrdinalIgnoreCase)
        { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg" };
```
POST (`FotoPersonaEndpoints.cs:32-72`) — verbatim:
```csharp
        app.MapPost("/personas/{id:long}/foto", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDocumentoRepositorio repo, Gente360DbContext db, IAlmacenObjetos almacen,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } objetivo || !await AlcanceHelper.PersonaVisibleAsync(http, inst, objetivo, ct))
                return Results.NotFound();
            if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");
            if (http.Request.ContentLength > TamanoMaximo + 1024 * 1024) return Excedido();
            var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = TamanoMaximo + 1024 * 1024;
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Excedido(); }
            catch (InvalidDataException) { return Excedido(); }

            var archivo = form.Files.GetFile("archivo");
            if (archivo is null || archivo.Length == 0) return Invalido("archivo", "El archivo es obligatorio y no puede estar vac\u00edo.");
            if (archivo.Length > TamanoMaximo) return Excedido();
            var nombre = Path.GetFileName(archivo.FileName);
            if (string.IsNullOrWhiteSpace(nombre) || !Tipos.ContainsKey(Path.GetExtension(nombre)))
                return Invalido("archivo", "La foto debe ser png, jpg o jpeg.");

            var tipoId = await TiposDocumentalesPersona.AsegurarAsync(db, inst, ct);
            string huella, referencia;
            await using (var s = archivo.OpenReadStream())
            {
                huella = await CalculadoraHuella.Sha256Async(s, ct);
                s.Position = 0;
                referencia = await almacen.GuardarAsync(s, nombre, ct);
            }
            var doc = new Documento
            {
                PersonaId = id, TipoDocumentalId = tipoId, Nombre = nombre, HuellaSha256 = huella,
                ReferenciaObjeto = referencia, TamanoBytes = archivo.Length, Confidencialidad = NivelConfidencialidad.Normal,
            };
            return await repo.AgregarAsync(inst, usuario.UsuarioId, doc, ct) == ResultadoDocumento.Creado
                ? Results.Json(DocumentosEndpoints.Dto(doc), statusCode: StatusCodes.Status201Created)
                : Results.NotFound();
        }).RequireAuthorization().DisableAntiforgery();
```
Helpers de respuesta (`:104-109`):
```csharp
    private static IResult Excedido() =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "La foto excede el tama\u00f1o m\u00e1ximo permitido.",
            detail: $"M\u00e1ximo {TamanoMaximo} bytes.");
    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });   // <- 400 (NO 422) en foto/documentos
```
**Atencion**: en foto y documentos `Invalido` responde **400** (ValidationProblem por defecto); solo `DiscapacidadEndpoints` fuerza 422.

Un Documento en "una transaccion" — `INF/Documentos/DocumentoRepositorio.cs:13-40` (`AgregarAsync`):
```csharp
    public async Task<ResultadoDocumento> AgregarAsync(long institucionId, long? usuarioId, Documento documento, CancellationToken ct = default)
    {
        if (!await db.Personas.AnyAsync(p => p.Id == documento.PersonaId && p.InstitucionId == institucionId, ct)) return ResultadoDocumento.PersonaInexistente;
        if (!await TipoDocumentalValidoAsync(institucionId, documento.TipoDocumentalId, ct)) return ResultadoDocumento.TipoDocumentalInvalido;
        documento.InstitucionId = institucionId;
        documento.CreadoPor = usuarioId;
        documento.Fecha = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Documentos.Add(documento);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "documento_carga",
            Entidad = "documento",
            EntidadId = documento.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = $"{{\"personaId\":{documento.PersonaId},\"tipoDocumentalId\":{documento.TipoDocumentalId},\"huellaSha256\":\"{documento.HuellaSha256}\",\"tamanoBytes\":{documento.TamanoBytes}}}",
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoDocumento.Creado;
    }
```
Puntos para el implementador:
- **Orden**: validar -> calcular SHA-256 (`CalculadoraHuella.Sha256Async(Stream)`, hex minusculas, 64 chars, `DOM/Documentos/CalculadoraHuella.cs`) -> `IAlmacenObjetos.GuardarAsync` (escribe el binario) -> `IDocumentoRepositorio.AgregarAsync` (metadatos + bitacora en tx). El binario se escribe ANTES de la tx de BD (un fallo de BD puede dejar un objeto huerfano; el codigo lo acepta y valida antes de escribir).
- Almacen: `DOM/Documentos/IAlmacenObjetos.cs` (`GuardarAsync(Stream, string nombre, CT) -> string referencia`, `AbrirAsync(string referencia, CT) -> Stream`, FileNotFound si no existe). Implementacion dev `INF/Documentos/AlmacenObjetosLocal.cs`: ruta `Almacen:Ruta` o `%LocalAppData%/Gente360/almacen`; referencia opaca `aaaa/mm/<guid32>`. Tests fijan `["Almacen:Ruta"] = FabricaApi.RutaAlmacen` (carpeta temporal).
- Limite generico configurable: `config.GetValue("Documentos:TamanoMaximoBytes", 10 MB)` (`DocumentosEndpoints.cs:62`, `TamanoMaximoPorDefecto` :19). Sobrecarga multipart 1 MB.
- Extensiones permitidas (generico): `.pdf .png .jpg .jpeg .doc .docx .xls .xlsx .txt` (`DocumentosEndpoints.cs:22-23`).
- Siempre `.DisableAntiforgery()` en endpoints multipart (API con JWT en cabecera).
- Campos de form del endpoint generico: `archivo` (file), `tipoDocumental Id` como `tipoDocumentalId`, `confidencialidad`, `nombre`. La confidencialidad se valida con `NivelConfidencialidad.Validos` (`DocumentosEndpoints.cs:86-89`) -> 400.
- **Tipo documental ASEGURADO en runtime, no sembrado en migracion**: `INF/Expediente/TiposDocumentalesPersona.cs`:
```csharp
public static class TiposDocumentalesPersona
{
    public const string FotoPersona = "foto-persona";
    public static async Task<long> AsegurarAsync(Gente360DbContext db, long inst, CancellationToken ct = default)
    {
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == FotoPersona, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = FotoPersona, Nombre = "Fotograf\u00eda de la persona", Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }
    public static Task<Documento?> UltimaFotoAsync(Gente360DbContext db, long inst, long personaId, CancellationToken ct = default) =>
        db.Documentos.AsNoTracking()
            .Where(d => d.InstitucionId == inst && d.PersonaId == personaId
                && db.TiposDocumentales.Any(t => t.Id == d.TipoDocumentalId && t.InstitucionId == inst && t.Codigo == FotoPersona && t.Activo)
                && d.Confidencialidad == NivelConfidencialidad.Normal)
            .OrderByDescending(d => d.Fecha).ThenByDescending(d => d.Id)
            .FirstOrDefaultAsync(ct);
    public static string Ruta(long personaId) => $"/personas/{personaId}/foto";
}
```
  (Tabla `tipo_documental` tiene `Codigo` + `Nombre` + `Activo` + `InstitucionId`; `Gente360DbContext.cs:1233-1235`.) Util para el adjunto de "documentos de ingreso" si se quiere un tipo documental fijo.

### Como se SIRVE/descarga (autenticado por token)
No hay URL publica ni `<img src>` directo: el JWT va en cabecera (interceptor `authInterceptor`). El backend entrega el stream; el front lo pide como **blob**.

Backend `FotoPersonaEndpoints.cs:22-30, 74-94`:
```csharp
        app.MapGet("/personas/{id:long}/foto", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, Gente360DbContext db, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct))
                return Results.NotFound();
            return await Entregar(db, almacen, inst, id, ct);
        }).RequireAuthorization();
    ...
    private static async Task<IResult> Entregar(Gente360DbContext db, IAlmacenObjetos almacen, long inst, long personaId, CancellationToken ct)
    {
        if (await TiposDocumentalesPersona.UltimaFotoAsync(db, inst, personaId, ct) is not { } doc) return Results.NotFound();
        Stream contenido;
        try { contenido = await almacen.AbrirAsync(doc.ReferenciaObjeto, ct); }
        catch (FileNotFoundException) { return Results.NotFound(); }
        var tipo = Tipos.GetValueOrDefault(Path.GetExtension(doc.Nombre), "application/octet-stream");
        return Results.File(contenido, tipo);
    }
```
Descarga de documento generico (RH y autoservicio comparten) `DocumentosEndpoints.cs:118-125`:
```csharp
    internal static async Task<IResult> Descargar(Documento doc, IAlmacenObjetos almacen, CancellationToken ct)
    {
        Stream contenido;
        try { contenido = await almacen.AbrirAsync(doc.ReferenciaObjeto, ct); }
        catch (FileNotFoundException) { return Results.NotFound(); }
        return Results.File(contenido, "application/octet-stream", fileDownloadName: doc.Nombre);
    }
```
DTO publico de documento (solo metadatos; `ReferenciaObjeto` NUNCA sale) `DocumentosEndpoints.cs:127-132`:
```csharp
    internal static object Dto(Documento d) => new
    {
        d.Id, d.PersonaId, d.TipoDocumentalId, d.Nombre, huellaSha256 = d.HuellaSha256, d.TamanoBytes,
        d.Confidencialidad, d.CreadoPor, d.Fecha,
    };
```
Frontend: `FE/core/api/api.ts:28-37` `descargar(ruta, archivo)` (blob + `<a download>`), `FE/core/api/expediente.api.ts` `foto(ruta)` (blob), subida `subirDocumento(id, FormData)` / `subirFoto` (`ExpedienteAcciones`). Autoservicio: `AutoservicioApi.descargarDocumento(id, nombre)` -> `/me/documentos/{id}` (`FE/core/api/autoservicio.api.ts:63`).

---

## 6. Modulo Documentos

**No hay `EntidadTipo`/`EntidadId` ni `Activo` en `Documento`** (el CLAUDE.md del proyecto GRH no aplica aqui). El documento cuelga **directamente de la persona** (`PersonaId` + FK compuesta `(persona_id, institucion_id)`) y de un `TipoDocumental` (FK compuesta). No hay baja logica ni anulacion de documentos.

`DOM/Documentos/Documento.cs` (completo):
```csharp
namespace Gente360.Dominio.Documentos;

public class Documento
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long TipoDocumentalId { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>SHA-256 del contenido, hex en minusculas (64 caracteres).</summary>
    public string HuellaSha256 { get; set; } = "";
    /// <summary>Referencia opaca devuelta por IAlmacenObjetos.Guardar.</summary>
    public string ReferenciaObjeto { get; set; } = "";
    public long TamanoBytes { get; set; }
    public string Confidencialidad { get; set; } = NivelConfidencialidad.Normal;
    public long? CreadoPor { get; set; }
    public DateTimeOffset Fecha { get; set; }
}
```
Fluent (`Gente360DbContext.cs:1391-1421`): tabla `documento`, check constraints `ck_documento_confidencialidad` (`IN ('normal','confidencial','reservado')`), `ck_documento_huella` (`length(huella_sha256) = 64`), `ck_documento_tamano` (`>= 0`); columnas `huella_sha256`, `referencia_objeto` (500), `tamano_bytes`, `creado_por`, `fecha`; indice `(InstitucionId, PersonaId)`. **Sin `HasAlternateKey` en Documento** (ver nota seccion 2).

Servicio/repositorio: `DOM/Documentos/IDocumentoRepositorio.cs`:
```csharp
public enum ResultadoDocumento { Creado, PersonaInexistente, TipoDocumentalInvalido }

public interface IDocumentoRepositorio
{
    Task<bool> TipoDocumentalValidoAsync(long institucionId, long tipoDocumentalId, CancellationToken ct = default);
    /// <summary>Alta de metadatos + bitacora en una transaccion. Persona o tipo invalidos se reportan sin escribir.</summary>
    Task<ResultadoDocumento> AgregarAsync(long institucionId, long? usuarioId, Documento documento, CancellationToken ct = default);
    Task<IReadOnlyList<Documento>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
    /// <summary>Un documento por id dentro de la institucion (sin seguimiento). Null si no existe.</summary>
    Task<Documento?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);
}
```
Impl `INF/Documentos/DocumentoRepositorio.cs` (`ListarAsync` ordena por `Id`; `ObtenerAsync` filtra `InstitucionId && Id`). `AgregarAsync` abre su PROPIA transaccion (`db.Database.BeginTransactionAsync`): si Inc 19 necesita crear Documento + `documento_ingreso` atomicamente, **no** puede llamar a `AgregarAsync` dentro de otra tx propia sin cuidado (EF lanza si ya hay tx abierta en el mismo DbContext); opciones: (a) llamar `AgregarAsync` primero y luego insertar `documento_ingreso` con el `doc.Id` resultante (dos tx) o (b) replicar el `Add + Bitacora` dentro de una tx propia (ver patron `AplicarReemplazoAsync` en `DependienteFamiliarRepositorio.cs`, que agrega al contexto SIN guardar para que el llamador controle `SaveChanges`).

### Constante de confidencialidad (ver tambien seccion 10)
```csharp
public static class NivelConfidencialidad
{
    public const string Normal = "normal";
    public const string Confidencial = "confidencial";
    public const string Reservado = "reservado";
    public static readonly IReadOnlyList<string> Validos = [Normal, Confidencial, Reservado];
}
```

### Gate de confidencialidad Inc 18 (lista generica) — `DocumentosEndpoints.cs`
Lista (`:29-38`):
```csharp
            var docs = await repo.ListarAsync(inst, id, ct);
            var libera = await LiberaNoNormal(http, ct);
            return Results.Ok(docs.Where(x => libera || EsNormal(x)).Select(Dto));
```
Descarga por id (`:40-50`): despues de alcance y de verificar `doc.PersonaId != id` (404):
```csharp
            // Un documento no-normal sin clearance se oculta como inexistente (404, no 403).
            if (!EsNormal(doc) && !await LiberaNoNormal(http, ct)) return Results.NotFound();
```
Helpers (`:134-142`):
```csharp
    private static bool EsNormal(Documento d) => d.Confidencialidad == NivelConfidencialidad.Normal;

    /// <summary>Unica clearance de documentos no-normales en este incremento: discapacidad.ver (admin pasa dentro de IAutorizacion).</summary>
    private static async Task<bool> LiberaNoNormal(HttpContext http, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "discapacidad", "ver");
    }
```
Otros sitios que filtran `Normal`:
- Autoservicio `MiExpedienteEndpoints.cs:96-113`: `/me/documentos` y `/me/documentos/{docId}` solo devuelven `Confidencialidad == Normal` y `doc.PersonaId == p.PersonaId` (404 si no).
- `/me/expediente` cuenta solo los normales (`:67-74`): `r with { Documentos = normales }`.
- `UltimaFotoAsync`/`ConFotoAsync` exigen `Normal`.
- Implicacion para Inc 19: un adjunto de ingreso con `Confidencialidad = confidencial` (p.ej. dictamen medico, hoja de delincuencia) quedara oculto en la lista generica y en `/me/documentos` para quien no tenga `discapacidad.ver`; eso es deseable, pero el endpoint propio de ingreso debe aplicar su propia regla de acceso al adjunto (no depender del gate de discapacidad).

---

## 7. Notificaciones (vencimientos)

Archivos: catalogo `DOM/Notificaciones/CatalogoTiposNotificacion.cs`, reglas `DOM/Notificaciones/ReglaDestino.cs`, generador `INF/Notificaciones/GeneradorVencimientos.cs`, resolutor `INF/Notificaciones/ResolutorDestinatarios.cs`, worker `API/Notificaciones/NotificacionesWorker.cs`.

### 7.1 Catalogo de tipos — `DOM/Notificaciones/CatalogoTiposNotificacion.cs:1-58`
```csharp
public sealed record EspecTipo(
    string Tipo,
    SeveridadNotificacion Severidad,
    IReadOnlyList<ReglaDestino> Destinos,
    IReadOnlyList<CanalEntrega> Canales);   // Canales EXTRA al in-app (que es implicito)

public static class CatalogoTiposNotificacion
{
    private static readonly ReglaDestino Sol = new ReglaDestino.Solicitante();
    private static readonly ReglaDestino Persona = new ReglaDestino.PersonaDeLaEntidad();
    private static readonly ReglaDestino Jefe = new ReglaDestino.JefaturaUnidad();
    private static readonly ReglaDestino Rh = new ReglaDestino.RolConPermiso("personas", "ver.todas");
    private static readonly ReglaDestino Aprob = new ReglaDestino.AprobadorActual();

    private static readonly CanalEntrega[] Ninguno = [];
    private static readonly CanalEntrega[] SoloCorreo = [CanalEntrega.Correo];

    private static readonly IReadOnlyList<EspecTipo> _todos =
    [
        new("solicitud_vacaciones_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        ...
        new("venc_nombramiento_plazo_fijo", SeveridadNotificacion.Aviso, [Jefe, Rh], [CanalEntrega.Correo, CanalEntrega.Push]),
        new("venc_incapacidad", SeveridadNotificacion.Aviso, [Jefe, Rh], SoloCorreo),
        new("venc_certificacion", SeveridadNotificacion.Aviso, [Persona, Rh], SoloCorreo),
        new("pendiente_digest", SeveridadNotificacion.Info, [Aprob, Jefe], SoloCorreo),
        new("actualizacion_datos_solicitada", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("actualizacion", "aprobar")], SoloCorreo),
        new("constancia_oficial_solicitada", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("constancias", "emitir")], SoloCorreo),
        ...
        new("solicitud_hora_extra_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),   // ultima entrada, :49
    ];
    private static readonly Dictionary<string, EspecTipo> _porTipo = _todos.ToDictionary(e => e.Tipo);
    public static EspecTipo? Para(string tipo) => _porTipo.GetValueOrDefault(tipo);
    public static IReadOnlyCollection<EspecTipo> Todos => _todos.ToArray();
}
```
`ReglaDestino` (`DOM/Notificaciones/ReglaDestino.cs`): `Solicitante`, `AprobadorActual`, `AprobadoresDeLaCadena`, `JefaturaUnidad`, `RolConPermiso(string Recurso, string Accion)`, `PersonaDeLaEntidad`.
**Patron `RolConPermiso`**: `new ReglaDestino.RolConPermiso("recurso", "accion")` (instancia inline en la lista de destinos, como `actualizacion.aprobar`, o alias `Rh` = `personas`/`ver.todas`). Resolucion: `ResolutorDestinatarios.UsuariosConPermisoAsync` (`:143-147`) = usuarios de la institucion con un rol **activo** que tenga ese permiso en `rol_permiso` (el bypass de admin NO aplica aqui: un admin sin el permiso explicito en su rol no recibe nada).

### 7.2 Generador de vencimientos — `INF/Notificaciones/GeneradorVencimientos.cs` (175 lineas)
Cabecera/umbrales (`:16-27`):
```csharp
public sealed class GeneradorVencimientos(
    Gente360DbContext db, IEquipoConsulta equipo, INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas, ResolutorDestinatarios resolutor)
{
    /// <summary>Umbrales en dias, ASCENDENTE: se escoge el mas pequeno en el que cae el item (la banda mas estrecha).</summary>
    private static readonly int[] Umbrales = [7, 15, 30];
    /// <summary>Ventana maxima = el umbral mayor; acota la consulta a lo que podria entrar en alguna banda.</summary>
    private const int VentanaMaxima = 30;
```
Cuerpo (`:29-56`) — **este es el punto de enganche aditivo**:
```csharp
    public async Task<int> GenerarVencimientosAsync(long inst, DateOnly hoy, CancellationToken ct = default)
    {
        var creadas = 0;
        var venc = await equipo.VencimientosAsync(inst, null, hoy, VentanaMaxima, ct);
        foreach (var n in venc.Nombramientos)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_nombramiento_plazo_fijo", "nombramiento",
                n.PersonaId.ToString(), n.VigenciaHasta, n.UnidadId, n.PersonaId, ct);
        foreach (var i in venc.Incapacidades)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_incapacidad", "incapacidad",
                i.PersonaId.ToString(), i.FechaFin, i.UnidadId, i.PersonaId, ct);

        // Certificaciones con FechaVencimiento dentro de la ventana (consulta propia: no toca ningun repo transaccional).
        var limite = hoy.AddDays(VentanaMaxima);
        var certs = await db.Certificaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.FechaVencimiento != null
                && c.FechaVencimiento >= hoy && c.FechaVencimiento <= limite)
            .Select(c => new { c.Id, c.PersonaId, Fecha = c.FechaVencimiento!.Value })
            .ToListAsync(ct);
        foreach (var c in certs)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_certificacion", "certificacion",
                c.Id.ToString(), c.Fecha, null, c.PersonaId, ct);
        return creadas;
    }
```
(Nota: nombramientos/incapacidades pasan `PersonaId` como `entidadId`; certificaciones pasan `c.Id`. Para el nuevo tipo, usar el **Id de `documento_ingreso`**.)

`ProcesarItemAsync` (`:58-102`) — idempotencia por banda y clave **por usuario**:
```csharp
        var umbral = Banda(fechaVenc, hoy);
        if (umbral is null) return 0;
        var espec = CatalogoTiposNotificacion.Para(tipo);
        if (espec is null) return 0;
        var destinatarios = await DestinatariosAsync(inst, espec, unidadId, personaId, ct);
        if (destinatarios.Count == 0) return 0;
        var (titulo, cuerpo, ruta) = Plantilla(tipo);
        ...
            var n = new Notificacion
            {
                InstitucionId = inst, UsuarioId = uid, Tipo = tipo, Severidad = espec.Severidad,
                Titulo = titulo, Cuerpo = cuerpo, Ruta = ruta, EntidadTipo = entidadTipo, EntidadId = entidadId,
                ClaveDedup = $"venc:{tipo}:{entidadId}:{umbral}:{uid}",
                Leida = false,
                FechaCreacion = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            };
            // Idempotencia por banda: solo se encola la entrega cuando la notificacion se CREO (EncolarAsync no es idempotente).
            if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
            {
                creadas++;
                if (espec.Canales.Count > 0)
                    await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
            }
```
**Formato de clave**: `venc:<tipo>:<entidadId>:<umbral>:<usuarioId>` (indice unico `(institucion_id, clave_dedup)`; `NotificacionRepositorio.CrearSiAusenteAsync` hace `AnyAsync` previo y captura `UniqueViolation`, `INF/Notificaciones/NotificacionRepositorio.cs:14-34`).
**Umbral** (`:105-112`):
```csharp
    private static int? Banda(DateOnly fechaVenc, DateOnly hoy)
    {
        var dias = fechaVenc.DayNumber - hoy.DayNumber;
        if (dias < 0) return null;
        foreach (var u in Umbrales)
            if (dias <= u) return u;
        return null;
    }
```
(avisa una vez por banda 30 -> 15 -> 7; ya vencidos (`dias < 0`) NO avisan; falta > 30 no avisa.)
**Destinatarios** (`:118-140`): `switch (regla)`: `JefaturaUnidad when unidadId is long u` (jefe de la unidad -> usuarios ligados a esa persona), `PersonaDeLaEntidad`/`Solicitante` con `personaId` (usuarios de esa persona: `db.Usuarios.Where(u => u.PersonaId == personaId && u.InstitucionId == inst)`), `RolConPermiso` -> `resolutor.ResolverAsync(inst, regla, "", "", ct)`. Para un tipo "solo RH" (`[Rh]` o `[new ReglaDestino.RolConPermiso("expediente","ver")]`), `unidadId` puede ser `null`.
**Plantilla** (`:156-174`): `switch` por tipo -> `(Titulo, Cuerpo, Ruta)`; sin tildes literales:
```csharp
        "venc_certificacion" => (
            "Certificaci\u00f3n por vencer",
            "Una certificaci\u00f3n de tu expediente est\u00e1 por vencer.",
            "/mi-expediente"),
        _ => ("Vencimiento pr\u00f3ximo", "Tienes un vencimiento pr\u00f3ximo.", "/portal"),
```

### 7.3 Donde enganchar un tipo NUEVO (aditivo, 3 puntos + DI ya existente)
1. `CatalogoTiposNotificacion.cs` `_todos` (antes del `];` en :50): `new("venc_documento_ingreso", SeveridadNotificacion.Aviso, [Rh], SoloCorreo),` (o `[Persona, Rh]`). Si falta, `ProcesarItemAsync` retorna 0 (no falla).
2. `GeneradorVencimientos.GenerarVencimientosAsync`: agregar un bloque tras el de certificaciones (antes de `return creadas;`, :55): consulta propia `db.<DocumentosIngreso>.AsNoTracking().Where(InstitucionId == inst && FechaVencimiento != null && Estado vigente && FechaVencimiento >= hoy && <= limite)` y `ProcesarItemAsync(inst, hoy, "venc_documento_ingreso", "documento_ingreso", d.Id.ToString(), d.Fecha, null, d.PersonaId, ct)`. `GeneradorVencimientos` ya recibe `Gente360DbContext db`: no hace falta tocar el constructor ni DI.
3. `GeneradorVencimientos.Plantilla`: agregar el `case`/rama del tipo nuevo (ruta p.ej. `/personas/{id}`? la Plantilla solo recibe `tipo`, ruta estatica; usar `/personas` o `/portal`; para ruta con id habria que ampliar la firma).
4. Cableado existente (no tocar): `API/Program.cs:93` `builder.Services.AddScoped<...GeneradorVencimientos>();`; el worker `API/Notificaciones/NotificacionesWorker.cs:116-136` (`EjecutarDiarioAsync(DateOnly hoy, DateTimeOffset ahora, ct)`) resuelve `GeneradorVencimientos` por scope con el tenant fijado y llama `GenerarVencimientosAsync(inst, hoy, ct)`; el worker esta inactivo en entorno Testing (los tests llaman al generador directo).
5. Prueba (`TEST/Integracion/GeneradorVencimientosTests.cs`): construye el generador a mano con el contexto de app (RLS real) y `Hoy = new DateOnly(2026, 12, 2)`:
```csharp
    private async Task<int> Generar(long inst)
    {
        await using var db = App(inst);
        var equipo = new EquipoConsulta(db, new PlazaRepositorio(db));
        var gen = new GeneradorVencimientos(db, equipo,
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db));
        return await gen.GenerarVencimientosAsync(inst, Hoy);
    }
```
   y aserta `Assert.Contains(":15:", n.ClaveDedup)`, segunda corrida devuelve 0, etc. Usuarios RH: `d.UsuarioPoblacion(inst, "rh@x.test", personaId, ("personas","ver.todas"))` (el permiso debe existir en tabla `permiso`).
6. Tests del worker que registran el generador: `TEST/Integracion/NotificacionesWorkerTests.cs:64` (`servicios.AddScoped<GeneradorVencimientos>();`) - sin cambios necesarios.
7. Tambien existe un flujo de EVENTOS (no vencimientos) basado en bitacora: `INF/Notificaciones/GeneradorEventos.cs:37-38` mapea `["nombramiento_alta"] = ["nombramiento_nuevo"]` (accion de bitacora -> tipos del catalogo). Util si se quisiera notificar "documento de ingreso registrado" (accion `documento_ingreso_registrado` -> tipo nuevo del catalogo).

---

## 8. Bitacora

Entidad `DOM/Seguridad/Bitacora.cs`: `Id, InstitucionId?, UsuarioId?, Accion, Entidad, EntidadId (string?), ValorAnterior?, ValorNuevo?, Fecha`. Solo insercion (el rol de app tiene INSERT/SELECT).

**Dos mecanismos** (usar el 1 dentro de repositorios transaccionales):

1. **Dentro de la misma transaccion/DbContext** (patron de los repositorios de dominio): `db.Bitacora.Add(new Bitacora{...})` y un unico `SaveChangesAsync` (o antes de `tx.CommitAsync`). Ejemplo `INF/Expediente/CondicionDiscapacidadRepositorio.cs:35-43`:
```csharp
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = actorId,
            Accion = "discapacidad_actualizada",
            Entidad = "persona",
            EntidadId = c.PersonaId.ToString(CultureInfo.InvariantCulture),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct);
```
   (Dato confidencial: se registra SOLO la accion, sin `ValorAnterior`/`ValorNuevo`; el test lo verifica `Assert.Null(b.ValorNuevo)`.) Otro: dependientes (`DependienteFamiliarRepositorio.cs`, `Accion = "dependientes_actualizados"`, `ValorAnterior/ValorNuevo = JsonSerializer.Serialize(...)`).
2. **Servicio inyectable** `IBitacoraServicio` (`DOM/Seguridad/IBitacoraServicio.cs`), DbContext propio (no comparte tx):
```csharp
public interface IBitacoraServicio
{
    /// <summary>Inserta una entrada de bitacora (quien = usuario actual, institucion = la del contexto).</summary>
    Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null,
        CancellationToken ct = default);
}
```
   Uso: `await bitacora.Registrar("clave_cambiada", "usuario", usuario.Id.ToString(), ct: ct);` (`API/Endpoints/CuentaEndpoints.cs:32,43`). Impl: `INF/Seguridad/BitacoraServicio.cs`. No tiene parametro `valorNuevo`.

**Convencion de nombres de accion** (snake_case, `<entidad>_<verbo_en_participio>` o `<entidad>_alta`); strings reales encontrados:
`persona_alta`, `persona_reingreso`, `persona_cese`, `persona_datos_actualizados`, `persona_contacto_actualizado`, `persona_programa_vacaciones`, `nombramiento_alta`, `atestado_alta`, `incapacidad_alta`, `tipo_incapacidad_alta`, `solicitud_vacaciones_alta`, `solicitud_permiso_alta`, `solicitud_hora_extra_alta`, `solicitud_asistencia_creada`, `feriado_alta`, `programa_vacaciones_alta`, `aprobador_vacaciones_alta`, `cadena_horas_extra_alta`, `tipo_aprobacion_alta`, `tipo_accion_personal_alta`, `parametros_hora_extra_guardado`, `documento_carga`, `dependientes_actualizados`, `discapacidad_actualizada`, `constancia_emitida`, `constancia_anulada`, `clave_cambiada`, `clave_cambio_fallido`.
**No existen** literalmente `*_registrado` ni `*_anulado` (la anulacion de constancia es `constancia_anulada`, `INF/Constancias/ConstanciaRepositorio.cs:96`; la anulacion de incapacidad se registra via su helper `Registrar(inc, "incapacidad_...", ...)` en `INF/Incapacidades/IncapacidadRepositorio.cs`). Sugerencia coherente con lo existente: `documento_ingreso_alta`, `documento_ingreso_anulado`/`documento_ingreso_anulada` (genero femenino como `constancia_anulada`; elegir uno y fijarlo en una constante). `Entidad` = nombre de la entidad en minuscula (`"documento"`, `"persona"`, `"usuario"`), `EntidadId` = id como string (`ToString(CultureInfo.InvariantCulture)`).
Patron de anulacion con motivo: ver `ConstanciaRepositorio.cs:~85-100` (estado + motivo + bitacora en una tx); `INF/Incapacidades/IncapacidadRepositorio.cs` para anulacion con motivo.

Mapeo de acciones de bitacora a notificaciones: `INF/Notificaciones/GeneradorEventos.cs:37-38` (solo si se quiere evento).

---

## 9. Autoservicio `/me/...`

Todo en `API/Endpoints/MiExpedienteEndpoints.cs` (grupo `/me`, `.RequireAuthorization()`, **sin permiso extra**: la autoridad es el enlace `Usuario.PersonaId`). Registro `Program.cs:332` `app.MapMiExpediente();`.

Resolucion de la persona propia (`:144-157`) — helper que usan TODOS los `/me/...` del archivo:
```csharp
    private readonly record struct Contexto(long Inst, long PersonaId, long ActorId, IResult? Error);

    private static async Task<Contexto> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return Err(Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return new Contexto(inst, personaId, actor.Id, null);
    }
    private static Contexto Err(IResult r) => new(0, 0, 0, r);
```
Resultado: sin tenant/usuario de otra institucion -> **403**; usuario sin `PersonaId` -> **409** con `{ error = ... }`; no hay chequeo de alcance de poblacion ni de permiso (la persona es siempre la propia).

Patron de endpoint de solo lectura (`:39-46`):
```csharp
        // Solo lectura de la propia condicion: la autoridad es el enlace usuario-persona; no se acepta id externo ni escritura.
        g.MapGet("/discapacidad", async (HttpContext http, ContextoInstitucionPeticion ctx, ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return await repo.ObtenerDePersonaAsync(p.Inst, p.PersonaId, ct) is { } c
                ? Results.Ok(DiscapacidadEndpoints.Dto(c)) : Results.NotFound();
        });
```
- Reutiliza el `Dto` estatico del endpoint de RH. Sin ruta `PUT /me/discapacidad` -> el test espera `405 MethodNotAllowed` (`DiscapacidadTests.Dueno_ve_la_suya`, linea ~120).
- Lista de documentos propios (`:95-102`): `repo.ListarAsync(...).Where(d => d.Confidencialidad == NivelConfidencialidad.Normal).Select(DocumentosEndpoints.Dto)`; descarga propia (`:104-113`) devuelve 404 si `doc.PersonaId != p.PersonaId` o no es normal.
- Variante standalone (sin grupo) en `DependientesEndpoints.cs:35-43` (`/me/dependientes`) y `FotoPersonaEndpoints.cs:74-84` (`/me/foto`) — mismo chequeo repetido inline.
- Frontend de autoservicio: `FE/core/api/autoservicio.api.ts` (`AutoservicioApi`: `miDiscapacidad()` captura 404 -> `null` con `e instanceof HttpErrorResponse && e.status === 404`; `misDependientes()`, `misDocumentos()`, `descargarDocumento(id, nombre)`), componente `FE/features/mi-expediente/mi-expediente.ts` + `.html`, ruta `FE/app.routes.ts:89` (`{ path: 'mi-expediente', component: MiExpedienteComponent }`, **sin guard de permiso**).

---

## 10. Constante validada en servidor — patron `NivelConfidencialidad` / `TipoDiscapacidad`

Clase estatica con `const string` en minusculas/snake_case (el VALOR que se guarda en BD) + `IReadOnlyList<string> Validos`. Se valida con `Validos.Contains(valor)`; el input se normaliza antes (`Trim().ToLowerInvariant()`). **No hay CHECK en BD para estas constantes** (excepto `ck_documento_confidencialidad`), solo columna `varchar` con `HasMaxLength`.

`DOM/Documentos/Documento.cs:21-29` (completa):
```csharp
public static class NivelConfidencialidad
{
    public const string Normal = "normal";
    public const string Confidencial = "confidencial";
    public const string Reservado = "reservado";

    public static readonly IReadOnlyList<string> Validos = [Normal, Confidencial, Reservado];
}
```
`DOM/Expediente/CatalogosPersona.cs` (mismo patron; `EstadoCivil`, `Sexo`, `Parentesco`, `TipoDiscapacidad`):
```csharp
public static class TipoDiscapacidad
{
    public const string Fisica = "fisica";
    public const string Visual = "visual";
    public const string Auditiva = "auditiva";
    public const string Cognitiva = "cognitiva";
    public const string Psicosocial = "psicosocial";
    public const string Multiple = "multiple";
    public const string Otra = "otra";

    public static readonly IReadOnlyList<string> Validos = [Fisica, Visual, Auditiva, Cognitiva, Psicosocial, Multiple, Otra];
}
```
Uso de validacion (`DiscapacidadEndpoints.cs:48-51`, `DocumentosEndpoints.cs:86-89`):
```csharp
            var tipo = Limpio(dto.Tipo)?.ToLowerInvariant();
            if (tipo is not null && !TipoDiscapacidad.Validos.Contains(tipo))
                return Invalido("tipo", "El tipo de discapacidad no es v\u00e1lido.");
```
Sugerencia espejo para Inc 19: `DOM/Expediente/CatalogosIngreso.cs` (o `DOM/Expediente/DocumentosIngreso/`) con `TipoDocumentoIngreso` (`HojaDelincuencia = "hoja_delincuencia"`, `DictamenMedico = "dictamen_medico"`, `Juramentacion = "juramentacion"`, `DeclaracionNoParentesco = "declaracion_no_parentesco"`, `ConsentimientoDatos = "consentimiento_datos"`, + `Validos`) y `EstadoDocumentoIngreso` (`Vigente`, `Anulado`...). Los textos de UI van en el front (ver `FE/core/api/personas.api.ts`: `ESTADOS_CIVILES`, `SEXOS`, `PARENTESCOS`, `TIPOS_DISCAPACIDAD`, `textoCatalogo(...)`).

---

## 11. Frontend — Expediente (Angular 22)

Convenciones: componentes **standalone** con `ChangeDetectionStrategy.OnPush`, **signals** (`signal`, `computed`, `input`, `output`, `effect`), plantillas `@if/@for/@switch`, formularios `[ngModel]="x()" (ngModelChange)="x.set($event)"` (nunca `[(ngModel)]`). Aliases: `@core/*`, `@features/*`, `@shared/*`, `@env/environment`. Tests: Vitest (`npm test` -> `ng test`); build: `npx ng build` (hay tope de **12 KB de CSS por componente**; plan Inc 18 paso 2).

### 11.1 Ruta y componente
- Ruta: `FE/app.routes.ts:85` `{ path: 'personas/:id', component: ExpedienteComponent },` (dentro del `ShellComponent`, `canActivate: [authGuard, cambioClaveGuard]`). Guard por permiso en otras rutas: `canActivate: [permisoGuard('atestados.verificar')]`.
- Componente: `FE/features/expediente/expediente.ts` (608 lineas) + `expediente.html` (510 lineas), selector `g360-expediente`, `templateUrl: './expediente.html'`. Subcomponentes en la misma carpeta: `documento-carga.ts/.html`, `datos-familiares.ts/.html`, `foto-persona.ts` (inline template), `nombramiento-form`, `cese-form`.

### 11.2 Como se declaran las PESTANAS (`expediente.ts`)
```ts
// :30-31
type Pestana = 'resumen' | 'nombramientos' | 'atestados' | 'documentos' | 'tiempo' | 'vacaciones' | 'permisos' | 'incapacidades';
type Panel = '' | 'atestado' | 'nombramiento' | 'cese' | 'documento';

const AVISOS: Record<Exclude<Panel, ''>, string> = {          // :33-38
  atestado: 'Atestado registrado.',
  nombramiento: 'Nombramiento registrado.',
  cese: 'Cese registrado. La persona qued\u00f3 en estado Pasivo.',
  documento: 'Documento cargado.',
};

// :108-121
  private readonly todasPestanas: { id: Pestana; texto: string }[] = [
    { id: 'resumen', texto: 'Resumen 360' },
    { id: 'nombramientos', texto: 'Nombramientos' },
    { id: 'atestados', texto: 'Atestados' },
    { id: 'documentos', texto: 'Documentos' },
    { id: 'vacaciones', texto: 'Vacaciones' },
    { id: 'permisos', texto: 'Permisos' },
    { id: 'incapacidades', texto: 'Incapacidades' },
    { id: 'tiempo', texto: 'L\u00ednea de tiempo' },
  ];

  /** La pestana de incapacidades (dato de salud) solo se ofrece a quien puede registrar. */
  protected readonly pestanas = computed(() =>
    this.todasPestanas.filter(p => p.id !== 'incapacidades' || this.auth.tienePermiso('incapacidades.registrar')));

  protected readonly activa = signal<Pestana>('resumen');      // :123
  protected readonly panel = signal<Panel>('');                 // :124  (panel de alta abierto)
  protected readonly documentos = signal<Carga<DocumentoMeta[]>>(vacio());   // :130
```
`interface Carga<T> { datos: T | null; cargando: boolean; error: string }` y `const vacio = <T>(): Carga<T> => ({ datos: null, cargando: false, error: '' });` (`:62-64`).

Cambio de pestana (`:249-257`) y carga bajo demanda (`:389-400`):
```ts
  protected elegir(p: Pestana): void {
    this.activa.set(p);
    this.panel.set('');
    this.accion.set(null);
    this.aviso.set('');
    void this.cargarPestana(p);
  }

  private cargarPestana(p: Pestana, forzar = false): Promise<void> {
    switch (p) {
      case 'nombramientos': return this.cargar(this.nombramientos, () => this.api.nombramientos(this.personaId), forzar);
      case 'atestados': return this.cargar(this.atestados, () => this.api.atestados(this.personaId), forzar);
      case 'documentos': return this.cargar(this.documentos, () => this.api.documentos(this.personaId), forzar);
      case 'vacaciones': return this.cargarVacaciones(forzar);
      case 'permisos': return this.cargar(this.permisos, () => this.pedirPermisos(this.personaId), forzar);
      case 'incapacidades': return this.cargar(this.incapacidades, () => this.pedirIncapacidades(this.personaId), forzar);
      case 'tiempo': return this.cargar(this.tiempo, () => this.api.lineaTiempo(this.personaId), forzar);
      default: return Promise.resolve();
    }
  }
```
Refresco tras una escritura (`:265-277`): `alHecho(p: Exclude<Panel,''>, detalle?, aviso?)` cierra panel, muestra `AVISOS[p]`, `cargarResumen(true)`, invalida el resto de caches (`this.X.set(vacio())`) y `cargarPestana(pestana, true)`. **Para anadir una pestana nueva**: (1) agregar el literal a `type Pestana`, (2) agregar entrada en `todasPestanas` (con filtro por permiso en `pestanas` computed si es sensible), (3) agregar `signal<Carga<...>>` y `case` en `cargarPestana`, (4) si tiene alta: agregar a `type Panel`/`AVISOS`/mapeo en `alHecho`, (5) agregar `@case ('<id>') { ... }` en `expediente.html` y el `imports: [...]` del `@Component` (`:91`) para el subcomponente, (6) metodo en `ExpedienteApi`/`ExpedienteAcciones`.

Plantilla (`expediente.html`): botones de pestana `:27-35`, cuerpo `@switch (activa())` desde `:40`, caso documentos `:192-222`:
```html
  <div class="tabs" role="tablist" aria-label="Secciones del expediente">
    @for (p of pestanas(); track p.id) {
      <button type="button" role="tab" class="tab" [id]="'tab-' + p.id" aria-controls="panel-expediente" [class.on]="activa() === p.id" [attr.aria-selected]="activa() === p.id"
              (click)="elegir(p.id)"><span>{{ p.texto }}</span>
        @if (p.id === 'atestados') { <b class="tag">{{ r.atestados.total }}</b> }
        @if (p.id === 'documentos') { <b class="tag">{{ r.documentos }}</b> }
      </button>
    }
  </div>
  ...
    @case ('documentos') {
      <div class="row" style="gap:10px;margin-bottom:14px">
        <button type="button" class="btn btn-mini" (click)="abrirPanel('documento')">Subir documento</button>
      </div>
      @if (panel() === 'documento') {
        <g360-documento-carga [personaId]="idPersona()" (subido)="alHecho('documento')" (cancelado)="panel.set('')" />
      }
      @if (documentos().cargando) { <div class="card card-pad" role="status">Cargando…</div> }
      @else if (documentos().error) {
        <div class="nota n-er" role="alert">{{ documentos().error }} <button type="button" class="btn btn-sec btn-mini" (click)="reintentar()">Reintentar</button></div>
      } @else if (documentos().datos; as docs) {
        <div class="card">
          <table class="tbl"> ... @for (d of docs; track d.id) { <tr> ... </tr> } @empty { <tr><td colspan="5" class="muted">Sin documentos.</td></tr> } </table>
        </div>
      }
    }
```
Nota: en el caso `documentos` el boton "Subir documento" **NO esta gateado por permiso en la plantilla** (la API devuelve 403, mostrado por `mensajeAccion`). El gating UI existente esta en: `puedeEditarPersona` (`expediente.ts:296`) y en `datos-familiares.html:26,30`.

### 11.3 Gating de botones de escritura por permiso (mecanismo exacto)
Servicio `FE/core/auth/autorizacion.ts` (`@core/auth/autorizacion`), `Autorizacion` (providedIn root):
```ts
  tienePermiso(permiso: string): boolean {      // "recurso.accion"
    const u = this.sesion.usuario();
    if (!u || u.institucionId === null) return false;
    if (u.permisos) return u.permisos.includes('*') || u.permisos.includes(permiso);
    return this.esAdminInstitucion();
  }
```
(solo oculta controles; la API es la autoridad; `'*'` = admin). Uso en componentes:
```ts
  protected readonly auth = inject(Autorizacion);                                            // expediente.ts:102 (protected -> usable en template)
  protected readonly puedeEditarPersona = computed(() => this.auth.tienePermiso('personas.editar'));   // :296
  // datos-familiares.ts:
  private readonly auth = inject(Autorizacion);
  protected readonly puedeVer = computed(() => this.auth.tienePermiso('discapacidad.ver'));
  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('discapacidad.gestionar'));
```
y en plantilla (`datos-familiares.html:26-33`):
```html
@if (puedeVer()) {
  <div class="card" style="margin-top:16px">
    <div class="card-h">
      <h3>Condición de discapacidad <span class="badge b-er" style="margin-left:8px">Confidencial</span></h3>
      @if (puedeGestionar() && !editando()) {
        <button type="button" class="btn btn-sec btn-mini" (click)="editar()">{{ condicion() ? 'Editar' : 'Registrar' }}</button>
      }
```
Gating de pestana completa: `pestanas` computed (`expediente.ts:120-121`, `p.id !== 'incapacidades' || this.auth.tienePermiso('incapacidades.registrar')`). Gating de ruta: `canActivate: [permisoGuard('x.y')]`.

### 11.4 Servicios API (patron: clases `@Injectable({ providedIn: 'root' })` con `Promise`, NO httpResource)
`FE/core/api/api.ts` — `ApiService` (`get/post/put/delete` con `firstValueFrom(http.X(environment.apiBase + ruta))`, `descargar(ruta, archivo)`). `FE/core/api/expediente.api.ts`:
```ts
@Injectable({ providedIn: 'root' })
export class ExpedienteApi {                                  // lecturas
  private readonly api = inject(ApiService);
  private readonly http = inject(HttpClient);
  documentos(id: number): Promise<DocumentoMeta[]> { return this.api.get(`/personas/${id}/documentos`); }
  dependientes(id: number): Promise<Dependiente[]> { return this.api.get(`/personas/${id}/dependientes`); }
  /** Null si no hay condicion registrada (404). Requiere discapacidad.ver. */
  async discapacidad(id: number): Promise<CondicionDiscapacidad | null> {
    try { return await this.api.get<CondicionDiscapacidad>(`/personas/${id}/discapacidad`); }
    catch (e) { if ((e as { status?: number }).status === 404) return null; throw e; }
  }
  /** Foto como blob: el token lo pone el authInterceptor (no sirve un <img src> directo). */
  foto(ruta: string): Promise<Blob> { return firstValueFrom(this.http.get(environment.apiBase + ruta, { responseType: 'blob' })); }
}

@Injectable({ providedIn: 'root' })
export class ExpedienteAcciones {                             // escrituras
  guardarDiscapacidad(id: number, dto: CondicionDiscapacidadAlta): Promise<CondicionDiscapacidad> { return this.api.put(`/personas/${id}/discapacidad`, dto); }
  subirFoto(id: number, datos: FormData): Promise<unknown> { return this.api.post(`/personas/${id}/foto`, datos); }
  subirDocumento(id: number, datos: FormData): Promise<DocumentoMeta> { return this.api.post(`/personas/${id}/documentos`, datos); }
}
```
Tipos espejo del DTO (en el mismo archivo): `DocumentoMeta { id; personaId; tipoDocumentalId?; nombre; huellaSha256?; tamanoBytes?; confidencialidad?; creadoPor?; fecha? }`, `CondicionDiscapacidad`, `Dependiente`. Errores: `mensajeAccion(e, 'registrar ...')` (`FE/core/api/errores-api.ts:19-34`: 0/400/401/403 `No tiene permiso para ${accion}.`/404/409/413).

### 11.5 Componente de carga multipart y de seccion
- `FE/features/expediente/documento-carga.ts`: `input.required<number>() personaId`, `output<void>() subido/cancelado`, signals por campo, valida tamano/extension, arma `FormData` (`archivo`, `tipoDocumentalId`, `confidencialidad`, `nombre`) y llama `acciones.subirDocumento`. Constantes: `TAMANO_MAXIMO_BYTES = 10 * 1024 * 1024`, `EXTENSIONES_PERMITIDAS`.
- `FE/features/expediente/datos-familiares.ts`: seccion con carga por `effect(() => { const id = this.personaId(); void this.cargar(id); })`, guarda contra carreras (`if (id === this.personaId())`), patron editar/guardar con `guardando`/`errorGuardar` signals. Se inserta en el Resumen: `expediente.html:76` `<g360-datos-familiares [personaId]="r.persona.id" />`.
- `FE/features/expediente/foto-persona.ts`: pide la imagen como blob y crea `URL.createObjectURL`, `editable` input gatea el boton "Cambiar foto" (`[editable]="puedeEditarPersona()"`, `expediente.html:9`).

### 11.6 Autoservicio "mi expediente"
`FE/features/mi-expediente/mi-expediente.ts` (208 lineas) + `.html`: selector `g360-mi-expediente`, `inject(AutoservicioApi)`; signals `persona/nombramientos/antiguedad/atestados/documentos/discapacidad/cargando/sinPersona/error`. Tabla de documentos con boton descargar (`mi-expediente.html:~146-170`: `(click)="descargar(d)"`). Seccion discapacidad solo si `discapacidad(); as d` (`html:49`). Para anadir "mis documentos de ingreso": nuevo metodo en `AutoservicioApi` (`/me/documentos-ingreso`), signal en el componente y tabla de solo lectura (patron de documentos/dependientes).

### 11.7 Pruebas frontend (referencia)
Vitest con `TestBed` + `provideHttpClient()`/`provideHttpClientTesting()` + `HttpTestingController` (`FE/features/expediente/documento-carga.spec.ts`: `http.expectOne(`${api}/personas/7/documentos`)`, `r.request.body instanceof FormData`, `afterEach(() => http.verify())`). Specs existentes por pestana: `expediente.spec.ts`, `expediente-vacaciones.spec.ts`, `expediente-permisos.spec.ts`, `expediente-incapacidades.spec.ts`, `expediente-acciones.spec.ts`, `mi-expediente.spec.ts`.

---

## 12. Pruebas backend

Ubicacion: `backend/tests/Gente360.Pruebas/` (proyecto xUnit; `Integracion/` ~110 archivos, `Unidad/`, `Arranque/SaludTests.cs`). Paquetes: xunit 2.9.3, `Microsoft.AspNetCore.Mvc.Testing` 10.0.15, `Testcontainers.PostgreSql` 4.17.0 (`Gente360.Pruebas.csproj`; `<Using Include="Xunit" />` global).
**Requiere Docker** (Postgres 17 en contenedor).

Comando (desde `backend/`; patron de los planes, p.ej. Inc 18):
```
cd backend
dotnet test --filter DiscapacidadTests          # una clase (filtro por nombre)
dotnet test --filter "FullyQualifiedName~GeneradorVencimientos"
dotnet test                                     # suite completa
```
Estado reportado en memoria del proyecto: suite 976/977 tras Inc 18 (unico rojo = test MFA flaky, pasa aislado).

### Harness
- `PostgresFixture` (`TEST/Integracion/PostgresFixture.cs`): `IClassFixture<PostgresFixture>`; arranca `postgres:17-alpine`, aplica TODAS las migraciones con el admin (`Database.MigrateAsync()`), asigna clave aleatoria a `gente360_app`, expone `CadenaAdmin`/`CadenaApp` (pool 1 conexion, `NoResetOnClose`) y `CrearContextoApp(IContextoInstitucion)` (contexto con RLS real + interceptor). `ContextoPrueba { long? InstitucionId }` implementa `IContextoInstitucion`.
- `FabricaApi(cadenaApp)` (`TEST/Integracion/InstitucionesTests.cs:44-61`): `WebApplicationFactory<Program>`, `UseEnvironment("Testing")`, config en memoria `ConnectionStrings:Gente360` (rol de app) y `Almacen:Ruta` (carpeta temporal), esquema de auth de prueba `EsquemaPrueba` que lee cabeceras `X-Usuario` (claim `sub`), `X-Institucion` (`institucion_id`), `X-Roles`. **No hay JWT en la mayoria de tests** (solo `FabricaApiJwt` en `AutenticacionTests`).
- `DatosTenant(pg)` (`TEST/Integracion/CatalogosTests.cs:13-62`) — siembra con contexto ADMIN (sin RLS):
```csharp
public sealed class DatosTenant(PostgresFixture pg)
{
    public Gente360DbContext Admin();                                   // contexto superusuario
    public async Task<long> Institucion(string codigo);                 // crea/obtiene institucion (idempotente por codigo)
    public async Task<long> Usuario(long institucionId, string correo, bool admin = false, params (string Recurso, string Accion)[] permisos);
        // crea Rol+Usuario+UsuarioRol+RolPermiso; si hay ("personas","ver") agrega ("personas","ver.todas") (alcance total)
    public Task<long> UsuarioPoblacion(long institucionId, string correo, long? personaId, params (string Recurso, string Accion)[] permisos);
        // SIN alcance total implicito, ligado a PersonaId (autoservicio / jefatura)
    public HttpClient Cliente(long usuarioId, long institucionId);      // HttpClient con X-Usuario / X-Institucion
}
```
  Los permisos se resuelven con `db.Permisos.SingleAsync(x => x.Recurso == recurso && x.Accion == accion)`: **el permiso debe existir (lo siembra la migracion)**; si falta, `SingleAsync` lanza.
- Siembra de persona (helper repetido por archivo, ver abajo) y atajo `NombramientosTests.Entorno(pg, "codigo")` (`TEST/Integracion/NombramientosTests.cs:40-54`) que crea institucion + usuario RH (`personas.ver`+`personas.editar`) + persona via `POST /personas` y devuelve `(DatosTenant Datos, long Inst, HttpClient Cliente, long Persona)`:
```csharp
    public static async Task<(DatosTenant Datos, long Inst, HttpClient Cliente, long Persona)> Entorno(PostgresFixture pg, string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"rh@{codigo}.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        var c = datos.Cliente(u, inst);
        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-" + codigo, nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2020-01-01",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt64();
        return (datos, inst, c, id);
    }
```
- Convencion: **codigo de institucion unico por test** (`d.Institucion("disc-ok")`) y correos unicos (`g@disc-ok.test`) porque el contenedor se comparte entre los tests de la clase; el nombre del test es `Metodo_descriptivo_con_underscores`.

### Prueba representativa (verbatim) — `TEST/Integracion/DiscapacidadTests.cs` (cabecera + helpers + 2 pruebas)
```csharp
using System.Net;
using System.Net.Http.Json;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Condicion de discapacidad (Ley 7600): dato confidencial, protegido por permiso propio + alcance de poblacion.</summary>
public class DiscapacidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record CondicionDto(bool TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables, string Confidencialidad);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static object Cuerpo(string tipo = "visual") => new
    {
        tieneDiscapacidad = true, tipo, descripcion = "Baja vision", ajustesRazonables = "Pantalla de alto contraste",
    };

    [Fact]
    public async Task Gestionar_guarda_y_ver_lee()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-ok");
        var unidad = await NuevaUnidad(d, inst, "U1");
        var persona = await NuevaPersona(d, inst, "10", unidad);
        var gestor = d.Cliente(await d.Usuario(inst, "g@disc-ok.test", false, ("personas", "ver"), ("discapacidad", "gestionar")), inst);
        var lector = d.Cliente(await d.Usuario(inst, "l@disc-ok.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst);

        Assert.Equal(HttpStatusCode.NotFound, (await lector.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);
        // el gestor sin discapacidad.ver no la lee (permisos separados)
        Assert.Equal(HttpStatusCode.Forbidden, (await gestor.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        var dto = (await lector.GetFromJsonAsync<CondicionDto>($"/personas/{persona}/discapacidad"))!;
        Assert.True(dto.TieneDiscapacidad);
        Assert.Equal("visual", dto.Tipo);
        Assert.Equal("confidencial", dto.Confidencialidad);

        // upsert: segunda escritura actualiza la unica fila
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo("auditiva"))).StatusCode);
        Assert.Equal("auditiva", (await lector.GetFromJsonAsync<CondicionDto>($"/personas/{persona}/discapacidad"))!.Tipo);
        await using var db = d.Admin();
        Assert.Equal(1, await db.CondicionesDiscapacidad.CountAsync(x => x.PersonaId == persona));
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.Accion == "discapacidad_actualizada" && b.EntidadId == persona.ToString()));
    }

    [Fact]
    public async Task Fuera_de_alcance_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-alcance");
        var propia = await NuevaUnidad(d, inst, "UP");
        var ajena = await NuevaUnidad(d, inst, "UA");
        var jefe = await NuevaPersona(d, inst, "50", propia);
        await Nombrar(d, inst, jefe, propia);
        var persona = await NuevaPersona(d, inst, "51", ajena);
        var admin = d.Cliente(await d.Usuario(inst, "a@disc-al.test", true), inst);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        var acotado = d.Cliente(await d.UsuarioPoblacion(inst, "j@disc-al.test", jefe,
            ("personas", "ver"), ("discapacidad", "ver"), ("discapacidad", "gestionar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        // otra institucion: la persona ni existe para el actor
        var instB = await d.Institucion("disc-alcance-b");
        var otraInst = d.Cliente(await d.Usuario(instB, "a@disc-alb.test", true), instB);
        Assert.Equal(HttpStatusCode.NotFound, (await otraInst.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
    }
}
```
(`Nombrar(...)` es otro helper privado del mismo archivo: inserta un `Nombramiento` vigente para que la persona sea jefatura/alcance de la unidad.) Variantes utiles ya existentes:
- Multipart: `TEST/Integracion/FotoPersonaTests.cs:13-20` (`MultipartFormDataContent`, `ByteArrayContent`, `f.Add(parte, "archivo", "foto.png")`; `c.PostAsync(url, Cuerpo(Png))`) y `DocumentosConfidencialidadTests.cs:27-37` (campos `tipoDocumentalId`, `confidencialidad`, `nombre`).
- Autoservicio: `d.Cliente(await d.UsuarioPoblacion(inst, "d@x.test", personaId), inst)` -> `GetAsync("/me/...")`; 409 si `personaId` es null.
- Esquema/RLS: `DatosPersonaEsquemaTests.cs` (inserta con `pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst })` y verifica visibilidad por institucion); `RlsSeguridadTests.cs` / `NoFugaTests.cs` para aislamiento entre tenants.
- Notificaciones: `GeneradorVencimientosTests.cs` (seccion 7.3).

---

## Apendice: gotchas y cosas que NO existen

- `RequierePermiso`/`RequierePermisoEscritura` existen pero **no** los usan los endpoints persona-scoped de Inc 18 (chequeo inline).
- `Documento` **no** tiene `EntidadTipo/EntidadId/Activo` ni anulacion; no hay `HasAlternateKey` en `Documento` (necesario si otra tabla le pone FK compuesta).
- `DocumentoRepositorio.AgregarAsync` abre su propia transaccion (no compone con otra tx en el mismo DbContext).
- `Invalido` devuelve **400** en foto/documentos pero **422** en discapacidad; la convencion 422 es la de Inc 18 para endpoints nuevos con DTO JSON.
- No existe convencion de modelo para RLS/GRANT: siempre SQL crudo en la migracion (ver bloque `foreach` de Inc 18); olvidarlo deja la tabla sin RLS y sin permisos para `gente360_app`.
- No existen acciones de bitacora literales `*_registrado` ni `*_anulado`; las reales son `*_alta`, `*_actualizada/o`, `*_anulada`, `*_emitida`, `documento_carga`.
- `ProcesarItemAsync` pasa `PersonaId` como `entidadId` para nombramientos/incapacidades pero el Id propio para certificaciones; la clave de dedup incluye el usuario destino.
- `RolConPermiso` NO aplica bypass de admin (un admin sin el permiso en un rol activo no recibe la notificacion).
- Permisos nuevos: sembrar en la migracion (`INSERT INTO permiso ... ON CONFLICT DO NOTHING`); otorgarlos a roles no-admin es paso de despliegue aparte (admins bypassean).
- El front gatea con `Autorizacion.tienePermiso('recurso.accion')` (claim `permisos` del JWT, `'*'` = admin); la pestana `documentos` actual NO gatea el boton de subida en plantilla.
- Limite de CSS: 12 KB por componente en el build de produccion (`npx ng build`).
- Encoding: en `.cs` y templates con backticks, escapes `\u00XX`; en `.html` externos los acentos van literales (los templates `.html` del expediente ya usan tildes reales).
