using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>
/// Segundo contexto: el modulo de planillas/nomina vive en el esquema PostgreSQL <c>planilla</c>, con su propio historial
/// de migraciones (<c>planilla.__ef_migrations_planillas</c>). Las migraciones del esquema <c>public</c> siguen en
/// <see cref="Gente360DbContext"/>; todo comando <c>dotnet ef</c> debe llevar <c>--context</c>.
/// </summary>
public class PlanillasDbContext(DbContextOptions<PlanillasDbContext> options) : DbContext(options)
{
    public const string Esquema = "planilla";
    public const string TablaHistorial = "__ef_migrations_planillas";

    protected override void OnModelCreating(ModelBuilder mb) => mb.HasDefaultSchema(Esquema);
}
