using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>Solo para herramientas de diseno (dotnet ef --context PlanillasDbContext). No usa datos reales.</summary>
public class PlanillasDbContextFactory : IDesignTimeDbContextFactory<PlanillasDbContext>
{
    public PlanillasDbContext CreateDbContext(string[] args)
    {
        var opciones = new DbContextOptionsBuilder<PlanillasDbContext>()
            .UseNpgsql("Host=localhost;Database=gente360_diseno",
                n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema))
            .Options;
        return new PlanillasDbContext(opciones);
    }
}
