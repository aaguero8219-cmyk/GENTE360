# Inc 20 — Patterns Reference (Clasificación de puestos)

Extracción verbatim del código existente. Rutas relativas al worktree `C:\PROYECTO\GENTE360\.worktrees\inc20-clasificacion-puestos`.
Abreviaturas: `DB` = `backend/src/Gente360.Infraestructura/Persistencia/Gente360DbContext.cs`; `MIG` = `backend/src/Gente360.Infraestructura/Migraciones`; `API` = `backend/src/Gente360.Api`; `FE` = `frontend/src/app`.

> HALLAZGO CLAVE: **ya existe** `ClasePuesto` (tabla `clase_puesto`, catálogo simple código+nombre+activo, ruta `/catalogos/clases-puesto`, UI en `features/parametrizacion/catalogos`). `Plaza.Clase` sigue siendo `string` libre (NO FK). Inc 20 debe decidir: extender `ClasePuesto` (agregar columnas) o crear entidad nueva. Ver Gotchas.

---

## 1. Catálogo por institución con RLS

### 1.1 Entidad más simple (clonable): `ClasePuesto` / `TipoDocumental` + `ICatalogoSimple`
`backend/src/Gente360.Dominio/Catalogos/ClasePuesto.cs`
```csharp
namespace Gente360.Dominio.Catalogos;

/// <summary>Clase de puesto (catalogo por institucion, con RLS).</summary>
public class ClasePuesto : ICatalogoSimple
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
}
```
`Dominio/Catalogos/ICatalogoSimple.cs`: `long Id; long InstitucionId; string Codigo; string Nombre; bool Activo` (todo get/set).

### 1.2 Entidad con atributos propios (clon para catálogos ricos): `TipoIncapacidad`
`backend/src/Gente360.Dominio/Expediente/Incapacidades/TipoIncapacidad.cs`
```csharp
public class TipoIncapacidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public EmisoraIncapacidad Emisora { get; set; }
    public decimal? PorcentajeSubsidio { get; set; }
    public int? DiasComplemento { get; set; }
    public bool CuentaAntiguedad { get; set; }
    public bool Activo { get; set; } = true;
}
```

### 1.3 DbContext
DbSets (`DB:37-38`, `:64`):
```csharp
public DbSet<ClasePuesto> ClasesPuesto => Set<ClasePuesto>();
public DbSet<TipoDocumental> TiposDocumentales => Set<TipoDocumental>();
public DbSet<TipoIncapacidad> TiposIncapacidad => Set<TipoIncapacidad>();
```
**Simple** (`DB:1232-1235` y helper `DB:1538-1550`):
```csharp
ConfigurarSimple<ClasePuesto>(mb, "clase_puesto");
ConfigurarSimple<TipoDocumental>(mb, "tipo_documental");
// Clave alterna (id, institucion_id): permite la FK compuesta desde documento (las FK no respetan RLS).
mb.Entity<TipoDocumental>().HasAlternateKey(x => new { x.Id, x.InstitucionId });
...
private static void ConfigurarSimple<T>(ModelBuilder mb, string tabla) where T : class, ICatalogoSimple =>
    mb.Entity<T>(e =>
    {
        e.ToTable(tabla);
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
        e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
        e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
        e.Property(x => x.Activo).HasColumnName("activo");
        e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
        e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
    });
```
**Rico** (`DB:828-844`, `ConfigurarIncapacidades`):
```csharp
mb.Entity<TipoIncapacidad>(e =>
{
    e.ToTable("tipo_incapacidad");
    e.HasKey(x => x.Id);
    e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
    e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
    e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
    e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
    e.Property(x => x.Emisora).HasColumnName("emisora").HasConversion<string>().HasMaxLength(10);
    e.Property(x => x.PorcentajeSubsidio).HasColumnName("porcentaje_subsidio").HasPrecision(5, 2);
    e.Property(x => x.DiasComplemento).HasColumnName("dias_complemento");
    e.Property(x => x.CuentaAntiguedad).HasColumnName("cuenta_antiguedad");
    e.Property(x => x.Activo).HasColumnName("activo");
    e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
    e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
    e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
});
```
**FK compuesta hacia un catálogo con AK** (ejemplo `Incapacidad -> TipoIncapacidad`, `DB:873-879`):
```csharp
e.HasOne<TipoIncapacidad>().WithMany()
    .HasForeignKey(x => new { x.TipoIncapacidadId, x.InstitucionId })
    .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
    .OnDelete(DeleteBehavior.Restrict);
...
e.HasIndex(x => new { x.TipoIncapacidadId, x.InstitucionId });
```
**Jerárquico** (Unidad, `DB:1209-1230`; `PadreId` auto-referencia con FK compuesta):
```csharp
e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
// FK compuesta: el padre debe ser de la MISMA institucion (las FK no respetan RLS).
e.HasOne(x => x.Padre).WithMany(x => x.Hijos)
    .HasForeignKey(x => new { x.PadreId, x.InstitucionId })
    .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
    .OnDelete(DeleteBehavior.Restrict);
e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
```

**Respuesta AK:** NO hay `HasQueryFilter` en ningún catálogo (el aislamiento es RLS + filtro explícito `InstitucionId == inst` en repos). `ConfigurarSimple` NO agrega AK (solo `TipoDocumental` la agrega aparte porque `documento` le hace FK compuesta; `ClasePuesto` hoy NO tiene AK). Regla del proyecto: **todo catálogo que reciba una FK compuesta `(x_id, institucion_id)` debe tener `HasAlternateKey(Id, InstitucionId)`**. Para Inc 20, como Plaza apuntará a clase/especialidad/categoría con FK compuesta → AK sí en los tres (y en `ClasePuesto` hay que agregarla). Patrón uniforme: `(institucion_id, codigo)` único + AK `(id, institucion_id)`.

### 1.4 RLS + GRANT en migración (raw SQL, verbatim)
Migración inicial de catálogos (`MIG/20261128205652_Catalogos.cs:172-181`), incluye `clase_puesto`:
```csharp
// --- RLS por institucion en los catalogos por institucion (mismo patron que el kernel). ---
foreach (var tabla in new[] { "unidad", "clase_puesto", "tipo_documental" })
{
    migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
    migrationBuilder.Sql($@"
CREATE POLICY aislamiento_institucion ON {tabla}
    USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
}
migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON unidad, clase_puesto, tipo_documental TO gente360_app;");
```
Versión más reciente/compacta (`MIG/20261215165721_Inc18DatosPersona.cs`, Inc 18 — **copiar esta**):
```csharp
foreach (var tabla in new[] { "dependiente_familiar", "condicion_discapacidad" })
{
    migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
    migrationBuilder.Sql($@"CREATE POLICY aislamiento_institucion ON {tabla} USING (institucion_id IS NOT DISTINCT FROM NULLIF(current_setting('app.institucion_id', true), '')::bigint);");
    migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO gente360_app;");
}
```
Append-only (movimientos): `GRANT SELECT, INSERT ON movimiento_plaza TO gente360_app;` (`MIG/20261202173204_Plazas.cs:153`).
Incapacidades (`20261130210445_Incapacidades.cs:119-127`) usa el mismo `foreach` con una sola línea de policy. `Down` no hace DROP POLICY; `DropTable` basta.

