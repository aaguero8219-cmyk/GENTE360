using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gente360.Pruebas.Integracion;

public sealed class ContextoPrueba : IContextoInstitucion
{
    public long? InstitucionId { get; set; }
}

/// <summary>
/// Postgres en contenedor. Las migraciones se aplican con el admin (superusuario);
/// el DbContext de las pruebas se conecta con el ROL DE APP (no propietario, sin BYPASSRLS).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public string CadenaAdmin { get; private set; } = "";
    public string CadenaApp { get; private set; } = "";

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        CadenaAdmin = _pg.GetConnectionString();

        var opcionesAdmin = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(CadenaAdmin).Options;
        await using (var admin = new Gente360DbContext(opcionesAdmin))
            await admin.Database.MigrateAsync();

        // Segundo contexto (esquema planilla), DESPUES del primero: este crea el rol gente360_app que aquel necesita.
        await using (var adminPl = new PlanillasDbContext(OpcionesPlanillas(CadenaAdmin)))
            await adminPl.Database.MigrateAsync();

        // La migracion crea el rol sin contrasena (nada secreto en el repo); aqui se le da una aleatoria.
        var clave = Guid.NewGuid().ToString("N");
        await using (var cn = new NpgsqlConnection(CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"ALTER ROLE gente360_app PASSWORD '{clave}'", cn);
            await cmd.ExecuteNonQueryAsync();
        }

        var b = new NpgsqlConnectionStringBuilder(CadenaAdmin)
        {
            Username = "gente360_app",
            Password = clave,
            MaxPoolSize = 1, // fuerza reutilizar la MISMA conexion fisica (prueba del pool)
            NoResetOnClose = true, // Npgsql NO hace DISCARD ALL: la prueba ejercita el reseteo del interceptor
        };
        CadenaApp = b.ConnectionString;
    }

    public Gente360DbContext CrearContextoApp(IContextoInstitucion contexto)
    {
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>()
            .UseNpgsql(CadenaApp)
            .AddInterceptors(new InstitucionConnectionInterceptor(contexto))
            .Options;
        return new Gente360DbContext(opciones);
    }

    private static DbContextOptions<PlanillasDbContext> OpcionesPlanillas(string cadena, IContextoInstitucion? contexto = null)
    {
        var b = new DbContextOptionsBuilder<PlanillasDbContext>()
            .UseNpgsql(cadena, n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema));
        if (contexto is not null) b.AddInterceptors(new InstitucionConnectionInterceptor(contexto));
        return b.Options;
    }

    public PlanillasDbContext CrearPlanillasApp(IContextoInstitucion contexto) => new(OpcionesPlanillas(CadenaApp, contexto));

    public async Task DisposeAsync() => await _pg.DisposeAsync();
}

/// <summary>Fabrica de contextos de app (con interceptor) para servicios que abren su propio contexto.</summary>
public sealed class FabricaContextoPrueba(PostgresFixture bd, IContextoInstitucion ctx) : IDbContextFactory<Gente360DbContext>
{
    public Gente360DbContext CreateDbContext() => bd.CrearContextoApp(ctx);
}
