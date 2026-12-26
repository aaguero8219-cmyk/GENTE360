using Gente360.Dominio.Planillas.Parametros;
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

    public DbSet<ParametroNacional> ParametrosNacionales => Set<ParametroNacional>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.HasDefaultSchema(Esquema);

        // Nacional: SIN institucion_id. Restricciones CHECK/EXCLUDE, trigger, RLS y GRANT van por SQL en la migracion
        // Inc28ParametroNacional (EF no modela la exclusion ni las politicas).
        mb.Entity<ParametroNacional>(e =>
        {
            e.ToTable("parametro_nacional");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(60).IsRequired();
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.ValorJson).HasColumnName("valor").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde").IsRequired();
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.Property(x => x.Norma).HasColumnName("norma").HasMaxLength(500).IsRequired();
            // NOT NULL: proteger_aprobado() compara OLD.estado <> 'Aprobado'; un NULL ahi rechazaria todo cambio.
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.PropuestoPor).HasColumnName("propuesto_por").IsRequired();
            e.Property(x => x.PropuestoEn).HasColumnName("propuesto_en").IsRequired();
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
            // Una sola propuesta viva (pendiente o aprobada) por codigo y fecha de inicio: reimportar no duplica.
            e.HasIndex(x => new { x.Codigo, x.VigenteDesde })
                .HasDatabaseName("ux_parametro_nacional_codigo_desde_vivo")
                .IsUnique()
                .HasFilter("estado <> 'Rechazado'");
        });
    }
}