### 1.5 `CreateTable` EF-generado con AK + FK compuesta (Inc18, `MIG/20261215165721_Inc18DatosPersona.cs`)
```csharp
migrationBuilder.CreateTable(
    name: "dependiente_familiar",
    columns: table => new
    {
        id = table.Column<long>(type: "bigint", nullable: false)
            .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
        institucion_id = table.Column<long>(type: "bigint", nullable: false),
        nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
        ...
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
```

---

## 2. Enums en EF

**Convención: texto (string) vía `HasConversion<string>()` + `HasMaxLength(n)`**, columna `character varying(n)`. Excepciones minoritarias con `HasConversion<int>()` (`DB:1016,1020,1093,1117`) y `<short>` (`DB:310` `DiaSemana`); para Inc 20 usar **string**.

Plaza (`DB:641,645`):
```csharp
e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
```
Otros: `Emisora ... .HasConversion<string>().HasMaxLength(10)` (`DB:836`), `Nivel ... .HasMaxLength(2)` (`DB:1503`, confidencialidad), `Tipo ... .HasMaxLength(30)`.
Enums viven en `Enums.cs` por dominio. `Dominio/Plazas/Enums.cs`:
```csharp
public enum EstadoPlaza { Activa, Congelada, Eliminada }
public enum TipoMovimientoPlaza { Creacion, Traslado, Reclasificacion, CambioPresupuesto, Congelamiento, Reactivacion, Eliminacion }
```
`Condicion` (`Dominio/Expediente/Nombramiento.cs:3`): `public enum Condicion { Propiedad, Interino, Confianza, PlazoFijo }`.
En migración: `type: "character varying(20)", maxLength: 20, nullable: false`. Frontend: unión de strings (`export type EstadoPlaza = 'Activa' | 'Congelada' | 'Eliminada';`, `plazas.api.ts:4`).
Parseo en API, variante simple (`PlazasEndpoints.cs`):
```csharp
private static bool TryCondicion(string? texto, out Condicion condicion)
{
    condicion = default;
    return Enum.TryParse(texto, true, out condicion) && Enum.IsDefined(condicion);
}
```
Variante estricta que rechaza "1" (`IncapacidadesConfigEndpoints.Validar`) — **usar para los nuevos enums**:
```csharp
if (!Enum.TryParse(a.Emisora?.Trim(), true, out emisora) || !Enum.IsDefined(emisora)
    || int.TryParse(a.Emisora?.Trim(), out _))
    return Invalido("emisora", "La emisora debe ser CCSS o INS.");
```
Para `RegimenClasificacion` / `TipoCategoriaSalarial`: `.HasConversion<string>().HasMaxLength(30)`.

---

## 3. Plaza (entidad a extender)

### 3.1 Entidad (`Dominio/Plazas/Plaza.cs`, completa)
```csharp
using Gente360.Dominio.Expediente;
namespace Gente360.Dominio.Plazas;
public class Plaza
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Numero { get; set; } = "";
    public string Clase { get; set; } = "";
    public string Jornada { get; set; } = "";
    public long? UnidadId { get; set; }
    public Condicion Condicion { get; set; }
    public string? CategoriaSalarial { get; set; }
    public decimal? MontoBase { get; set; }
    public string? Partida { get; set; }
    public EstadoPlaza Estado { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
```
`MovimientoPlaza` (`Dominio/Plazas/MovimientoPlaza.cs`) es un **snapshot** de los campos mutables: `Id, InstitucionId, PlazaId, Tipo, Fecha, Justificacion, UnidadId, Clase, Jornada, Condicion, CategoriaSalarial, MontoBase, Partida, Estado, RegistradoPor, FechaCreacion`. **Si agregas columnas a Plaza que cambian por movimientos, agrégalas también a `MovimientoPlaza` + `Snapshot()` + Fluent + migración** (tabla append-only).

### 3.2 Fluent (`DB:629-686`, `ConfigurarPlazas`)
```csharp
mb.Entity<Plaza>(e =>
{
    e.ToTable("plaza");
    e.HasKey(x => x.Id);
    e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
    e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
    e.Property(x => x.Numero).HasColumnName("numero").HasMaxLength(100);
    e.Property(x => x.Clase).HasColumnName("clase").HasMaxLength(200);
    e.Property(x => x.Jornada).HasColumnName("jornada").HasMaxLength(50);
    e.Property(x => x.UnidadId).HasColumnName("unidad_id");
    e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
    e.Property(x => x.CategoriaSalarial).HasColumnName("categoria_salarial").HasMaxLength(100);
    e.Property(x => x.MontoBase).HasColumnName("monto_base").HasColumnType("numeric(14,2)");
    e.Property(x => x.Partida).HasColumnName("partida").HasMaxLength(100);
    e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
    e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
    e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
    e.HasAlternateKey(x => new { x.Id, x.InstitucionId });     // Plaza SI tiene AK (la usan nombramiento y movimiento_plaza)
    // FK compuesta: la unidad debe ser de la MISMA institucion (las FK no respetan RLS).
    e.HasOne<Unidad>().WithMany()
        .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
        .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
        .OnDelete(DeleteBehavior.Restrict);
    e.HasIndex(x => new { x.InstitucionId, x.Numero }).IsUnique().HasDatabaseName("ux_plaza_institucion_numero");
});
```
`MovimientoPlaza` (`DB:657-685`): mismas propiedades + `PlazaId` con FK compuesta a `Plaza` (`.HasOne<Plaza>().WithMany().HasForeignKey(x => new { x.PlazaId, x.InstitucionId }).HasPrincipalKey(...)`), índices `(PlazaId, InstitucionId)` y `(InstitucionId, Fecha)`.
FK compuesta con `x_id` NULL: Postgres (MATCH SIMPLE) omite la validación si cualquier columna es NULL → correcto para FKs nullables.

