using Gente360.Dominio.Instituciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Persistencia;

public class Gente360DbContext(DbContextOptions<Gente360DbContext> options) : DbContext(options)
{
    public DbSet<InstitucionDemoRls> InstitucionDemoRls => Set<InstitucionDemoRls>();
    public DbSet<Institucion> Instituciones => Set<Institucion>();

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

        // Catalogo GLOBAL de tenants: sin institucion_id y sin RLS.
        modelBuilder.Entity<Institucion>(e =>
        {
            e.ToTable("institucion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PaqueteNormativo).HasColumnName("paquete_normativo").HasMaxLength(100);
            e.Property(x => x.TerminologiaJson).HasColumnName("terminologia").HasColumnType("jsonb");
            e.Property(x => x.MarcaJson).HasColumnName("marca").HasColumnType("jsonb");
            e.Property(x => x.ModulosJson).HasColumnName("modulos").HasColumnType("jsonb");
        });
    }
}
