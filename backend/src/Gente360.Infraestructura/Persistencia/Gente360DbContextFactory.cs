using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>Solo para herramientas de diseno (dotnet ef). No usa datos reales.</summary>
public class Gente360DbContextFactory : IDesignTimeDbContextFactory<Gente360DbContext>
{
    public Gente360DbContext CreateDbContext(string[] args)
    {
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>()
            .UseNpgsql("Host=localhost;Database=gente360_diseno")
            .Options;
        return new Gente360DbContext(opciones);
    }
}