### 3.3 Repositorio
Interfaz (`Dominio/Plazas/IPlazaRepositorio.cs`):
```csharp
public enum ResultadoPlaza { Ok, NoEncontrada, NumeroDuplicado, ReglaInvalida, PlazaEliminada, RequiereVacante, UnidadInvalida }
public sealed record PlazaAltaDatos(string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion, string? CategoriaSalarial, decimal? MontoBase, string? Partida, string Justificacion, DateOnly Fecha);
public sealed record FiltroPlazas(string? Numero, string? Clase, long? UnidadId, EstadoPlaza? Estado, string? Ocupacion, int Pagina, int Tamano);
public sealed record PlazaFila(
    long Id, string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion,
    string? CategoriaSalarial, decimal? MontoBase, string? Partida, EstadoPlaza Estado, PlazaOcupante? Ocupante);
public interface IPlazaRepositorio
{
    Task<(ResultadoPlaza, Plaza?)> CrearAsync(long inst, long? usuarioId, PlazaAltaDatos datos, CancellationToken ct = default);
    Task<ResultadoPlaza> TrasladarAsync(long inst, long? usuarioId, long plazaId, long? unidadId, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> ReclasificarAsync(long inst, long? usuarioId, long plazaId, string clase, string jornada, Condicion condicion, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> CambiarPresupuestoAsync(long inst, long? usuarioId, long plazaId, string? categoria, decimal? monto, string? partida, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> CongelarAsync(...);  ReactivarAsync(...);  EliminarAsync(...);
    Task<PlazaPagina> ListarAsync(long inst, FiltroPlazas filtro, DateOnly corte, CancellationToken ct = default);
    Task<PlazaDetalle?> DetalleAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default);
    Task<IReadOnlyList<PlazaDotacionUnidad>> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
}
```
Impl `Infraestructura/Plazas/PlazaRepositorio.cs` (`PlazaRepositorio(Gente360DbContext db)`). `CrearAsync` — patrón a copiar (validar FK misma institución + tx + snapshot + bitácora):
```csharp
if (await db.Plazas.AnyAsync(p => p.InstitucionId == inst && p.Numero == datos.Numero, ct))
    return (ResultadoPlaza.NumeroDuplicado, null);
// La unidad debe ser de la misma institucion (la FK compuesta no respeta RLS): unidad ajena / inexistente -> UnidadInvalida.
if (datos.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == inst, ct))
    return (ResultadoPlaza.UnidadInvalida, null);

var plaza = new Plaza { InstitucionId = inst, Numero = datos.Numero, ..., Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow };

await using var tx = await db.Database.BeginTransactionAsync(ct);
try
{
    db.Plazas.Add(plaza);
    await db.SaveChangesAsync(ct); // el indice unico rechaza el numero duplicado aqui (carrera)
    db.MovimientosPlaza.Add(Snapshot(plaza, TipoMovimientoPlaza.Creacion, datos.Justificacion, datos.Fecha, usuarioId));
    db.Bitacora.Add(Auditoria(inst, usuarioId, plaza, TipoMovimientoPlaza.Creacion));
    await db.SaveChangesAsync(ct);
    await tx.CommitAsync(ct);
    return (ResultadoPlaza.Ok, plaza);
}
catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
{
    return (ResultadoPlaza.NumeroDuplicado, null);
}
```
Movimiento tipado — el que mutaría los campos presupuestarios:
```csharp
public Task<ResultadoPlaza> CambiarPresupuestoAsync(long inst, long? usuarioId, long plazaId, string? categoria, decimal? monto, string? partida, string justificacion, DateOnly fecha, CancellationToken ct = default) =>
    MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.CambioPresupuesto, justificacion, fecha, plaza =>
    {
        plaza.CategoriaSalarial = categoria;
        plaza.MontoBase = monto;
        plaza.Partida = partida;
        return Task.FromResult<ResultadoPlaza?>(null);
    }, ct);
```
`Snapshot` (líneas 248-265): `new() { InstitucionId = plaza.InstitucionId, PlazaId = plaza.Id, Tipo = tipo, Fecha = fecha, Justificacion = justificacion, UnidadId = plaza.UnidadId, Clase = plaza.Clase, Jornada, Condicion, CategoriaSalarial, MontoBase, Partida, Estado, RegistradoPor = usuarioId, FechaCreacion = DateTimeOffset.UtcNow }`. `Auditoria` (267-276):
```csharp
private static Bitacora Auditoria(long inst, long? usuarioId, Plaza plaza, TipoMovimientoPlaza tipo) => new()
{
    InstitucionId = inst,
    UsuarioId = usuarioId,
    Accion = "plaza_" + tipo.ToString().ToLowerInvariant(),
    Entidad = "Plaza",
    EntidadId = plaza.Id.ToString(Inv),
    ValorNuevo = $"{{\"numero\":\"{plaza.Numero}\",\"estado\":\"{plaza.Estado}\"}}",
    Fecha = DateTimeOffset.UtcNow,
};
```
DI: `API/Program.cs:79` `builder.Services.AddScoped<Gente360.Dominio.Plazas.IPlazaRepositorio, Gente360.Infraestructura.Plazas.PlazaRepositorio>();`; mapeo `Program.cs:351` `app.MapPlazas();`.
Otros consumidores de plazas: `Infraestructura/Equipo/EquipoConsulta.cs` y `Infraestructura/Constancias/ServicioConstancias.cs` (inyectan `IPlazaRepositorio`); `PlazaFila`/`PlazaDetalle` son records posicionales → agregar campos al FINAL y actualizar constructores/tests.

### 3.4 `PlazasEndpoints` (`API/Endpoints/PlazasEndpoints.cs`)
```csharp
public const string Recurso = "plazas";

public sealed record PlazaAltaSolicitud(
    string? Numero, string? Clase, string? Jornada, long? UnidadId, string? Condicion,
    string? CategoriaSalarial, decimal? MontoBase, string? Partida, string? Justificacion, DateOnly? Fecha);
public sealed record TrasladoSolicitud(long? UnidadId, string? Justificacion, DateOnly? Fecha);
public sealed record ReclasificacionSolicitud(string? Clase, string? Jornada, string? Condicion, string? Justificacion, DateOnly? Fecha);
public sealed record PresupuestoSolicitud(string? CategoriaSalarial, decimal? MontoBase, string? Partida, string? Justificacion, DateOnly? Fecha);
public sealed record MovimientoSolicitud(string? Justificacion, DateOnly? Fecha);

var lectura = app.MapGroup("/plazas").RequireAuthorization().RequierePermiso(Recurso, "ver");
var escritura = app.MapGroup("/plazas").RequireAuthorization().RequierePermiso(Recurso, "gestionar");
```
Rutas: `GET /plazas` (numero, clase, unidadId, estado, ocupacion, pagina, tamano), `GET /plazas/{id:long}`, `GET /plazas/dotacion`, `GET /plazas/dotacion.csv`; `POST /plazas`, `POST /plazas/{id}/trasladar|reclasificar|presupuesto|congelar|reactivar|eliminar`. **No hay PUT genérico**: toda mutación es un movimiento con justificación obligatoria.
Create:
```csharp
escritura.MapPost("", async (PlazaAltaSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj,
    IContextoUsuario usuario, CancellationToken ct) =>
{
    if (Vacio(s.Numero) is not { } numero || Vacio(s.Clase) is not { } clase || Vacio(s.Jornada) is not { } jornada)
        return Results.BadRequest(new { error = "N\u00famero, clase y jornada son obligatorios." });
    if (!TryCondicion(s.Condicion, out var condicion))
        return Results.BadRequest(new { error = "La condici\u00f3n no es v\u00e1lida." });
    if (Vacio(s.Justificacion) is not { } just)
        return Results.BadRequest(new { error = "La justificaci\u00f3n es obligatoria." });
    if (s.MontoBase is < 0)
        return Results.BadRequest(new { error = "El monto base no puede ser negativo." });

    var datos = new PlazaAltaDatos(numero, clase, jornada, s.UnidadId, condicion, Vacio(s.CategoriaSalarial), s.MontoBase,
        Vacio(s.Partida), just, s.Fecha ?? reloj.HoyCR());
    var (res, plaza) = await repo.CrearAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, datos, ct);
    return res == ResultadoPlaza.Ok ? Results.Created($"/plazas/{plaza!.Id}", plaza) : Mapear(res);
});
```
Mapeo de resultados:
```csharp
private static IResult Mapear(ResultadoPlaza r) => r switch
{
    ResultadoPlaza.Ok => Results.Ok(),
    ResultadoPlaza.NoEncontrada => Results.NotFound(),
    ResultadoPlaza.UnidadInvalida => Results.BadRequest(new { error = "La unidad indicada no existe." }),
    ResultadoPlaza.NumeroDuplicado => Results.Conflict(new { error = "Ya existe una plaza con ese n\u00famero." }),
    ResultadoPlaza.PlazaEliminada => Results.Conflict(new { error = "La plaza est\u00e1 eliminada y no admite movimientos." }),
    ResultadoPlaza.RequiereVacante => Results.Conflict(new { error = "La plaza est\u00e1 ocupada: el movimiento requiere que est\u00e9 vacante." }),
    _ => Results.Conflict(new { error = "El movimiento no es v\u00e1lido para el estado actual de la plaza." }),
};
private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
```
Movimientos usan `Mover(s.Justificacion, j => repo.XxxAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, ..., j, s.Fecha ?? reloj.HoyCR(), ct))`, que devuelve 400 si no hay justificación. La institución sale SIEMPRE de `ctx.InstitucionId!.Value`.

