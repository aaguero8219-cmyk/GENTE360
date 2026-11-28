using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Persistencia;

public class Gente360DbContext(DbContextOptions<Gente360DbContext> options) : DbContext(options)
{
    public DbSet<InstitucionDemoRls> InstitucionDemoRls => Set<InstitucionDemoRls>();
    public DbSet<Institucion> Instituciones => Set<Institucion>();
    public DbSet<Permiso> Permisos => Set<Permiso>();
    public DbSet<Rol> Roles => Set<Rol>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<UsuarioRol> UsuarioRoles => Set<UsuarioRol>();
    public DbSet<RolPermiso> RolPermisos => Set<RolPermiso>();
    public DbSet<Bitacora> Bitacora => Set<Bitacora>();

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
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(100);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PaqueteNormativo).HasColumnName("paquete_normativo").HasMaxLength(100);
            e.Property(x => x.TerminologiaJson).HasColumnName("terminologia").HasColumnType("jsonb");
            e.Property(x => x.MarcaJson).HasColumnName("marca").HasColumnType("jsonb");
            e.Property(x => x.ModulosJson).HasColumnName("modulos").HasColumnType("jsonb");
        });

        ConfigurarSeguridad(modelBuilder);
    }

    private static void ConfigurarSeguridad(ModelBuilder mb)
    {
        // Catalogo GLOBAL de permisos: sin institucion_id y sin RLS.
        mb.Entity<Permiso>(e =>
        {
            e.ToTable("permiso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Recurso).HasColumnName("recurso").HasMaxLength(100);
            e.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(100);
            e.Ignore(x => x.Clave);
            e.HasIndex(x => new { x.Recurso, x.Accion }).IsUnique();
        });

        mb.Entity<Rol>(e =>
        {
            e.ToTable("rol");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(100);
            e.Property(x => x.EsAdmin).HasColumnName("es_admin");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.Nombre }).IsUnique().AreNullsDistinct(false);
            e.HasMany(x => x.Permisos).WithOne(x => x.Rol).HasForeignKey(x => x.RolId);
        });

        mb.Entity<Usuario>(e =>
        {
            e.ToTable("usuario");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Correo).HasColumnName("correo").HasMaxLength(200);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.ContrasenaHash).HasColumnName("contrasena_hash").HasMaxLength(100);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.Property(x => x.TotpSecret).HasColumnName("totp_secret").HasMaxLength(100);
            e.Property(x => x.TotpUltimoStep).HasColumnName("totp_ultimo_step");
            e.Property(x => x.MfaHabilitado).HasColumnName("mfa_habilitado").HasDefaultValue(false);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.Correo }).IsUnique().AreNullsDistinct(false);
            e.HasMany(x => x.Roles).WithOne(x => x.Usuario).HasForeignKey(x => x.UsuarioId);
        });

        mb.Entity<UsuarioRol>(e =>
        {
            e.ToTable("usuario_rol");
            e.HasKey(x => new { x.UsuarioId, x.RolId });
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.RolId).HasColumnName("rol_id");
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.HasOne(x => x.Rol).WithMany().HasForeignKey(x => x.RolId);
        });

        mb.Entity<RolPermiso>(e =>
        {
            e.ToTable("rol_permiso");
            e.HasKey(x => new { x.RolId, x.PermisoId });
            e.Property(x => x.RolId).HasColumnName("rol_id");
            e.Property(x => x.PermisoId).HasColumnName("permiso_id");
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.HasOne(x => x.Permiso).WithMany().HasForeignKey(x => x.PermisoId);
        });

        // Solo insercion (la inmutabilidad la impone la BD con GRANT). Sin FK: la auditoria no debe bloquear ni depender de borrados.
        mb.Entity<Bitacora>(e =>
        {
            e.ToTable("bitacora");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(100);
            e.Property(x => x.Entidad).HasColumnName("entidad").HasMaxLength(100);
            e.Property(x => x.EntidadId).HasColumnName("entidad_id").HasMaxLength(100);
            e.Property(x => x.ValorAnterior).HasColumnName("valor_anterior");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.HasIndex(x => x.InstitucionId);
        });
    }
}
