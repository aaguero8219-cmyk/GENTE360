using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Persistencia;

public class Gente360DbContext(DbContextOptions<Gente360DbContext> options) : DbContext(options)
{
    public DbSet<InstitucionDemoRls> InstitucionDemoRls => Set<InstitucionDemoRls>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Soporte de pruebas de RLS (ver InstitucionDemoRls).
        modelBuilder.Entity<InstitucionDemoRls>(e =>
        {
            e.ToTable("institucion_demo_rls");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
        });
    }
}