### 3.5 Cómo se agrega una columna a una tabla existente
**Migraciones EF generadas** (`dotnet ef migrations add`; actualizan `Gente360DbContextModelSnapshot.cs`). NO hay scripts idempotentes `IF COL_LENGTH` en este repo (eso es SIGESTI/SQL Server). Mínimo (`MIG/20261202182837_AccionPersonalPlazaDestino.cs`):
```csharp
protected override void Up(MigrationBuilder migrationBuilder)
{
    migrationBuilder.AddColumn<long>(
        name: "plaza_id_destino",
        table: "solicitud_accion_personal",
        type: "bigint",
        nullable: true);
}
protected override void Down(MigrationBuilder migrationBuilder)
{
    migrationBuilder.DropColumn(
        name: "plaza_id_destino",
        table: "solicitud_accion_personal");
}
```
String: `migrationBuilder.AddColumn<string>(name: "estado_civil", table: "persona", type: "character varying(20)", maxLength: 20, nullable: true);` (Inc18).
Columna + índice + FK compuesta (patrón `nombramiento.plaza_id`, `MIG/20261202173204_Plazas.cs:15-19, 97-100, 123-129`):
```csharp
migrationBuilder.AddColumn<long>(name: "plaza_id", table: "nombramiento", type: "bigint", nullable: true);
migrationBuilder.CreateIndex(
    name: "IX_nombramiento_plaza_id_institucion_id",
    table: "nombramiento",
    columns: new[] { "plaza_id", "institucion_id" });
migrationBuilder.AddForeignKey(
    name: "FK_nombramiento_plaza_plaza_id_institucion_id",
    table: "nombramiento",
    columns: new[] { "plaza_id", "institucion_id" },
    principalTable: "plaza",
    principalColumns: new[] { "id", "institucion_id" },
    onDelete: ReferentialAction.Restrict);
```
RLS y GRANT son a nivel de tabla: las columnas agregadas a `plaza` los heredan (no repetir).

---

## 4. Endpoints de configuración / CRUD admin

### 4.1 Gating (`API/Seguridad/ActorHelper.cs`, líneas 32, 45, 56)
```csharp
/// exige recurso.accion solo en escritura (lectura = solo autenticado)
public static RouteGroupBuilder RequierePermisoEscritura(this RouteGroupBuilder g, string recurso, string accion) =>
    g.AddEndpointFilter(async (ctx, next) =>
    {
        var http = ctx.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
            return await next(ctx);
        var actor = await CargarAsync(http, http.RequestAborted);
        var puede = actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion);
        return puede ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
    });

/// exige recurso.accion en TODOS los metodos (lectura incluida); mismo cuerpo sin el bypass de GET/HEAD
public static RouteGroupBuilder RequierePermiso(this RouteGroupBuilder g, string recurso, string accion) => ...

/// solo admin de institucion (lectura y escritura)
public static RouteGroupBuilder RequiereAdminInstitucion(this RouteGroupBuilder g) =>
    g.AddEndpointFilter(async (ctx, next) =>
    {
        var actor = await CargarAsync(ctx.HttpContext, ctx.HttpContext.RequestAborted);
        return actor is not null && EsAdminInstitucion(actor) ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
    });
```
`IAutorizacion.Puede` da bypass al admin de institución (rol `EsAdmin`). **Convención de config: `RequierePermiso("<recurso>","configurar")`** (incapacidades, acciones-personal, horas-extra, vacaciones, permisos, asistencia); `catalogos.editar` con `RequierePermisoEscritura` para los catálogos simples (lectura abierta a cualquier autenticado); `RequiereAdminInstitucion()` solo para parametrización/roles. Inc 20: `RequierePermiso("clasificacion","administrar")` para CRUD, y lectura para selectores vía `clasificacion.ver` o `RequierePermisoEscritura`.

### 4.2 Patrón CRUD con repositorio + bitácora: `IncapacidadesConfigEndpoints.cs`
```csharp
public static class IncapacidadesConfigEndpoints
{
    public const string Recurso = "incapacidades";
    public const string Accion = "configurar";

    public sealed record TipoAlta(string? Nombre, string? Codigo, string? Emisora, decimal? PorcentajeSubsidio,
        int? DiasComplemento, bool? CuentaAntiguedad, bool? Activo);
    public sealed record TipoDto(long Id, string Nombre, string Codigo, string Emisora, decimal? PorcentajeSubsidio,
        int? DiasComplemento, bool CuentaAntiguedad, bool Activo);

    public static void MapIncapacidadesConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/incapacidades/config/tipos").RequireAuthorization().RequierePermiso(Recurso, Accion);

        g.MapGet("/", async (bool? soloActivos, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, soloActivos ?? false, ct)).Select(Dto)));

        g.MapPost("/", async (TipoAlta a, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (Validar(a, out var emisora) is { } err) return err;
            var inst = ctx.InstitucionId!.Value;
            if (await Duplicado(repo, inst, null, a, ct) is { } dup) return dup;
            var t = new TipoIncapacidad
            {
                InstitucionId = inst, Nombre = a.Nombre!.Trim(), Codigo = a.Codigo!.Trim(), Emisora = emisora,
                PorcentajeSubsidio = a.PorcentajeSubsidio, DiasComplemento = a.DiasComplemento,
                CuentaAntiguedad = a.CuentaAntiguedad ?? true, Activo = a.Activo ?? true,
            };
            return await Guardar(async () =>
            {
                await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/incapacidades/config/tipos/{t.Id}", Dto(t));
            });
        });

        g.MapPut("/{id:long}", async (long id, TipoAlta a, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();          // otra institucion => 404 (RLS + filtro)
            if (Validar(a, out var emisora) is { } err) return err;
            if (await Duplicado(repo, inst, id, a, ct) is { } dup) return dup;
            actual.Nombre = a.Nombre!.Trim();
            ...
            actual.Activo = a.Activo ?? actual.Activo;
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(actual, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(Dto(actual));
            });
        });
    }
```
Validación/errores:
```csharp
private static IResult Invalido(string campo, string mensaje) =>
    Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });   // 400 ProblemDetails

if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
    return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");

// duplicado => 409 con { error }; chequeo case-insensitive en memoria sobre ListarAsync(inst, false)
if (otros.Any(x => string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase)))
    return Results.Conflict(new { error = "Ya existe un tipo de incapacidad con ese c\u00f3digo." });

// carrera de unicidad => 409
catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
{
    return Results.Conflict(new { error = "Ya existe un registro con esos datos." });
}
```
**Códigos:** validación de forma = **400** (`ValidationProblem` en config/catálogos; `BadRequest(new{error})` en plazas); duplicado/estado = **409**; inexistente/otra institución = **404**; sin permiso = **403**. No se usa 422. No hay DELETE en config: se desactiva con `activo=false` por PUT. (Solo `CatalogosEndpoints.MapSimple` tiene `DELETE` soft: `x.Activo = false; ... Results.NoContent()`.)

### 4.3 Repositorio con bitácora (`Infraestructura/Incapacidades/TipoIncapacidadRepositorio.cs`)
```csharp
public sealed class TipoIncapacidadRepositorio(Gente360DbContext db) : ITipoIncapacidadRepositorio
{
    public async Task<IReadOnlyList<TipoIncapacidad>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) =>
        await db.TiposIncapacidad.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivos || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public Task<TipoIncapacidad?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.TiposIncapacidad.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<long> CrearAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposIncapacidad.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_incapacidad_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposIncapacidad.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_incapacidad_modificacion", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(TipoIncapacidad t, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = t.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoIncapacidad).ToLowerInvariant(),
        EntidadId = t.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { codigo = t.Codigo, nombre = t.Nombre, emisora = t.Emisora.ToString(), ... }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
```
`Bitacora` (`Dominio/Seguridad/Bitacora.cs`): `Id, InstitucionId?, UsuarioId?, Accion, Entidad, EntidadId?, ValorAnterior?, ValorNuevo?, Fecha` (insert-only para `gente360_app`).
DI/mapeo: `Program.cs:141` `builder.Services.AddScoped<...ITipoIncapacidadRepositorio, ...TipoIncapacidadRepositorio>();` y `Program.cs:323` `app.MapIncapacidadesConfig();`.

### 4.4 Catálogo simple genérico (sin bitácora) — `CatalogosEndpoints.MapSimple<T>` (`API/Endpoints/CatalogosEndpoints.cs:98-137`)
```csharp
public const string Recurso = "catalogos";
public const string Accion = "editar";
public sealed record SimpleAlta(string? Codigo, string? Nombre, bool? Activo);
public sealed record SimpleDto(long Id, string Codigo, string Nombre, bool Activo);

// Lectura: cualquier usuario autenticado. Escritura: permiso catalogos.editar dentro de una institucion.
var g = app.MapGroup("/catalogos").RequireAuthorization().RequierePermisoEscritura(Recurso, Accion);
MapSimple<ClasePuesto>(g.MapGroup("/clases-puesto"), "/catalogos/clases-puesto");
MapSimple<TipoDocumental>(g.MapGroup("/tipos-documentales"), "/catalogos/tipos-documentales");

g.MapPost("/", async (SimpleAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
{
    if (Validar(a.Codigo, a.Nombre) is { } err) return err;
    var x = new T
    {
        InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(),
        Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? true,
    };
    db.Set<T>().Add(x);
    return await Guardar(db, ct, () => Results.Created($"{ruta}/{x.Id}", Dto(x)));
});
```
Validación y `Guardar` de este archivo: código obligatorio ≤50, nombre obligatorio ≤200 (`Invalido(...)` → 400); `Guardar` captura `UniqueViolation` → 409 "Ya existe un registro con ese código." y `ForeignKeyViolation` → 409/400. Si se extiende `ClasePuesto` con más campos, `SimpleAlta/SimpleDto/MapSimple<T>` no alcanzan: grupo propio.

---

## 5. Seed de permisos en migración

Tabla `permiso` es GLOBAL (sin `institucion_id`, sin RLS), única `(recurso, accion)`.

`MIG/20261201120000_ReportesPermiso.cs` (migración solo-permiso, plantilla completa):
```csharp
protected override void Up(MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('reportes','ver') ON CONFLICT (recurso, accion) DO NOTHING;");
}
protected override void Down(MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql("DELETE FROM rol_permiso WHERE permiso_id IN (SELECT id FROM permiso WHERE recurso = 'reportes' AND accion = 'ver');");
    migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'reportes' AND accion = 'ver';");
}
```
Dos permisos en una sentencia (`Inc18DatosPersona`; igual `Incapacidades.cs:127`):
```csharp
migrationBuilder.Sql("INSERT INTO permiso (recurso, accion) VALUES ('discapacidad','ver'),('discapacidad','gestionar') ON CONFLICT (recurso, accion) DO NOTHING;");
```
Down de dos permisos (Inc18):
```csharp
migrationBuilder.Sql("DELETE FROM rol_permiso USING permiso WHERE rol_permiso.permiso_id = permiso.id AND permiso.recurso = 'discapacidad';");
migrationBuilder.Sql("DELETE FROM permiso WHERE recurso = 'discapacidad';");
```
**Naming:** `recurso` = sustantivo kebab-case minúscula (`plazas`, `incapacidades`, `acciones-personal`, `horas-extra`, `discapacidad`, `reportes`, `catalogos`); `accion` = verbo corto (`ver`, `gestionar`, `configurar`, `registrar`, `editar`, `aprobar`, `ver.todas`, `colectiva.generar`). Inc 20: `('clasificacion','ver'),('clasificacion','administrar')` encaja. La migración NO asigna permisos a roles (los admins hacen bypass; el otorgamiento a roles no-admin se hace luego por datos/script).
Los tests resuelven permisos con `db.Permisos.SingleAsync(...)`, así que el permiso debe existir en la migración.

---

## 6. Frontend admin/config UI

Estilo: `features/<modulo>/*.ts|html` con `templateUrl`, sin SCSS por componente (clases globales: `ph`, `card`, `card-pad`, `tbl`, `campo`, `inp`, `btn`, `btn-sec`, `nota n-er|n-ok|n-in`, `form-sec`, `tabs/tab`, `muted`, `row`). Alias: `@core/api/*`, `@core/auth/autorizacion`, `@shared/layout/shell.service`.

**Tope de CSS por componente:** `frontend/angular.json:45-47` (config producción) → `anyComponentStyle` `maximumWarning: "4kB"`, `maximumError: "8kB"` (el repo dice 8 kB de error, no 12). Los componentes de configuración existentes no llevan SCSS propio.

### 6.1 Componente CRUD — `FE/features/incapacidades/configuracion-incapacidades.ts`
```ts
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AltaTipoIncapacidad, IncapacidadesApi, TipoIncapacidad } from '@core/api/incapacidades.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormTipo extends AltaTipoIncapacidad { id: number | null }
type CampoNumero = 'porcentajeSubsidio' | 'diasComplemento';

const NUEVO = (): FormTipo => ({
  id: null, nombre: '', codigo: '', emisora: 'CCSS', porcentajeSubsidio: null, diasComplemento: null,
  cuentaAntiguedad: true, activo: true,
});

/** Configuracion de tipos de incapacidad. Todo exige incapacidades.configurar. */
@Component({
  selector: 'g360-config-incapacidades',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-incapacidades.html',
})
export class ConfiguracionIncapacidadesComponent implements OnInit {
  private readonly api = inject(IncapacidadesApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly tipos = signal<TipoIncapacidad[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormTipo | null>(null);
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('incapacidades.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Configuraci\u00f3n de incapacidades']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;                       // descarta respuestas viejas
    this.cargando.set(true);
    try {
      const r = await this.api.tipos();
      if (id === this.peticion) this.tipos.set(r);
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver los tipos de incapacidad'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.error.set(''); this.exito.set('');
    this.form.set(NUEVO());
  }
  protected editar(t: TipoIncapacidad): void { if (!this.puedeEditar()) return; /* limpia msgs */ this.form.set({ ...t }); }
  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }
  /** Vacio = sin valor (null); texto no numerico tambien queda null. */
  protected cambiarNumero(campo: CampoNumero, v: unknown): void {
    const s = String(v ?? '').trim();
    const n = Number(s);
    this.cambiar(campo, s === '' || !Number.isFinite(n) ? null : n);
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const nombre = f.nombre.trim();
    const codigo = f.codigo.trim();
    if (!nombre || !codigo) { this.error.set('El nombre y el c\u00f3digo son obligatorios.'); return; }
    this.error.set(''); this.exito.set('');
    this.enviando.set(true);
    try {
      const a: AltaTipoIncapacidad = { nombre, codigo, emisora: f.emisora, porcentajeSubsidio: f.porcentajeSubsidio,
        diasComplemento: f.diasComplemento, cuentaAntiguedad: f.cuentaAntiguedad, activo: f.activo };
      await (f.id === null ? this.api.crearTipo(a) : this.api.actualizarTipo(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar tipo de incapacidad'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(t: TipoIncapacidad): Promise<void> {
    if (!this.puedeEditar() || this.enviando() || !confirm(`\u00bfDesactivar \u00ab${t.nombre}\u00bb?`)) return;
    ...
    const { id, ...resto } = t;
    await this.api.actualizarTipo(id, { ...resto, activo: false });
    ...
  }
}
```
Template `configuracion-incapacidades.html` (en `.html` las tildes literales SÍ se usan; `[ngModel]` + `(ngModelChange)`, nunca `[(ngModel)]`; checkboxes `[checked]` + `(change)`):
```html
<div class="ph">
  <div>
    <h1>Configuración de incapacidades</h1>
    <div class="sub">Tipos de incapacidad: ...</div>
  </div>
  @if (puedeEditar() && !form()) {
    <div class="ph-act">
      <button type="button" class="btn" (click)="nuevo()"><span>Nuevo tipo</span></button>
    </div>
  }
</div>

@if (!puedeEditar()) {
  <div class="nota n-in" style="margin-bottom:14px">Consulta solamente: configurar incapacidades requiere el permiso «incapacidades.configurar».</div>
}
@if (error()) {
  <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div>
}
@if (exito()) {
  <div class="nota n-ok" role="status" style="margin-bottom:14px">{{ exito() }}</div>
}

@if (form(); as f) {
  <div class="card" style="margin-bottom:16px">
    <form class="card-pad" (submit)="$event.preventDefault(); guardar()" novalidate>
      <div class="form-sec" style="margin-top:0">{{ f.id === null ? 'Nuevo tipo' : 'Editar tipo' }}</div>
      <div class="campo">
        <label for="ti-nombre">Nombre</label>
        <input id="ti-nombre" class="inp" type="text" maxlength="200" name="ti-nombre" [ngModel]="f.nombre" (ngModelChange)="cambiar('nombre', $event)">
      </div>
      <div class="campo">
        <label for="ti-emisora">Emisora</label>
        <select id="ti-emisora" class="inp" name="ti-emisora" [ngModel]="f.emisora" (ngModelChange)="cambiar('emisora', $event)">
          <option value="CCSS">CCSS</option>
          <option value="INS">INS</option>
        </select>
      </div>
      <div class="campo">
        <label for="ti-pct">Porcentaje de subsidio (0 a 100; vacío = sin porcentaje)</label>
        <input id="ti-pct" class="inp" type="number" min="0" max="100" step="0.01" name="ti-pct" [ngModel]="f.porcentajeSubsidio" (ngModelChange)="cambiarNumero('porcentajeSubsidio', $event)">
      </div>
      <div class="campo">
        <label><input type="checkbox" name="ti-activo" [checked]="f.activo" (change)="cambiar('activo', $any($event.target).checked)"> Activo</label>
      </div>
      <div class="row" style="gap:10px">
        <button type="submit" class="btn" [disabled]="enviando()"><span>{{ enviando() ? 'Guardando…' : 'Guardar' }}</span></button>
        <button type="button" class="btn btn-sec" (click)="cancelar()"><span>Cancelar</span></button>
      </div>
    </form>
  </div>
}

<div class="card">
  <table class="tbl">
    <thead><tr><th>Tipo</th><th>Código</th><th>Emisora</th>...<th></th></tr></thead>
    <tbody>
      @for (t of tipos(); track t.id) {
        <tr>
          <td>{{ t.nombre }}</td>
          ...
          <td>
            @if (puedeEditar()) {
              <button type="button" class="btn btn-sec" (click)="editar(t)"><span>Editar</span></button>
              @if (t.activo) {
                <button type="button" class="btn btn-sec" (click)="desactivar(t)"><span>Desactivar</span></button>
              }
            }
          </td>
        </tr>
      } @empty {
        <tr><td colspan="8" class="muted">{{ cargando() ? 'Cargando…' : 'No hay tipos de incapacidad.' }}</td></tr>
      }
    </tbody>
  </table>
</div>
```
Pestañas/secciones en un solo componente: `features/parametrizacion/catalogos.ts` (`type Seccion = 'unidades' | 'clases' | 'tipos'`, `secciones = [{ id, texto, nueva }]`, `seccion = signal<Seccion>('unidades')`, `puedeEditar() { return this.auth.tienePermiso('catalogos.editar'); }`). Markup de pestañas (`parametrizacion.html`): `<div class="tabs" role="tablist">@for (p of pestanas; track p.id) { <button type="button" class="tab" role="tab" [class.on]="pestana() === p.id" [attr.aria-selected]="pestana() === p.id" (click)="elegir(p.id)"><span>{{ p.texto }}</span></button> }</div>`. **Hoy `ClasePuesto` se edita en esa sección "Clases de puesto" (gate `catalogos.editar`).**

### 6.2 API service (`FE/core/api/incapacidades.api.ts`)
```ts
import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EmisoraIncapacidad = 'CCSS' | 'INS';
export interface AltaTipoIncapacidad {
  nombre: string; codigo: string; emisora: EmisoraIncapacidad; porcentajeSubsidio: number | null;
  diasComplemento: number | null; cuentaAntiguedad: boolean; activo: boolean;
}
export interface TipoIncapacidad extends AltaTipoIncapacidad { id: number }

const B = '/incapacidades/config/tipos';

/** Configuracion de tipos de incapacidad (todo exige incapacidades.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class IncapacidadesApi {
  private readonly api = inject(ApiService);

  tipos(soloActivos = false): Promise<TipoIncapacidad[]> { return this.api.get(B + (soloActivos ? '?soloActivos=true' : '')); }
  crearTipo(a: AltaTipoIncapacidad): Promise<TipoIncapacidad> { return this.api.post(B, a); }
  actualizarTipo(id: number, a: AltaTipoIncapacidad): Promise<TipoIncapacidad> { return this.api.put(`${B}/${id}`, a); }
}
```
`ApiService` (`core/api/api.ts`) expone `get/post/put/delete` → `Promise<T>`. Errores: `mensajeAccion(e, 'verbo en infinitivo')`. Tipos de Plaza en `core/api/plazas.api.ts` (`PlazaFila`, `Plaza`, `PlazaAlta`, `PresupuestoDto`, ... uniones de string para enums) — hay que extenderlos con los campos nuevos.

### 6.3 Registro de ruta y menú
`FE/app.routes.ts` (hijas del shell; guards `permisoGuard('recurso.accion')`, `adminInstitucionGuard`, `adminPlataformaGuard`):
```ts
import { ConfiguracionIncapacidadesComponent } from '@features/incapacidades/configuracion-incapacidades';
...
{ path: 'catalogos', component: CatalogosComponent },
{ path: 'incapacidades/configuracion', component: ConfiguracionIncapacidadesComponent, canActivate: [permisoGuard('incapacidades.configurar')] },
{ path: 'plazas', component: PlazasTableroComponent, canActivate: [permisoGuard('plazas.ver')] },
{ path: 'plazas/lista', component: PlazasListaComponent, canActivate: [permisoGuard('plazas.ver')] },
{ path: 'plazas/nueva', component: PlazaFormComponent, canActivate: [permisoGuard('plazas.gestionar')] },
{ path: 'plazas/:id', component: PlazaDetalleComponent, canActivate: [permisoGuard('plazas.ver')] },   // estaticas ANTES de ':id'
```
Menú lateral `FE/shared/layout/shell.ts:47,90`:
```ts
{ t: 'Plazas', i: 'exp', ruta: '/plazas', permiso: 'plazas.ver' },
{ t: 'Config. incapacidades', i: 'vac', ruta: '/incapacidades/configuracion', permiso: 'incapacidades.configurar' },
```
**Gating UI:** `Autorizacion.tienePermiso('recurso.accion')` (`core/auth/autorizacion.ts:29-34`):
```ts
tienePermiso(permiso: string): boolean {
  const u = this.sesion.usuario();
  if (!u || u.institucionId === null) return false;
  if (u.permisos) return u.permisos.includes('*') || u.permisos.includes(permiso);
  return this.esAdminInstitucion();
}
```
Cada componente lleva `*.spec.ts` (ver `configuracion-incapacidades.spec.ts`, `plazas-lista.spec.ts`).

---

## 7. CSV / import

**Escritura** (`Dominio/Reportes/CsvEscribir.cs`, pura; BOM UTF-8 + CRLF + neutralización de fórmulas con prefijo `'`):
```csharp
public static class CsvEscribir
{
    private const string Bom = "\uFEFF";
    private const string Crlf = "\r\n";
    private static readonly char[] Especiales = { ',', '"', '\r', '\n' };

    public static string Campo(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return "";
        if (ParecerFormula(valor)) valor = "'" + valor;
        if (valor.IndexOfAny(Especiales) < 0) return valor;
        return "\"" + valor.Replace("\"", "\"\"") + "\"";
    }

    private static bool ParecerFormula(string valor)
    {
        var c0 = valor[0];
        if (c0 is '=' or '@' or '\t' or '\r') return true;
        if (c0 is '+' or '-')
            return !decimal.TryParse(valor, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
        return false;
    }

    public static string Generar(IEnumerable<string> encabezados, IEnumerable<IReadOnlyList<string>> filas)
    {
        var sb = new StringBuilder(Bom);
        sb.Append(string.Join(",", encabezados.Select(Campo))).Append(Crlf);
        foreach (var fila in filas)
            sb.Append(string.Join(",", fila.Select(Campo))).Append(Crlf);
        return sb.ToString();
    }
}
```
Uso (`PlazasEndpoints` `/dotacion.csv`):
```csharp
lectura.MapGet("/dotacion.csv", async (HttpContext http, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj, CancellationToken ct) =>
{
    var corte = reloj.HoyCR();
    var filas = await repo.DotacionAsync(ctx.InstitucionId!.Value, null, corte, ct);
    http.Response.Headers.Append("Content-Disposition", $"attachment; filename=\"plazas-dotacion-{corte:yyyy-MM-dd}.csv\"");
    var csv = CsvEscribir.Generar(
        ["Unidad", "Plazas", "Ocupadas", "Vacantes", "Congeladas", "Monto autorizado", "Monto ocupado"],
        filas.Select(f => (IReadOnlyList<string>)[f.Unidad, Num(f.Plazas), Num(f.Ocupadas), Num(f.Vacantes), Num(f.Congeladas),
            f.MontoAutorizado.ToString(CultureInfo.InvariantCulture), f.MontoOcupado.ToString(CultureInfo.InvariantCulture)]));
    return Results.Text(csv, "text/csv; charset=utf-8");
});
```
Otros usos: `API/Endpoints/ReportesEndpoints.cs`, `Infraestructura/Reportes/ReportesConsulta.cs`. Tests: `Unidad/Reportes/CsvEscribirTests.cs`, `Integracion/ReportesCsvTests.cs`, `Integracion/PlazasEndpointsTests.cs`.

**Lectura/parseo CSV: NO existe nada reutilizable.** Búsqueda en `backend/src` (`ReadAllLines|TextFieldParser|Split(','|CsvHelper|StreamReader`) → 0 coincidencias; sin paquete CSV en los csproj; sin endpoint de importación masiva (el único upload es de documentos del expediente). El importador de la Relación de Puestos necesita un **parser RFC-4180 propio** (comillas, `""`, saltos de línea dentro de campo, BOM, separador `,` o `;`), p. ej. `Dominio/Reportes/CsvLeer.cs` (puro, con tests en `Unidad/Reportes/`), simétrico a `CsvEscribir`.

---

## 8. Tests (backend)

Proyecto `backend/tests/Gente360.Pruebas` (xUnit; `Integracion/` y `Unidad/`). Harness:
- `Integracion/PostgresFixture.cs`: Postgres en contenedor; ejecuta `await admin.Database.MigrateAsync();` (TODAS las migraciones: de ahí salen RLS, GRANT y permisos); expone `CadenaAdmin` (superusuario) y `CadenaApp` (rol `gente360_app`, sujeto a RLS). Cada clase: `IClassFixture<PostgresFixture>`.
- `DatosTenant` (`Integracion/CatalogosTests.cs:13-71`):
```csharp
public sealed class DatosTenant(PostgresFixture pg)
{
    public Gente360DbContext Admin() =>
        new(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(pg.CadenaAdmin).Options);

    public async Task<long> Institucion(string codigo) { ... get-or-create por Codigo ... }

    public async Task<long> Usuario(long institucionId, string correo, bool admin = false, params (string Recurso, string Accion)[] permisos)
    // CrearUsuario: Rol + Usuario + UsuarioRol + RolPermiso, con
    //   var p = await db.Permisos.SingleAsync(x => x.Recurso == recurso && x.Accion == accion);   <-- el permiso DEBE existir (migracion)

    public HttpClient Cliente(long usuarioId, long institucionId)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuarioId.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", institucionId.ToString());
        return c;
    }
}
```
Auth de pruebas = headers `X-Usuario`/`X-Institucion` (sin JWT). Usar códigos de institución únicos por test (`"ic-ok"`, `"plz-e-" + tag`).

### 8.1 Test de config representativo — `Integracion/IncapacidadesConfigEndpointsTests.cs` (clonar)
```csharp
public class IncapacidadesConfigEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/incapacidades/config/tipos";

    private record Alta(string? Nombre, string? Codigo, string? Emisora, decimal? PorcentajeSubsidio, int? DiasComplemento,
        bool? CuentaAntiguedad, bool? Activo);
    private record Dto(long Id, string Nombre, string Codigo, string Emisora, decimal? PorcentajeSubsidio, int? DiasComplemento,
        bool CuentaAntiguedad, bool Activo);

    private async Task<HttpClient> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("incapacidades", "configurar"))
            : await d.Usuario(inst, "c@" + codigo + ".test");
        return d.Cliente(u, inst);
    }

    [Fact]
    public async Task Crea_tipo_201_y_expone_emisora_como_string()
    {
        var c = await Entorno("ic-ok");
        var r = await c.PostAsJsonAsync(Ruta, Tipo(dias: 3));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal("CCSS", dto.Emisora);
        ...
    }

    [Fact] public async Task Nombre_o_codigo_duplicado_da_409() { ... Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Tipo("A", "BBB"))).StatusCode); ... }
    [Theory][InlineData(-1)][InlineData(100.5)] public async Task Porcentaje_fuera_de_rango_da_400(double pct) { ... HttpStatusCode.BadRequest ... }
    [Fact] public async Task Put_desactiva_y_soloActivos_lo_oculta() { ... }

    [Fact]
    public async Task Sin_permiso_todos_los_verbos_dan_403()
    {
        var c = await Entorno("ic-403", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(Ruta, Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta + "/1", Tipo())).StatusCode);
    }

    [Fact]
    public async Task Put_de_tipo_de_otra_institucion_da_404()
    {
        var ca = await Entorno("ic-xa");
        var cb = await Entorno("ic-xb");
        var idB = (await (await cb.PostAsJsonAsync(Ruta, Tipo())).Content.ReadFromJsonAsync<Dto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/{idB}", Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/999999", Tipo())).StatusCode);
    }
}
```
Plazas (`Integracion/PlazasEndpointsTests.cs`): `Armar(tag)` crea `Mundo(Datos, Inst, Rh, SoloVer, Sin)` con `("plazas","ver"),("plazas","gestionar")`; siembra directa con `d.Admin()` (p. ej. `SembrarUnidad`); helper `Alta(...)` anónimo con `condicion = "Propiedad"`, `justificacion`, `fecha`. Pruebas de esquema/RLS/no-fuga por módulo: `NoFugaTests.cs`, `IncapacidadesNoFugaTests.cs`, `*EsquemaTests.cs` (p. ej. `DatosPersonaEsquemaTests.cs`) — replicar para las tablas nuevas. Unitarias puras: `Unidad/Reportes/CsvEscribirTests.cs` (modelo para `CsvLeer`).

---

## Gotchas for Inc 20

1. **`ClasePuesto` YA existe** (`clase_puesto`, `ICatalogoSimple`, ruta `/catalogos/clases-puesto` con gate `catalogos.editar`, UI en `Catalogos`). `Plaza.Clase` y `MovimientoPlaza.Clase` son `string(200)` libre, NO FK. Decidir: (a) ampliar `ClasePuesto` con columnas nuevas (deja de servir `ConfigurarSimple`/`MapSimple<T>`/`SimpleDto`), o (b) entidad nueva y migrar. Conservar `Plaza.Clase` string como respaldo/legado mientras `ClaseDePuestoId` sea nullable; no borrarlo (snapshots y consumidores).
2. **AK**: `Plaza` SÍ tiene `HasAlternateKey(Id, InstitucionId)`. `ClasePuesto` NO la tiene (solo `TipoDocumental`, `DB:1235`). Las FK nuevas de Plaza (`ClaseDePuestoId`, `EspecialidadId`, `CategoriaSalarialId`) deben ser **FK compuestas `(x_id, institucion_id)` → `(id, institucion_id)`** con `DeleteBehavior.Restrict` (las FK no respetan RLS); cada catálogo destino necesita `HasAlternateKey(x => new { x.Id, x.InstitucionId })` (agregarla a `ClasePuesto`). Un `x_id` NULL desactiva la FK compuesta (MATCH SIMPLE), correcto para nullable.
3. **Enums = string** (`HasConversion<string>().HasMaxLength(n)`); DTOs reciben `string?` y se parsean con `Enum.TryParse(..., true)` + `IsDefined` + rechazo de numéricos; en TS, unión de strings.
4. **Migración**: `dotnet ef migrations add Inc20ClasificacionPuestos` (EF-generada; NO EnsureCreated ni scripts idempotentes; actualiza el `ModelSnapshot`). En `Up`, agregar a mano el `foreach` de RLS+GRANT por cada tabla NUEVA (§1.4) y el `INSERT INTO permiso ... ON CONFLICT DO NOTHING` (§5), con su `Down`. Columnas añadidas a `plaza` heredan RLS/GRANT (no repetir). La última migración es `20261215165721_Inc18DatosPersona`; usar timestamp posterior.
5. **`MovimientoPlaza` es append-only snapshot**: columnas nuevas de Plaza que cambian por `reclasificar`/`presupuesto` exigen espejo en `MovimientoPlaza` (+ `Snapshot()`, Fluent, migración) y actualizar `PlazaAltaDatos`, `PlazaFila`, endpoints y `plazas.api.ts` (records posicionales → ripple en `EquipoConsulta`, `ServicioConstancias` y tests). `Partida` actual es string libre (100): los campos presupuestarios estructurados deben convivir con `Partida` legacy (decidir derivación).
6. **Plaza no tiene PUT**: todo cambio es un movimiento tipado con justificación obligatoria + bitácora. Un importador de Relación de Puestos debería pasar por `IPlazaRepositorio` (Creacion/Reclasificacion/CambioPresupuesto por fila) y no escribir directo al DbSet.
7. **Admin gating**: CRUD con `RequierePermiso("clasificacion","administrar")` (lectura y escritura exigen el permiso, como `incapacidades.configurar`). Los selectores del formulario de plaza (usuarios con solo `plazas.gestionar`) necesitan LEER los catálogos: exponer lectura bajo `clasificacion.ver`/`plazas.ver`, o usar `RequierePermisoEscritura` (lectura libre a autenticados, como `/catalogos`). Admins hacen bypass; la migración NO otorga permisos a roles.
8. **Errores**: 400 `ValidationProblem` (config) o `BadRequest(new{error})` (plazas); 409 duplicado/estado (chequeo previo case-insensitive + captura de `UniqueViolation`); 404 cross-institución; 403 sin permiso; no se usa 422.
9. **RLS y FKs**: todo repo filtra `InstitucionId == inst` además de RLS; validar a mano que cada FK (clase/especialidad/categoría) sea de la institución (patrón `db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == inst)`), con un `ResultadoPlaza` nuevo (p. ej. `ClasificacionInvalida`) y ampliando `Mapear`.
10. **Frontend**: sin `[(ngModel)]`; `cambiar(campo, $event)` sobre `signal<Form|null>`; checkboxes `[checked]`+`(change)`; strings en `.ts` con escapes `\u00xx` (tildes literales solo en `.html` con `templateUrl`); CSS por componente: warning 4 kB / error 8 kB (angular.json) → sin SCSS propio. Ruta nueva = import + entrada en `app.routes.ts` (estáticas antes de `:id`) + ítem en `shell.ts` con `permiso`.
11. **CSV**: no hay lector; construir `CsvLeer` propio (BOM, `;`/`,`, comillas, límite de tamaño). `CsvEscribir.Campo` antepone `'` a valores que parecen fórmulas: en un round-trip exportar→reimportar un `'` inicial puede aparecer en los datos.
12. **Tests de esquema/no-fuga**: agregar equivalentes para tablas nuevas (RLS habilitada, GRANT correcto, aislamiento entre instituciones) además de los de endpoints (201/lista, 409, 400, PUT desactiva, 403 en todos los verbos, 404 cross-institución).
