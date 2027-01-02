using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Firma;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reclutamiento;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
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
    public DbSet<AccesoReservado> AccesosReservados => Set<AccesoReservado>();
    public DbSet<CustodioAcceso> CustodiosAcceso => Set<CustodioAcceso>();
    public DbSet<Bitacora> Bitacora => Set<Bitacora>();
    public DbSet<Pais> Paises => Set<Pais>();
    public DbSet<NivelAcademico> NivelesAcademicos => Set<NivelAcademico>();
    public DbSet<InstitucionEducativa> InstitucionesEducativas => Set<InstitucionEducativa>();
    public DbSet<Unidad> Unidades => Set<Unidad>();
    public DbSet<ClasePuesto> ClasesPuesto => Set<ClasePuesto>();
    public DbSet<CatalogoGradoAcademico> CatalogoGradosAcademicos => Set<CatalogoGradoAcademico>();
    public DbSet<ParametrosManualPuestos> ParametrosManualPuestos => Set<ParametrosManualPuestos>();
    public DbSet<ParametrosCarrera> ParametrosCarrera => Set<ParametrosCarrera>();
    public DbSet<ReglaCarrera> ReglasCarrera => Set<ReglaCarrera>();
    public DbSet<ValorPuntoCarrera> ValoresPuntoCarrera => Set<ValorPuntoCarrera>();
    public DbSet<ReconocimientoCarrera> Reconocimientos => Set<ReconocimientoCarrera>();
    public DbSet<SaldoHorasCarrera> SaldosHorasCarrera => Set<SaldoHorasCarrera>();
    public DbSet<NovedadCarrera> Novedades => Set<NovedadCarrera>();
    public DbSet<SolicitudCarrera> Solicitudes => Set<SolicitudCarrera>();
    public DbSet<EvaluacionAnual> EvaluacionesAnuales => Set<EvaluacionAnual>();
    public DbSet<SalarioReferencia> SalariosReferencia => Set<SalarioReferencia>();
    public DbSet<SolicitudCarreraAtestado> SolicitudesCarreraAtestados => Set<SolicitudCarreraAtestado>();
    public DbSet<JuicioAfinidadCarrera> JuiciosCarrera => Set<JuicioAfinidadCarrera>();
    public DbSet<AprobacionCarrera> AprobacionesCarrera => Set<AprobacionCarrera>();
    public DbSet<LineaResolucionCarrera> LineasResolucionCarrera => Set<LineaResolucionCarrera>();
    public DbSet<RecursoCarrera> RecursosCarrera => Set<RecursoCarrera>();
    public DbSet<DescripcionPuesto> DescripcionesPuesto => Set<DescripcionPuesto>();
    public DbSet<ItemDescripcionPuesto> ItemsDescripcionPuesto => Set<ItemDescripcionPuesto>();
    public DbSet<AusenciaTitularPlaza> AusenciasTitularPlaza => Set<AusenciaTitularPlaza>();
    public DbSet<ManualPuestoEspecifico> ManualesPuestoEspecifico => Set<ManualPuestoEspecifico>();
    public DbSet<RequisitoPuestoEspecifico> RequisitosPuestoEspecifico => Set<RequisitoPuestoEspecifico>();
    public DbSet<HistorialManualPuesto> HistorialesManualPuesto => Set<HistorialManualPuesto>();
    public DbSet<CambioHistorialManualPuesto> CambiosHistorialManualPuesto => Set<CambioHistorialManualPuesto>();
    public DbSet<EspecialidadPuesto> EspecialidadesPuesto => Set<EspecialidadPuesto>();
    public DbSet<CategoriaSalarial> CategoriasSalariales => Set<CategoriaSalarial>();
    public DbSet<TipoDocumental> TiposDocumentales => Set<TipoDocumental>();
    public DbSet<Persona> Personas => Set<Persona>();
    public DbSet<DependienteFamiliar> DependientesFamiliares => Set<DependienteFamiliar>();
    public DbSet<CondicionDiscapacidad> CondicionesDiscapacidad => Set<CondicionDiscapacidad>();
    public DbSet<DocumentoIngreso> DocumentosIngreso => Set<DocumentoIngreso>();
    public DbSet<Nombramiento> Nombramientos => Set<Nombramiento>();
    public DbSet<Cese> Ceses => Set<Cese>();
    public DbSet<GradoAcademico> GradosAcademicos => Set<GradoAcademico>();
    public DbSet<Certificacion> Certificaciones => Set<Certificacion>();
    public DbSet<Capacitacion> Capacitaciones => Set<Capacitacion>();
    public DbSet<ExperienciaLaboral> ExperienciasLaborales => Set<ExperienciaLaboral>();
    public DbSet<Idioma> Idiomas => Set<Idioma>();
    public DbSet<PeriodoNoComputable> PeriodosNoComputables => Set<PeriodoNoComputable>();
    public DbSet<ReconocimientoAnualidad> ReconocimientosAnualidad => Set<ReconocimientoAnualidad>();
    public DbSet<Documento> Documentos => Set<Documento>();
    public DbSet<ProgramaVacaciones> ProgramasVacaciones => Set<ProgramaVacaciones>();
    public DbSet<TramoVacaciones> TramosVacaciones => Set<TramoVacaciones>();
    public DbSet<Feriado> Feriados => Set<Feriado>();
    public DbSet<AprobadorVacaciones> AprobadoresVacaciones => Set<AprobadorVacaciones>();
    public DbSet<SolicitudVacaciones> SolicitudesVacaciones => Set<SolicitudVacaciones>();
    public DbSet<PeriodoVacaciones> PeriodosVacaciones => Set<PeriodoVacaciones>();
    public DbSet<DiaVacaciones> DiasVacaciones => Set<DiaVacaciones>();
    public DbSet<MovimientoVacaciones> MovimientosVacaciones => Set<MovimientoVacaciones>();
    public DbSet<ProcesoColectivoVacaciones> ProcesosColectivosVacaciones => Set<ProcesoColectivoVacaciones>();
    public DbSet<TramoProcesoColectivo> TramosProcesoColectivo => Set<TramoProcesoColectivo>();
    public DbSet<ParticipanteProcesoColectivo> ParticipantesProcesoColectivo => Set<ParticipanteProcesoColectivo>();
    public DbSet<TipoPermiso> TiposPermiso => Set<TipoPermiso>();
    public DbSet<SolicitudPermiso> SolicitudesPermiso => Set<SolicitudPermiso>();
    public DbSet<TipoIncapacidad> TiposIncapacidad => Set<TipoIncapacidad>();
    public DbSet<Incapacidad> Incapacidades => Set<Incapacidad>();
    public DbSet<TipoAprobacion> TiposAprobacion => Set<TipoAprobacion>();
    public DbSet<PasoAprobacionTipo> PasosAprobacionTipo => Set<PasoAprobacionTipo>();
    public DbSet<TipoAccionPersonal> TiposAccionPersonal => Set<TipoAccionPersonal>();
    public DbSet<SolicitudAccionPersonal> SolicitudesAccionPersonal => Set<SolicitudAccionPersonal>();
    public DbSet<AprobacionAccion> AprobacionesAccion => Set<AprobacionAccion>();
    public DbSet<Plaza> Plazas => Set<Plaza>();
    public DbSet<MovimientoPlaza> MovimientosPlaza => Set<MovimientoPlaza>();
    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();
    public DbSet<EntregaNotificacion> EntregasNotificacion => Set<EntregaNotificacion>();
    public DbSet<SuscripcionPush> SuscripcionesPush => Set<SuscripcionPush>();
    public DbSet<CursorNotificacion> CursoresNotificacion => Set<CursorNotificacion>();
    public DbSet<ConstanciaEmitida> ConstanciasEmitidas => Set<ConstanciaEmitida>();
    public DbSet<VerificacionConstancia> VerificacionesConstancia => Set<VerificacionConstancia>();
    public DbSet<SolicitudActualizacionDatos> SolicitudesActualizacionDatos => Set<SolicitudActualizacionDatos>();
    public DbSet<SolicitudFirma> SolicitudesFirma => Set<SolicitudFirma>();
    public DbSet<SolicitudConstanciaOficial> SolicitudesConstanciaOficial => Set<SolicitudConstanciaOficial>();
    public DbSet<Jornada> Jornadas => Set<Jornada>();
    public DbSet<JornadaDia> JornadaDias => Set<JornadaDia>();
    public DbSet<AsignacionJornada> AsignacionesJornada => Set<AsignacionJornada>();
    public DbSet<Marca> Marcas => Set<Marca>();
    public DbSet<SitioTrabajo> SitiosTrabajo => Set<SitioTrabajo>();
    public DbSet<MotivoAsistencia> MotivosAsistencia => Set<MotivoAsistencia>();
    public DbSet<DiaAsistencia> DiasAsistencia => Set<DiaAsistencia>();
    public DbSet<AsignacionSitio> AsignacionesSitio => Set<AsignacionSitio>();
    public DbSet<SolicitudAsistencia> SolicitudesAsistencia => Set<SolicitudAsistencia>();
    public DbSet<ParametrosHoraExtra> ParametrosHoraExtra => Set<ParametrosHoraExtra>();
    public DbSet<ParametrosStepUp> ParametrosStepUp => Set<ParametrosStepUp>();
    public DbSet<TipoAprobacionHorasExtra> TiposAprobacionHorasExtra => Set<TipoAprobacionHorasExtra>();
    public DbSet<PasoAprobacionHorasExtra> PasosAprobacionHorasExtra => Set<PasoAprobacionHorasExtra>();
    public DbSet<TipoUnidad> TiposUnidad => Set<TipoUnidad>();
    public DbSet<SeleccionReclutamiento> SeleccionesReclutamiento => Set<SeleccionReclutamiento>();
    public DbSet<EventoReclutamientoRecibido> EventosReclutamientoRecibidos => Set<EventoReclutamientoRecibido>();
    public DbSet<JefaturaUnidad> JefaturasUnidad => Set<JefaturaUnidad>();
    public DbSet<DelegacionAprobacion> DelegacionesAprobacion => Set<DelegacionAprobacion>();
    public DbSet<SnapshotCadenaAprobacion> SnapshotsCadenaAprobacion => Set<SnapshotCadenaAprobacion>();
    public DbSet<SolicitudHoraExtra> SolicitudesHoraExtra => Set<SolicitudHoraExtra>();
    public DbSet<DetalleHoraExtra> DetallesHoraExtra => Set<DetalleHoraExtra>();
    public DbSet<AprobacionHoraExtra> AprobacionesHoraExtra => Set<AprobacionHoraExtra>();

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
        ConfigurarCatalogos(modelBuilder);
        ConfigurarExpediente(modelBuilder);
        ConfigurarVacaciones(modelBuilder);
        ConfigurarPermisos(modelBuilder);
        ConfigurarIncapacidades(modelBuilder);
        ConfigurarAccionesPersonal(modelBuilder);
        ConfigurarPlazas(modelBuilder);
        ConfigurarNotificaciones(modelBuilder);
        ConfigurarConstancias(modelBuilder);
        ConfigurarActualizaciones(modelBuilder);
        ConfigurarFirma(modelBuilder);
        ConfigurarConstanciaOficial(modelBuilder);
        ConfigurarAsistencia(modelBuilder);
        ConfigurarHorasExtra(modelBuilder);
        ConfigurarOrganigrama(modelBuilder);
        ConfigurarReclutamiento(modelBuilder);
        ConfigurarManualPuestos(modelBuilder);
        ConfigurarCarrera(modelBuilder);
    }

    private static void ConfigurarHorasExtra(ModelBuilder mb)
    {
        mb.Entity<TipoAprobacionHorasExtra>(e =>
        {
            e.ToTable("tipo_aprobacion_horas_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
        });

        mb.Entity<PasoAprobacionHorasExtra>(e =>
        {
            e.ToTable("paso_aprobacion_horas_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.AprobadorPersonaId).HasColumnName("aprobador_persona_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<TipoAprobacionHorasExtra>().WithMany()
                .HasForeignKey(x => new { x.TipoAprobacionId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.AprobadorPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TipoAprobacionId, x.InstitucionId, x.Orden, x.AprobadorPersonaId }).IsUnique().HasDatabaseName("IX_paso_aprob_he_inst_orden_aprobador");
            e.HasIndex(x => new { x.AprobadorPersonaId, x.InstitucionId });
        });

        mb.Entity<ParametrosHoraExtra>(e =>
        {
            e.ToTable("parametros_hora_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.DivisorHoras).HasColumnName("divisor_horas");
            e.Property(x => x.FactorOrdinaria).HasColumnName("factor_ordinaria").HasColumnType("numeric(6,3)");
            e.Property(x => x.FactorFeriadoDescanso).HasColumnName("factor_feriado_descanso").HasColumnType("numeric(6,3)");
            e.Property(x => x.TopeHorasDia).HasColumnName("tope_horas_dia");
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<TipoAprobacionHorasExtra>().WithMany()
                .HasForeignKey(x => new { x.TipoAprobacionId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.InstitucionId).IsUnique();
            e.HasIndex(x => new { x.TipoAprobacionId, x.InstitucionId });
        });

        mb.Entity<ParametrosStepUp>(e =>
        {
            e.ToTable("parametros_step_up");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Modo).HasColumnName("modo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => x.InstitucionId).IsUnique();
        });

        mb.Entity<SolicitudHoraExtra>(e =>
        {
            e.ToTable("solicitud_hora_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.ProponentePersonaId).HasColumnName("proponente_persona_id");
            e.Property(x => x.Justificacion).HasColumnName("justificacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.NivelActual).HasColumnName("nivel_actual");
            e.Property(x => x.TotalHoras).HasColumnName("total_horas").HasColumnType("numeric(8,2)");
            e.Property(x => x.CostoEstimadoTotal).HasColumnName("costo_estimado_total").HasColumnType("numeric(14,2)");
            e.Property(x => x.SalarioBaseSnapshot).HasColumnName("salario_base_snapshot").HasColumnType("numeric(14,2)");
            e.Property(x => x.DivisorSnapshot).HasColumnName("divisor_snapshot");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasMaxLength(1000);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.ProponentePersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PersonaId, x.InstitucionId });
            e.HasIndex(x => new { x.ProponentePersonaId, x.InstitucionId });
            e.HasIndex(x => new { x.UnidadId, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Estado });
        });

        mb.Entity<DetalleHoraExtra>(e =>
        {
            e.ToTable("detalle_hora_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Horas).HasColumnName("horas").HasColumnType("numeric(6,2)");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FactorAplicado).HasColumnName("factor_aplicado").HasColumnType("numeric(6,3)");
            e.Property(x => x.CostoEstimado).HasColumnName("costo_estimado").HasColumnType("numeric(14,2)");
            e.Property(x => x.ExcedeTope).HasColumnName("excede_tope");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudHoraExtra>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.InstitucionId, x.Fecha }).IsUnique().HasDatabaseName("IX_detalle_he_sol_inst_fecha");
        });

        mb.Entity<AprobacionHoraExtra>(e =>
        {
            e.ToTable("aprobacion_hora_extra");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.AprobadorPersonaId).HasColumnName("aprobador_persona_id");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(1000);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudHoraExtra>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.AprobadorPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.InstitucionId, x.Orden, x.AprobadorPersonaId }).IsUnique().HasDatabaseName("IX_aprob_he_sol_inst_orden_aprobador");
            e.HasIndex(x => new { x.AprobadorPersonaId, x.InstitucionId });
        });
    }

    private static void ConfigurarAsistencia(ModelBuilder mb)
    {
        mb.Entity<Jornada>(e =>
        {
            e.ToTable("jornada", t => t.HasCheckConstraint("ck_jornada_proporcion", "proporcion > 0 AND proporcion <= 1"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.ToleranciaEntradaMinutos).HasColumnName("tolerancia_entrada_minutos");
            e.Property(x => x.ToleranciaSalidaMinutos).HasColumnName("tolerancia_salida_minutos");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.Property(x => x.Proporcion).HasColumnName("proporcion").HasColumnType("numeric(4,3)");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique().HasDatabaseName("ux_jornada_institucion_codigo");
        });

        mb.Entity<JornadaDia>(e =>
        {
            e.ToTable("jornada_dia");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.JornadaId).HasColumnName("jornada_id");
            e.Property(x => x.DiaSemana).HasColumnName("dia_semana").HasConversion<short>();
            e.Property(x => x.EsLaborable).HasColumnName("es_laborable");
            e.Property(x => x.HoraEntrada).HasColumnName("hora_entrada");
            e.Property(x => x.HoraSalida).HasColumnName("hora_salida");
            e.Property(x => x.InicioAlmuerzo).HasColumnName("inicio_almuerzo");
            e.Property(x => x.FinAlmuerzo).HasColumnName("fin_almuerzo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuesta: la jornada debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Jornada>().WithMany()
                .HasForeignKey(x => new { x.JornadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.JornadaId, x.DiaSemana }).IsUnique().HasDatabaseName("ux_jornada_dia_jornada_dia");
        });

        mb.Entity<AsignacionJornada>(e =>
        {
            e.ToTable("asignacion_jornada");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.JornadaId).HasColumnName("jornada_id");
            e.Property(x => x.VigenciaDesde).HasColumnName("vigencia_desde");
            e.Property(x => x.VigenciaHasta).HasColumnName("vigencia_hasta");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Jornada>().WithMany()
                .HasForeignKey(x => new { x.JornadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.VigenciaDesde });
            e.HasIndex(x => new { x.JornadaId, x.InstitucionId });
        });

        // Marca: hoja (sin AK) y append-only (la migracion solo concede SELECT, INSERT).
        mb.Entity<Marca>(e =>
        {
            e.ToTable("marca");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Momento).HasColumnName("momento");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.CreadoPor).HasColumnName("creado_por").HasMaxLength(64);
            e.Property(x => x.Latitud).HasColumnName("latitud");
            e.Property(x => x.Longitud).HasColumnName("longitud");
            e.Property(x => x.ExactitudMetros).HasColumnName("exactitud_metros");
            e.Property(x => x.SitioTrabajoId).HasColumnName("sitio_trabajo_id");
            e.Property(x => x.DentroDelSitio).HasColumnName("dentro_del_sitio");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuesta opcional al sitio (MATCH SIMPLE: con sitio null no se valida).
            e.HasOne<SitioTrabajo>().WithMany()
                .HasForeignKey(x => new { x.SitioTrabajoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Fecha });
        });

        // SolicitudAsistencia: hoja (sin AK), con ciclo de vida (la migracion concede el CRUD completo).
        mb.Entity<SolicitudAsistencia>(e =>
        {
            e.ToTable("solicitud_asistencia");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.HoraEntradaPropuesta).HasColumnName("hora_entrada_propuesta");
            e.Property(x => x.HoraSalidaPropuesta).HasColumnName("hora_salida_propuesta");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por").HasMaxLength(64);
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por").HasMaxLength(64);
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoResolucion).HasColumnName("motivo_resolucion").HasMaxLength(1000);
            e.Property(x => x.MotivoId).HasColumnName("motivo_id");
            // FK compuesta opcional al motivo (MATCH SIMPLE: con motivo null no se valida).
            e.HasOne<MotivoAsistencia>().WithMany()
                .HasForeignKey(x => new { x.MotivoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Fecha });
            e.HasIndex(x => new { x.InstitucionId, x.Estado });
        });

        mb.Entity<MotivoAsistencia>(e =>
        {
            e.ToTable("motivo_asistencia");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.AplicaA).HasColumnName("aplica_a").HasMaxLength(200);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Nombre });
        });

        // Snapshot del dia: hoja (sin AK), upsert (CRUD completo en la migracion). Unico por persona y fecha.
        mb.Entity<DiaAsistencia>(e =>
        {
            e.ToTable("dia_asistencia");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.HoraEntradaEfectiva).HasColumnName("hora_entrada_efectiva");
            e.Property(x => x.HoraSalidaEfectiva).HasColumnName("hora_salida_efectiva");
            e.Property(x => x.MinutosTarde).HasColumnName("minutos_tarde");
            e.Property(x => x.MinutosSalidaTemprana).HasColumnName("minutos_salida_temprana");
            e.Property(x => x.Justificado).HasColumnName("justificado");
            e.Property(x => x.Cobertura).HasColumnName("cobertura").HasMaxLength(100);
            e.Property(x => x.Procesado).HasColumnName("procesado");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Fecha }).IsUnique().HasDatabaseName("ux_dia_asistencia_inst_persona_fecha");
        });

        mb.Entity<SitioTrabajo>(e =>
        {
            e.ToTable("sitio_trabajo");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Latitud).HasColumnName("latitud");
            e.Property(x => x.Longitud).HasColumnName("longitud");
            e.Property(x => x.RadioMetros).HasColumnName("radio_metros");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Nombre });
        });

        // AsignacionSitio: por unidad o por persona (exactamente una; se valida en el repositorio).
        mb.Entity<AsignacionSitio>(e =>
        {
            e.ToTable("asignacion_sitio");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SitioTrabajoId).HasColumnName("sitio_trabajo_id");
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.VigenciaDesde).HasColumnName("vigencia_desde");
            e.Property(x => x.VigenciaHasta).HasColumnName("vigencia_hasta");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SitioTrabajo>().WithMany()
                .HasForeignKey(x => new { x.SitioTrabajoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.VigenciaDesde });
            e.HasIndex(x => new { x.InstitucionId, x.UnidadId, x.VigenciaDesde });
            e.HasIndex(x => new { x.SitioTrabajoId, x.InstitucionId });
        });
    }

    private static void ConfigurarConstanciaOficial(ModelBuilder mb)
    {
        mb.Entity<SolicitudConstanciaOficial>(e =>
        {
            e.ToTable("solicitud_constancia_oficial");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SolicitadaPor).HasColumnName("solicitada_por");
            e.Property(x => x.EmitidaPor).HasColumnName("emitida_por");
            e.Property(x => x.SolicitudFirmaId).HasColumnName("solicitud_firma_id");
            e.Property(x => x.DocumentoFirmadoId).HasColumnName("documento_firmado_id");
            e.Property(x => x.FechaSolicitud).HasColumnName("fecha_solicitud");
            e.Property(x => x.FechaFirma).HasColumnName("fecha_firma");
            e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasColumnType("text");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la persona debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            // Una sola solicitud pendiente por (persona, tipo): el enum persiste como el texto 'Solicitada'.
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Tipo }).IsUnique()
                .HasDatabaseName("ux_constancia_oficial_pendiente").HasFilter("estado = 'Solicitada'");
        });
    }

    private static void ConfigurarFirma(ModelBuilder mb)
    {
        mb.Entity<SolicitudFirma>(e =>
        {
            e.ToTable("solicitud_firma");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.ReferenciaExterna).HasColumnName("referencia_externa").HasMaxLength(200);
            e.Property(x => x.CodigoRubrica).HasColumnName("codigo_rubrica").HasMaxLength(100);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FirmantesJson).HasColumnName("firmantes_json").HasColumnType("jsonb");
            e.Property(x => x.EntidadTipo).HasColumnName("entidad_tipo").HasMaxLength(50);
            e.Property(x => x.EntidadId).HasColumnName("entidad_id");
            e.Property(x => x.DocumentoFirmadoId).HasColumnName("documento_firmado_id");
            e.Property(x => x.EventoId).HasColumnName("evento_id");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.FechaCierre).HasColumnName("fecha_cierre");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta OPCIONAL: si hay persona, debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.ReferenciaExterna }).IsUnique();
            e.HasIndex(x => new { x.InstitucionId, x.EntidadTipo, x.EntidadId });
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });
    }

    private static void ConfigurarActualizaciones(ModelBuilder mb)
    {
        mb.Entity<SolicitudActualizacionDatos>(e =>
        {
            e.ToTable("solicitud_actualizacion_datos");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.CambiosJson).HasColumnName("cambios_json").HasColumnType("jsonb");
            e.Property(x => x.ValoresAnterioresJson).HasColumnName("valores_anteriores_json").HasColumnType("jsonb");
            e.Property(x => x.Justificacion).HasColumnName("justificacion").HasColumnType("text");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoResolucion).HasColumnName("motivo_resolucion").HasColumnType("text");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la persona debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });
    }

    private static void ConfigurarConstancias(ModelBuilder mb)
    {
        mb.Entity<ConstanciaEmitida>(e =>
        {
            e.ToTable("constancia_emitida");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Numero).HasColumnName("numero").HasMaxLength(100);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(100);
            e.Property(x => x.HuellaSha256).HasColumnName("huella_sha256").HasMaxLength(64);
            e.Property(x => x.ReferenciaObjeto).HasColumnName("referencia_objeto").HasMaxLength(500);
            e.Property(x => x.ContenidoSnapshotJson).HasColumnName("contenido_snapshot_json").HasColumnType("jsonb");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.EmitidoPor).HasColumnName("emitido_por");
            e.Property(x => x.FechaEmision).HasColumnName("fecha_emision");
            e.Property(x => x.AnuladoPor).HasColumnName("anulado_por");
            e.Property(x => x.FechaAnulacion).HasColumnName("fecha_anulacion");
            e.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(1000);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la persona debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Numero }).IsUnique().HasDatabaseName("ux_constancia_institucion_numero");
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        // Fila legible publicamente: SIN RLS (el endpoint publico la lee por codigo entre
        // instituciones). PK = codigo; FK simple a institucion, sin AK compuesta.
        mb.Entity<VerificacionConstancia>(e =>
        {
            e.ToTable("verificacion_constancia");
            e.HasKey(x => x.Codigo);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(100);
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.InstitucionNombre).HasColumnName("institucion_nombre").HasMaxLength(200);
            e.Property(x => x.PersonaNombre).HasColumnName("persona_nombre").HasMaxLength(400);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaEmision).HasColumnName("fecha_emision");
            e.Property(x => x.HuellaSha256).HasColumnName("huella_sha256").HasMaxLength(64);
            e.Property(x => x.Vigente).HasColumnName("vigente");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
        });
    }

    private static void ConfigurarNotificaciones(ModelBuilder mb)
    {
        mb.Entity<Notificacion>(e =>
        {
            e.ToTable("notificacion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(60);
            e.Property(x => x.Severidad).HasColumnName("severidad").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Titulo).HasColumnName("titulo").HasMaxLength(200);
            e.Property(x => x.Cuerpo).HasColumnName("cuerpo").HasColumnType("text");
            e.Property(x => x.Ruta).HasColumnName("ruta").HasMaxLength(300);
            e.Property(x => x.EntidadTipo).HasColumnName("entidad_tipo").HasMaxLength(60);
            e.Property(x => x.EntidadId).HasColumnName("entidad_id").HasMaxLength(60);
            e.Property(x => x.ClaveDedup).HasColumnName("clave_dedup").HasMaxLength(160);
            e.Property(x => x.Leida).HasColumnName("leida");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.FechaLeida).HasColumnName("fecha_leida");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // usuario NO tiene AK compuesta (id, institucion_id): FK simple a usuario(id). El
            // aislamiento lo garantizan la doble barrera (institucion_id en cada consulta) + RLS.
            e.HasOne<Usuario>().WithMany()
                .HasForeignKey(x => x.UsuarioId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.ClaveDedup }).IsUnique().HasDatabaseName("ux_notificacion_institucion_clave");
        });

        mb.Entity<EntregaNotificacion>(e =>
        {
            e.ToTable("entrega_notificacion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.NotificacionId).HasColumnName("notificacion_id");
            e.Property(x => x.Canal).HasColumnName("canal").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Intentos).HasColumnName("intentos");
            e.Property(x => x.UltimoError).HasColumnName("ultimo_error").HasColumnType("text");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.FechaEnvio).HasColumnName("fecha_envio");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la notificacion debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Notificacion>().WithMany()
                .HasForeignKey(x => new { x.NotificacionId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.NotificacionId, x.InstitucionId });
        });

        mb.Entity<SuscripcionPush>(e =>
        {
            e.ToTable("suscripcion_push");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Endpoint).HasColumnName("endpoint").HasColumnType("text");
            e.Property(x => x.ClaveP256dh).HasColumnName("clave_p256dh").HasColumnType("text");
            e.Property(x => x.ClaveAuth).HasColumnName("clave_auth").HasColumnType("text");
            e.Property(x => x.Agente).HasColumnName("agente").HasMaxLength(200);
            e.Property(x => x.Activa).HasColumnName("activa");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // usuario NO tiene AK compuesta: FK simple a usuario(id) (doble barrera + RLS aislan).
            e.HasOne<Usuario>().WithMany()
                .HasForeignKey(x => x.UsuarioId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Endpoint }).IsUnique().HasDatabaseName("ux_suscripcion_endpoint");
        });

        mb.Entity<CursorNotificacion>(e =>
        {
            e.ToTable("cursor_notificacion");
            // Una fila por institucion: la PK ES institucion_id (equivale a la AK compuesta).
            e.HasKey(x => x.InstitucionId);
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UltimaBitacoraId).HasColumnName("ultima_bitacora_id");
            e.Property(x => x.FechaDigest).HasColumnName("fecha_digest");
            e.Property(x => x.FechaActualizacion).HasColumnName("fecha_actualizacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
        });
    }

    private static void ConfigurarPlazas(ModelBuilder mb)
    {
        mb.Entity<Plaza>(e =>
        {
            e.ToTable("plaza");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Numero).HasColumnName("numero").HasMaxLength(100);
            e.Property(x => x.Clase).HasColumnName("clase").HasMaxLength(200);
            e.Property(x => x.Jornada).HasColumnName("jornada").HasMaxLength(50);
            e.Property(x => x.JornadaId).HasColumnName("jornada_id");
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CategoriaSalarial).HasColumnName("categoria_salarial").HasMaxLength(100);
            e.Property(x => x.MontoBase).HasColumnName("monto_base").HasColumnType("numeric(14,2)");
            e.Property(x => x.Partida).HasColumnName("partida").HasMaxLength(100);
            e.Property(x => x.ClaseDePuestoId).HasColumnName("clase_de_puesto_id");
            e.Property(x => x.EspecialidadId).HasColumnName("especialidad_id");
            e.Property(x => x.CategoriaSalarialId).HasColumnName("categoria_salarial_id");
            e.Property(x => x.Programa).HasColumnName("programa").HasMaxLength(100);
            e.Property(x => x.Subprograma).HasColumnName("subprograma").HasMaxLength(100);
            e.Property(x => x.Actividad).HasColumnName("actividad").HasMaxLength(100);
            e.Property(x => x.Subpartida).HasColumnName("subpartida").HasMaxLength(100);
            e.Property(x => x.FuenteFinanciamiento).HasColumnName("fuente_financiamiento").HasMaxLength(100);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la unidad debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuestas de clasificacion: deben ser de la MISMA institucion.
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClaseDePuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EspecialidadPuesto>().WithMany()
                .HasForeignKey(x => new { x.EspecialidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CategoriaSalarial>().WithMany()
                .HasForeignKey(x => new { x.CategoriaSalarialId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuesta: la jornada debe ser de la MISMA institucion (Inc 27).
            e.HasOne<Jornada>().WithMany()
                .HasForeignKey(x => new { x.JornadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Numero }).IsUnique().HasDatabaseName("ux_plaza_institucion_numero");
        });

        mb.Entity<MovimientoPlaza>(e =>
        {
            e.ToTable("movimiento_plaza");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PlazaId).HasColumnName("plaza_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Justificacion).HasColumnName("justificacion").HasMaxLength(1000);
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.Clase).HasColumnName("clase").HasMaxLength(200);
            e.Property(x => x.Jornada).HasColumnName("jornada").HasMaxLength(50);
            e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CategoriaSalarial).HasColumnName("categoria_salarial").HasMaxLength(100);
            e.Property(x => x.MontoBase).HasColumnName("monto_base").HasColumnType("numeric(14,2)");
            e.Property(x => x.Partida).HasColumnName("partida").HasMaxLength(100);
            e.Property(x => x.ClaseDePuestoId).HasColumnName("clase_de_puesto_id");
            e.Property(x => x.EspecialidadId).HasColumnName("especialidad_id");
            e.Property(x => x.CategoriaSalarialId).HasColumnName("categoria_salarial_id");
            e.Property(x => x.Programa).HasColumnName("programa").HasMaxLength(100);
            e.Property(x => x.Subprograma).HasColumnName("subprograma").HasMaxLength(100);
            e.Property(x => x.Actividad).HasColumnName("actividad").HasMaxLength(100);
            e.Property(x => x.Subpartida).HasColumnName("subpartida").HasMaxLength(100);
            e.Property(x => x.FuenteFinanciamiento).HasColumnName("fuente_financiamiento").HasMaxLength(100);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la plaza debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Plaza>().WithMany()
                .HasForeignKey(x => new { x.PlazaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuestas de clasificacion: deben ser de la MISMA institucion.
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClaseDePuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EspecialidadPuesto>().WithMany()
                .HasForeignKey(x => new { x.EspecialidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CategoriaSalarial>().WithMany()
                .HasForeignKey(x => new { x.CategoriaSalarialId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PlazaId, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Fecha });
        });
    }

    private static void ConfigurarAccionesPersonal(ModelBuilder mb)
    {
        mb.Entity<TipoAprobacion>(e =>
        {
            e.ToTable("tipo_aprobacion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
        });

        mb.Entity<PasoAprobacionTipo>(e =>
        {
            e.ToTable("paso_aprobacion_tipo");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.AprobadorPersonaId).HasColumnName("aprobador_persona_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<TipoAprobacion>().WithMany()
                .HasForeignKey(x => new { x.TipoAprobacionId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.AprobadorPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TipoAprobacionId, x.InstitucionId, x.Orden, x.AprobadorPersonaId }).IsUnique().HasDatabaseName("IX_paso_aprob_tipo_inst_orden_aprobador");
            e.HasIndex(x => new { x.AprobadorPersonaId, x.InstitucionId });
        });

        mb.Entity<TipoAccionPersonal>(e =>
        {
            e.ToTable("tipo_accion_personal");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.Clase).HasColumnName("clase").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<TipoAprobacion>().WithMany()
                .HasForeignKey(x => new { x.TipoAprobacionId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
            e.HasIndex(x => new { x.TipoAprobacionId, x.InstitucionId });
        });

        mb.Entity<SolicitudAccionPersonal>(e =>
        {
            e.ToTable("solicitud_accion_personal");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.TipoAccionPersonalId).HasColumnName("tipo_accion_personal_id");
            e.Property(x => x.Puesto).HasColumnName("puesto").HasMaxLength(200);
            e.Property(x => x.Clase).HasColumnName("clase").HasMaxLength(200);
            e.Property(x => x.Especialidad).HasColumnName("especialidad").HasMaxLength(200);
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.Jornada).HasColumnName("jornada").HasMaxLength(50);
            e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaEfectiva).HasColumnName("fecha_efectiva");
            e.Property(x => x.VigenciaHastaDestino).HasColumnName("vigencia_hasta_destino");
            e.Property(x => x.PlazaIdDestino).HasColumnName("plaza_id_destino");
            e.Property(x => x.NumeroAccionPersonal).HasColumnName("numero_accion_personal").HasMaxLength(100);
            e.Property(x => x.Justificacion).HasColumnName("justificacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.NivelActual).HasColumnName("nivel_actual");
            e.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasMaxLength(1000);
            e.Property(x => x.NombramientoResultanteId).HasColumnName("nombramiento_resultante_id");
            // Documento de la resolucion firmada (Inc 14). long? simple, sin FK (espeja documento_firmado_id de solicitud_firma):
            // evita el calce de clave compuesta con documento y su RLS; la integridad la garantiza el cierre del callback.
            e.Property(x => x.ResolucionDocumentoId).HasColumnName("resolucion_documento_id");
            // Inc 38: numero de la escala que genero la accion (CHECK escala_numero > 0 por SQL en Inc38AccionEscala).
            e.Property(x => x.EscalaNumero).HasColumnName("escala_numero");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoAccionPersonal>().WithMany()
                .HasForeignKey(x => new { x.TipoAccionPersonalId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.PersonaId, x.InstitucionId });
            e.HasIndex(x => new { x.TipoAccionPersonalId, x.InstitucionId });
            e.HasIndex(x => new { x.UnidadId, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Estado });
        });

        mb.Entity<AprobacionAccion>(e =>
        {
            e.ToTable("aprobacion_accion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.AprobadorPersonaId).HasColumnName("aprobador_persona_id");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(1000);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<SolicitudAccionPersonal>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.AprobadorPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.InstitucionId, x.Orden, x.AprobadorPersonaId }).IsUnique().HasDatabaseName("IX_aprob_accion_sol_inst_orden_aprobador");
            e.HasIndex(x => new { x.AprobadorPersonaId, x.InstitucionId });
        });
    }

    private static void ConfigurarIncapacidades(ModelBuilder mb)
    {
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

        mb.Entity<Incapacidad>(e =>
        {
            e.ToTable("incapacidad");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.TipoIncapacidadId).HasColumnName("tipo_incapacidad_id");
            e.Property(x => x.Boleta).HasColumnName("boleta").HasMaxLength(100);
            e.Property(x => x.FechaInicio).HasColumnName("fecha_inicio");
            e.Property(x => x.FechaFin).HasColumnName("fecha_fin");
            e.Property(x => x.Dias).HasColumnName("dias");
            e.Property(x => x.Diagnostico).HasColumnName("diagnostico").HasMaxLength(500);
            e.Property(x => x.IncapacidadOrigenId).HasColumnName("incapacidad_origen_id");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.AnuladaPor).HasColumnName("anulada_por");
            e.Property(x => x.FechaAnulacion).HasColumnName("fecha_anulacion");
            e.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(1000);
            e.Property(x => x.PeriodoNoComputableId).HasColumnName("periodo_no_computable_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoIncapacidad>().WithMany()
                .HasForeignKey(x => new { x.TipoIncapacidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.PersonaId, x.InstitucionId });
            e.HasIndex(x => new { x.TipoIncapacidadId, x.InstitucionId });
        });
    }

    private static void ConfigurarPermisos(ModelBuilder mb)
    {
        mb.Entity<TipoPermiso>(e =>
        {
            e.ToTable("tipo_permiso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.ConGoce).HasColumnName("con_goce");
            e.Property(x => x.UnidadMedida).HasColumnName("unidad_medida").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AfectaAntiguedad).HasColumnName("afecta_antiguedad");
            e.Property(x => x.TopeAnual).HasColumnName("tope_anual").HasPrecision(8, 2);
            e.Property(x => x.RequiereJustificacion).HasColumnName("requiere_justificacion");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
        });

        mb.Entity<SolicitudPermiso>(e =>
        {
            e.ToTable("solicitud_permiso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.TipoPermisoId).HasColumnName("tipo_permiso_id");
            e.Property(x => x.FechaDesde).HasColumnName("fecha_desde");
            e.Property(x => x.FechaHasta).HasColumnName("fecha_hasta");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.HoraInicio).HasColumnName("hora_inicio");
            e.Property(x => x.HoraFin).HasColumnName("hora_fin");
            e.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(8, 2);
            e.Property(x => x.Justificacion).HasColumnName("justificacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoResolucion).HasColumnName("motivo_resolucion").HasMaxLength(1000);
            e.Property(x => x.PeriodoNoComputableId).HasColumnName("periodo_no_computable_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoPermiso>().WithMany()
                .HasForeignKey(x => new { x.TipoPermisoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.PersonaId, x.InstitucionId });
            e.HasIndex(x => new { x.TipoPermisoId, x.InstitucionId });
        });
    }

    private static void ConfigurarVacaciones(ModelBuilder mb)
    {
        mb.Entity<ProgramaVacaciones>(e =>
        {
            e.ToTable("programa_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
        });

        mb.Entity<TramoVacaciones>(e =>
        {
            e.ToTable("tramo_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ProgramaId).HasColumnName("programa_id");
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.DesdeMeses).HasColumnName("desde_meses");
            e.Property(x => x.DiasHabilesPorAnio).HasColumnName("dias_habiles_por_anio").HasPrecision(6, 2);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // Unico caso Cascade: borrar el programa borra sus tramos.
            e.HasOne<ProgramaVacaciones>().WithMany(p => p.Tramos)
                .HasForeignKey(x => new { x.ProgramaId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ProgramaId, x.DesdeMeses }).IsUnique();
        });

        mb.Entity<Feriado>(e =>
        {
            e.ToTable("feriado");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.Fecha }).IsUnique();
        });

        mb.Entity<AprobadorVacaciones>(e =>
        {
            e.ToTable("aprobador_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UnidadId, x.PersonaId }).IsUnique();
        });

        mb.Entity<SolicitudVacaciones>(e =>
        {
            e.ToTable("solicitud_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.FechaDesde).HasColumnName("fecha_desde");
            e.Property(x => x.FechaHasta).HasColumnName("fecha_hasta");
            e.Property(x => x.DiasHabiles).HasColumnName("dias_habiles").HasPrecision(5, 1);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<int>();
            e.Property(x => x.BoletaMadreId).HasColumnName("boleta_madre_id");
            e.Property(x => x.ProcesoColectivoId).HasColumnName("proceso_colectivo_id");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<int>();
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por");
            e.Property(x => x.AprobadoPor).HasColumnName("aprobado_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SolicitudVacaciones>().WithMany()
                .HasForeignKey(x => new { x.BoletaMadreId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProcesoColectivoVacaciones>().WithMany()
                .HasForeignKey(x => new { x.ProcesoColectivoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        mb.Entity<PeriodoVacaciones>(e =>
        {
            e.ToTable("periodo_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.AnioOrdinal).HasColumnName("anio_ordinal");
            e.Property(x => x.FechaInicio).HasColumnName("fecha_inicio");
            e.Property(x => x.FechaFin).HasColumnName("fecha_fin");
            e.Property(x => x.Devengado).HasColumnName("devengado").HasPrecision(6, 2);
            e.Property(x => x.Cerrado).HasColumnName("cerrado");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PersonaId, x.AnioOrdinal }).IsUnique();
        });

        mb.Entity<DiaVacaciones>(e =>
        {
            e.ToTable("dia_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Fraccion).HasColumnName("fraccion").HasPrecision(4, 2);
            e.Property(x => x.PeriodoId).HasColumnName("periodo_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<PeriodoVacaciones>().WithMany()
                .HasForeignKey(x => new { x.PeriodoId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SolicitudVacaciones>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(s => new { s.Id, s.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.Fecha, x.PeriodoId }).IsUnique();
        });

        mb.Entity<MovimientoVacaciones>(e =>
        {
            e.ToTable("movimiento_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PeriodoId).HasColumnName("periodo_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<int>();
            e.Property(x => x.Dias).HasColumnName("dias").HasPrecision(6, 2);
            e.Property(x => x.Anulado).HasColumnName("anulado");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<PeriodoVacaciones>().WithMany()
                .HasForeignKey(x => new { x.PeriodoId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SolicitudVacaciones>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(s => new { s.Id, s.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PeriodoId });
        });

        mb.Entity<ProcesoColectivoVacaciones>(e =>
        {
            e.ToTable("proceso_colectivo_vacaciones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<int>();
            e.Property(x => x.GeneradoPor).HasColumnName("generado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.AprobadoPor).HasColumnName("aprobado_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
        });

        mb.Entity<TramoProcesoColectivo>(e =>
        {
            e.ToTable("tramo_proceso_colectivo");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.ProcesoId).HasColumnName("proceso_id");
            e.Property(x => x.FechaDesde).HasColumnName("fecha_desde");
            e.Property(x => x.FechaHasta).HasColumnName("fecha_hasta");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<ProcesoColectivoVacaciones>().WithMany(p => p.Tramos)
                .HasForeignKey(x => new { x.ProcesoId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<ParticipanteProcesoColectivo>(e =>
        {
            e.ToTable("participante_proceso_colectivo");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.ProcesoId).HasColumnName("proceso_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.MotivoExclusion).HasColumnName("motivo_exclusion").HasMaxLength(300);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<ProcesoColectivoVacaciones>().WithMany(p => p.Participantes)
                .HasForeignKey(x => new { x.ProcesoId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ProcesoId, x.PersonaId }).IsUnique();
        });

        // persona.programa_vacaciones_id: FK compuesta al programa de la MISMA institucion.
        mb.Entity<Persona>(e =>
        {
            e.Property(x => x.ProgramaVacacionesId).HasColumnName("programa_vacaciones_id");
            e.HasOne<ProgramaVacaciones>().WithMany()
                .HasForeignKey(x => new { x.ProgramaVacacionesId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigurarCarrera(ModelBuilder mb)
    {
        mb.Entity<ParametrosCarrera>(e =>
        {
            e.ToTable("parametros_carrera", t => t.HasCheckConstraint("ck_parametros_carrera_plazo_devolucion", "plazo_devolucion_dias BETWEEN 1 AND 90"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Regimen).HasColumnName("regimen").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.ModoActivacion).HasColumnName("modo_activacion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.Property(x => x.DiasAviso).HasColumnName("dias_aviso").HasColumnType("integer[]");
            e.Property(x => x.FechaCorteLey9635).HasColumnName("fecha_corte_ley_9635");
            e.Property(x => x.MesesValidezSalarioReferencia).HasColumnName("meses_validez_salario_referencia");
            e.Property(x => x.ConservarReciboEnDevolucion).HasColumnName("conservar_recibo_en_devolucion").HasDefaultValue(true);
            e.Property(x => x.PlazoDevolucionDias).HasColumnName("plazo_devolucion_dias").HasDefaultValue(Gente360.Dominio.Carrera.ParametrosCarrera.PlazoDevolucionInicial);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => x.InstitucionId).IsUnique().HasDatabaseName("ux_parametros_carrera_institucion");
        });

        mb.Entity<ReglaCarrera>(e =>
        {
            e.ToTable("regla_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Regimen).HasColumnName("regimen").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.TipoAtestado).HasColumnName("tipo_atestado").HasMaxLength(100);
            e.Property(x => x.PuntosPorUnidad).HasColumnName("puntos_por_unidad").HasPrecision(10, 4);
            e.Property(x => x.HorasPorPunto).HasColumnName("horas_por_punto").HasPrecision(10, 4);
            e.Property(x => x.MaxPuntosPorActividad).HasColumnName("max_puntos_por_actividad").HasPrecision(10, 4);
            e.Property(x => x.TopeTotalCapacitacion).HasColumnName("tope_total_capacitacion").HasPrecision(10, 4);
            e.Property(x => x.AniosVigencia).HasColumnName("anios_vigencia");
            e.Property(x => x.Norma).HasColumnName("norma").HasMaxLength(300);
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde");
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
        });

        mb.Entity<ValorPuntoCarrera>(e =>
        {
            e.ToTable("valor_punto_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            e.Property(x => x.Resolucion).HasColumnName("resolucion").HasMaxLength(300);
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde");
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
        });

        mb.Entity<ReconocimientoCarrera>(e =>
        {
            e.ToTable("reconocimiento_carrera", t => t.HasCheckConstraint("ck_reconocimiento_sin_vencimiento_sustento",
                "NOT sin_vencimiento OR (norma_sustento IS NOT NULL AND documento_sustento_id IS NOT NULL)"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.AtestadoTipo).HasColumnName("atestado_tipo").HasMaxLength(100);
            e.Property(x => x.AtestadoId).HasColumnName("atestado_id");
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ReferenciaAtestadoExterno).HasColumnName("referencia_atestado_externo").HasMaxLength(200);
            e.Property(x => x.Puntos).HasColumnName("puntos").HasPrecision(10, 4);
            e.Property(x => x.Rige).HasColumnName("rige");
            e.Property(x => x.UltimoDiaPago).HasColumnName("ultimo_dia_pago");
            e.Property(x => x.SinVencimiento).HasColumnName("sin_vencimiento");
            e.Property(x => x.ReglaAplicadaId).HasColumnName("regla_aplicada_id");
            e.Property(x => x.ValorPuntoSnapshot).HasColumnName("valor_punto_snapshot").HasPrecision(14, 2);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CausaCierre).HasColumnName("causa_cierre").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.NormaSustento).HasColumnName("norma_sustento").HasMaxLength(300);
            e.Property(x => x.DocumentoSustentoId).HasColumnName("documento_sustento_id");
            e.Property(x => x.SinVencimientoEnRevision).HasColumnName("sin_vencimiento_en_revision").HasDefaultValue(false);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ReglaCarrera>().WithMany()
                .HasForeignKey(x => new { x.ReglaAplicadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            // Reconocimiento unico: un solo reconocimiento Local por atestado.
            e.HasIndex(x => new { x.InstitucionId, x.AtestadoTipo, x.AtestadoId }).IsUnique()
                .HasDatabaseName("ux_reconocimiento_carrera_atestado_local").HasFilter("origen = 'Local'");
            // Migrados / de otra institucion: dedup por persona + referencia externa.
            e.HasIndex(x => new { x.PersonaId, x.ReferenciaAtestadoExterno }).IsUnique()
                .HasDatabaseName("ux_reconocimiento_carrera_referencia_externa")
                .HasFilter("origen <> 'Local' AND referencia_atestado_externo IS NOT NULL");
        });

        mb.Entity<SaldoHorasCarrera>(e =>
        {
            // T19 (T4-m2): guarda de BD del saldo: una fila por (persona, modalidad) y horas nunca negativas.
            e.ToTable("saldo_horas_carrera", t => t.HasCheckConstraint("ck_saldo_horas_carrera_no_negativo",
                "horas_recibidas >= 0 AND horas_usadas >= 0 AND horas_disponibles >= 0 AND horas_perdidas >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Modalidad).HasColumnName("modalidad").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.HorasRecibidas).HasColumnName("horas_recibidas").HasPrecision(10, 2);
            e.Property(x => x.HorasUsadas).HasColumnName("horas_usadas").HasPrecision(10, 2);
            e.Property(x => x.HorasDisponibles).HasColumnName("horas_disponibles").HasPrecision(10, 2);
            e.Property(x => x.HorasPerdidas).HasColumnName("horas_perdidas").HasPrecision(10, 2);
            e.Property(x => x.CursoOrigenId).HasColumnName("curso_origen_id");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Modalidad }).IsUnique().HasDatabaseName("ux_saldo_horas_carrera_persona_modalidad");
        });

        mb.Entity<NovedadCarrera>(e =>
        {
            e.ToTable("novedad_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.ReconocimientoId).HasColumnName("reconocimiento_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Puntos).HasColumnName("puntos").HasPrecision(10, 4);
            e.Property(x => x.Valor).HasColumnName("valor").HasPrecision(14, 2);
            e.Property(x => x.Proporcion).HasColumnName("proporcion").HasPrecision(7, 4);
            e.Property(x => x.FechaEfectiva).HasColumnName("fecha_efectiva");
            e.Property(x => x.EstadoEntrega).HasColumnName("estado_entrega").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaEntrega).HasColumnName("fecha_entrega");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ReconocimientoCarrera>().WithMany()
                .HasForeignKey(x => new { x.ReconocimientoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.InstitucionId, x.EstadoEntrega });
            // Una sola novedad por reconocimiento y tipo: el cierre es idempotente aunque corra dos veces.
            e.HasIndex(x => new { x.ReconocimientoId, x.Tipo }).IsUnique()
                .HasDatabaseName("ux_novedad_carrera_reconocimiento_tipo").HasFilter("reconocimiento_id IS NOT NULL AND tipo = 'Baja'");
        });

        mb.Entity<SolicitudCarrera>(e =>
        {
            e.ToTable("solicitud_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaRecibo).HasColumnName("fecha_recibo");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResponsableEstudioId).HasColumnName("responsable_estudio_id");
            e.Property(x => x.ResolutorId).HasColumnName("resolutor_id");
            e.Property(x => x.FirmaId).HasColumnName("firma_id");
            e.Property(x => x.DocumentoResolucionId).HasColumnName("documento_resolucion_id");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoDevolucion).HasColumnName("motivo_devolucion").HasMaxLength(2000);
            e.Property(x => x.PlazoDevolucion).HasColumnName("plazo_devolucion");
            e.Property(x => x.RequisitoGrado).HasColumnName("requisito_grado").HasMaxLength(100);
            e.Property(x => x.RequisitoCapacitaciones).HasColumnName("requisito_capacitaciones").HasMaxLength(4000);
            e.Property(x => x.RequisitoFuente).HasColumnName("requisito_fuente").HasMaxLength(300);
            e.Property(x => x.MotivoDenegacion).HasColumnName("motivo_denegacion").HasMaxLength(2000);
            e.Property(x => x.PlazoRecurso).HasColumnName("plazo_recurso");
            e.Property(x => x.MetodoResolucion).HasColumnName("metodo_resolucion").HasMaxLength(10);
            e.Property(x => x.TipoAprobacionId).HasColumnName("tipo_aprobacion_id");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.InstitucionId, x.Estado });
        });

        // T23: recurso de impugnacion contra una solicitud denegada (una sola por resolucion).
        mb.Entity<RecursoCarrera>(e =>
        {
            e.ToTable("recurso_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Plazo).HasColumnName("plazo");
            e.Property(x => x.Resultado).HasColumnName("resultado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Extemporaneo).HasColumnName("extemporaneo");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(2000);
            e.Property(x => x.ResolutorId).HasColumnName("resolutor_id");
            e.Property(x => x.Fundamento).HasColumnName("fundamento").HasMaxLength(2000);
            e.Property(x => x.FechaResultado).HasColumnName("fecha_resultado");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudCarrera>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.SolicitudId).IsUnique().HasDatabaseName("ux_recurso_carrera_solicitud");
        });

        mb.Entity<EvaluacionAnual>(e =>
        {
            e.ToTable("evaluacion_anual");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Anio).HasColumnName("anio");
            e.Property(x => x.Calificacion).HasColumnName("calificacion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Fuente).HasColumnName("fuente").HasMaxLength(100);
            e.Property(x => x.JustificacionExcepcion).HasColumnName("justificacion_excepcion").HasMaxLength(500);
            e.Property(x => x.DocumentoId).HasColumnName("documento_id");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.Anio }).IsUnique().HasDatabaseName("ux_evaluacion_anual_persona_anio");
        });

        mb.Entity<SalarioReferencia>(e =>
        {
            e.ToTable("salario_referencia");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.SalarioCompuestoTotal).HasColumnName("salario_compuesto_total").HasPrecision(14, 2);
            e.Property(x => x.FechaCorte).HasColumnName("fecha_corte");
            e.Property(x => x.Fuente).HasColumnName("fuente").HasMaxLength(100);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.FechaCorte });
        });

        mb.Entity<SolicitudCarreraAtestado>(e =>
        {
            e.ToTable("solicitud_carrera_atestado");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.AtestadoTipo).HasColumnName("atestado_tipo").HasMaxLength(30);
            e.Property(x => x.AtestadoId).HasColumnName("atestado_id");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudCarrera>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.AtestadoTipo, x.AtestadoId }).IsUnique().HasDatabaseName("ux_solicitud_carrera_atestado");
        });

        // T19: juicio de afinidad persistido por atestado de la solicitud (la compuerta de aprobacion lo lee).
        mb.Entity<JuicioAfinidadCarrera>(e =>
        {
            e.ToTable("solicitud_carrera_juicio");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.AtestadoTipo).HasColumnName("atestado_tipo").HasMaxLength(30);
            e.Property(x => x.AtestadoId).HasColumnName("atestado_id");
            e.Property(x => x.Afin).HasColumnName("afin");
            e.Property(x => x.Fundamento).HasColumnName("fundamento").HasMaxLength(2000);
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudCarrera>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.AtestadoTipo, x.AtestadoId }).IsUnique().HasDatabaseName("ux_solicitud_carrera_juicio");
        });

        // Inc 27.1: pasos de aprobacion de la solicitud, copiados al presentarla (mismo patron que aprobacion_accion).
        mb.Entity<AprobacionCarrera>(e =>
        {
            e.ToTable("aprobacion_carrera");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.AprobadorPersonaId).HasColumnName("aprobador_persona_id");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(2000);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudCarrera>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.AprobadorPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.Orden, x.AprobadorPersonaId }).IsUnique().HasDatabaseName("ux_aprobacion_carrera");
        });

        // T19: plan congelado de la resolucion aprobada (lo que se firma y luego se materializa).
        mb.Entity<LineaResolucionCarrera>(e =>
        {
            e.ToTable("resolucion_carrera_linea");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.SolicitudId).HasColumnName("solicitud_id");
            e.Property(x => x.AtestadoTipo).HasColumnName("atestado_tipo").HasMaxLength(30);
            e.Property(x => x.AtestadoId).HasColumnName("atestado_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(300);
            e.Property(x => x.Puntos).HasColumnName("puntos").HasPrecision(10, 4);
            e.Property(x => x.ReglaAplicadaId).HasColumnName("regla_aplicada_id");
            e.Property(x => x.Norma).HasColumnName("norma").HasMaxLength(300);
            e.Property(x => x.Rige).HasColumnName("rige");
            e.Property(x => x.UltimoDiaPago).HasColumnName("ultimo_dia_pago");
            e.Property(x => x.ValorPunto).HasColumnName("valor_punto").HasPrecision(14, 2);
            e.Property(x => x.Proporcion).HasColumnName("proporcion").HasPrecision(7, 4);
            e.Property(x => x.Modalidad).HasColumnName("modalidad").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.HorasCurso).HasColumnName("horas_curso").HasPrecision(10, 2);
            e.Property(x => x.HorasUsadas).HasColumnName("horas_usadas").HasPrecision(10, 2);
            e.Property(x => x.HorasSobrantes).HasColumnName("horas_sobrantes").HasPrecision(10, 2);
            e.Property(x => x.Orden).HasColumnName("orden");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<SolicitudCarrera>().WithMany()
                .HasForeignKey(x => new { x.SolicitudId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ReglaCarrera>().WithMany()
                .HasForeignKey(x => new { x.ReglaAplicadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SolicitudId, x.AtestadoTipo, x.AtestadoId }).IsUnique().HasDatabaseName("ux_resolucion_carrera_linea");
        });
    }

    private static void ConfigurarManualPuestos(ModelBuilder mb)
    {
        mb.Entity<ParametrosManualPuestos>(e =>
        {
            e.ToTable("parametros_manual_puestos");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaAprobadoraId).HasColumnName("persona_aprobadora_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany().HasForeignKey(x => new { x.PersonaAprobadoraId, x.InstitucionId }).HasPrincipalKey(x => new { x.Id, x.InstitucionId }).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.InstitucionId).IsUnique().HasDatabaseName("ux_parametros_manual_puestos_institucion");
        });

        mb.Entity<CatalogoGradoAcademico>(e =>
        {
            e.ToTable("catalogo_grado_academico");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.TipoCategoria).HasColumnName("tipo_categoria").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Nombre }).IsUnique().HasDatabaseName("ux_catalogo_grado_academico_nombre");
        });

        mb.Entity<DescripcionPuesto>(e =>
        {
            e.ToTable("descripcion_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.ClasePuestoId).HasColumnName("clase_puesto_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CodigoClase).HasColumnName("codigo_clase").HasMaxLength(50);
            e.Property(x => x.Proposito).HasColumnName("proposito").HasMaxLength(4000);
            e.Property(x => x.ResultadosEsperados).HasColumnName("resultados_esperados").HasMaxLength(4000);
            e.Property(x => x.ImpactoGestion).HasColumnName("impacto_gestion").HasMaxLength(4000);
            e.Property(x => x.RelacionesTrabajo).HasColumnName("relaciones_trabajo").HasMaxLength(4000);
            e.Property(x => x.ActivosEquipoMateriales).HasColumnName("activos_equipo_materiales").HasMaxLength(4000);
            e.Property(x => x.IndependenciaFuncional).HasColumnName("independencia_funcional").HasMaxLength(4000);
            e.Property(x => x.SupervisionEjercida).HasColumnName("supervision_ejercida").HasMaxLength(4000);
            e.Property(x => x.MedioAmbiente).HasColumnName("medio_ambiente").HasMaxLength(4000);
            e.Property(x => x.ExigenciasFisicas).HasColumnName("exigencias_fisicas").HasMaxLength(4000);
            e.Property(x => x.CatalogoGradoAcademicoId).HasColumnName("catalogo_grado_academico_id");
            e.Property(x => x.PolizaFidelidad).HasColumnName("poliza_fidelidad");
            e.Property(x => x.PersonalACargo).HasColumnName("personal_a_cargo").HasMaxLength(1000);
            e.Property(x => x.Categoria).HasColumnName("categoria").HasMaxLength(50);
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(2000);
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.AprobadoPor).HasColumnName("aprobado_por");
            e.Property(x => x.FechaAprobacion).HasColumnName("fecha_aprobacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la clase debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClasePuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuesta: el grado del catalogo debe ser de la MISMA institucion.
            e.HasOne<CatalogoGradoAcademico>().WithMany()
                .HasForeignKey(x => new { x.CatalogoGradoAcademicoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.ClasePuestoId, x.Version }).IsUnique().HasDatabaseName("ux_descripcion_puesto_version");
            // Una sola Vigente y una sola abierta por clase (predicados sobre el texto del enum, que se guarda como string).
            e.HasIndex(new[] { nameof(DescripcionPuesto.InstitucionId), nameof(DescripcionPuesto.ClasePuestoId) }, "ux_descripcion_puesto_vigente").IsUnique()
                .HasFilter("estado = 'Vigente'");
            e.HasIndex(new[] { nameof(DescripcionPuesto.InstitucionId), nameof(DescripcionPuesto.ClasePuestoId) }, "ux_descripcion_puesto_abierta").IsUnique()
                .HasFilter("estado IN ('Borrador','Pendiente','Devuelto')");
        });

        mb.Entity<ItemDescripcionPuesto>(e =>
        {
            e.ToTable("item_descripcion_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.DescripcionPuestoId).HasColumnName("descripcion_puesto_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.Texto).HasColumnName("texto").HasMaxLength(2000);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<DescripcionPuesto>().WithMany()
                .HasForeignKey(x => new { x.DescripcionPuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.DescripcionPuestoId, x.Tipo, x.Orden });
        });

        // --- Manual de Puestos, Etapa 2 (Inc 30) ---
        mb.Entity<AusenciaTitularPlaza>(e =>
        {
            e.ToTable("ausencia_titular_plaza", t =>
            {
                t.HasCheckConstraint("ck_ausencia_titular_plaza_rango", "hasta IS NULL OR hasta >= desde");
                t.HasCheckConstraint("ck_ausencia_titular_plaza_motivo", "char_length(motivo) BETWEEN 1 AND 120");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PlazaId).HasColumnName("plaza_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Desde).HasColumnName("desde");
            e.Property(x => x.Hasta).HasColumnName("hasta");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(120);
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.RegistradaPor).HasColumnName("registrada_por");
            e.Property(x => x.FechaRegistro).HasColumnName("fecha_registro");
            e.Property(x => x.CerradaPor).HasColumnName("cerrada_por");
            e.Property(x => x.FechaCierre).HasColumnName("fecha_cierre");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Plaza>().WithMany()
                .HasForeignKey(x => new { x.PlazaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PlazaId }).IsUnique().HasFilter("hasta IS NULL").HasDatabaseName("ux_ausencia_titular_plaza_abierta");
            e.HasIndex(x => new { x.PlazaId, x.InstitucionId });
            e.HasIndex(x => new { x.PersonaId, x.InstitucionId });
        });

        mb.Entity<ManualPuestoEspecifico>(e =>
        {
            e.ToTable("manual_puesto_especifico");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PlazaId).HasColumnName("plaza_id");
            e.Property(x => x.ColegioProfesional).HasColumnName("colegio_profesional");
            e.Property(x => x.Finalizado).HasColumnName("finalizado");
            e.Property(x => x.FinalizadoPor).HasColumnName("finalizado_por");
            e.Property(x => x.FechaFinalizado).HasColumnName("fecha_finalizado");
            e.Property(x => x.FechaActualizacion).HasColumnName("fecha_actualizacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Plaza>().WithMany()
                .HasForeignKey(x => new { x.PlazaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PlazaId }).IsUnique().HasDatabaseName("ux_manual_puesto_especifico_plaza");
        });

        mb.Entity<RequisitoPuestoEspecifico>(e =>
        {
            e.ToTable("requisito_puesto_especifico", t =>
            {
                t.HasCheckConstraint("ck_requisito_puesto_especifico_tipo", "tipo IN ('Academico','Experiencia','Capacitacion','Legal','Otro')");
                t.HasCheckConstraint("ck_requisito_puesto_especifico_grado", "tipo = 'Academico' OR grado_academico_id IS NULL");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.ManualPuestoEspecificoId).HasColumnName("manual_puesto_especifico_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.GradoAcademicoId).HasColumnName("grado_academico_id");
            e.Property(x => x.Texto).HasColumnName("texto").HasMaxLength(1000);
            e.Property(x => x.Orden).HasColumnName("orden");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<ManualPuestoEspecifico>().WithMany()
                .HasForeignKey(x => new { x.ManualPuestoEspecificoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CatalogoGradoAcademico>().WithMany()
                .HasForeignKey(x => new { x.GradoAcademicoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ManualPuestoEspecificoId, x.Tipo, x.Orden });
        });

        mb.Entity<HistorialManualPuesto>(e =>
        {
            e.ToTable("historial_manual_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.ClasePuestoId).HasColumnName("clase_puesto_id");
            e.Property(x => x.Numero).HasColumnName("numero");
            e.Property(x => x.DescripcionPuestoId).HasColumnName("descripcion_puesto_id");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(30);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClasePuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DescripcionPuesto>().WithMany()
                .HasForeignKey(x => new { x.DescripcionPuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.ClasePuestoId, x.Numero }).IsUnique().HasDatabaseName("ux_historial_manual_puesto_numero");
        });

        mb.Entity<CambioHistorialManualPuesto>(e =>
        {
            e.ToTable("cambio_historial_manual_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.HistorialId).HasColumnName("historial_id");
            e.Property(x => x.Campo).HasColumnName("campo").HasMaxLength(60);
            e.Property(x => x.ValorAnterior).HasColumnName("valor_anterior");
            e.Property(x => x.ValorNuevo).HasColumnName("valor_nuevo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<HistorialManualPuesto>().WithMany(h => h.Cambios)
                .HasForeignKey(x => new { x.HistorialId, x.InstitucionId })
                .HasPrincipalKey(h => new { h.Id, h.InstitucionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.HistorialId);
        });
    }

    private static void ConfigurarReclutamiento(ModelBuilder mb)
    {
        mb.Entity<SeleccionReclutamiento>(e =>
        {
            e.ToTable("seleccion_reclutamiento");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Concurso).HasColumnName("concurso").HasMaxLength(100);
            e.Property(x => x.TipoConcurso).HasColumnName("tipo_concurso").HasMaxLength(50);
            e.Property(x => x.Resultado).HasColumnName("resultado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaCierre).HasColumnName("fecha_cierre");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(1000);
            e.Property(x => x.PlazaCodigo).HasColumnName("plaza_codigo").HasMaxLength(100);
            e.Property(x => x.Cargo).HasColumnName("cargo").HasMaxLength(300);
            e.Property(x => x.IdCandidato).HasColumnName("id_candidato").HasMaxLength(100);
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Identificacion).HasColumnName("identificacion").HasMaxLength(50);
            e.Property(x => x.NombreCandidato).HasColumnName("nombre_candidato").HasMaxLength(300);
            e.Property(x => x.EstadoLocal).HasColumnName("estado_local").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Puntaje).HasColumnName("puntaje");
            e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
            e.Property(x => x.Recibido).HasColumnName("recibido");
            e.Property(x => x.Procesado).HasColumnName("procesado");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Concurso }).IsUnique();
        });
        mb.Entity<EventoReclutamientoRecibido>(e =>
        {
            e.ToTable("evento_reclutamiento_recibido");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.EventoId).HasColumnName("evento_id").HasMaxLength(200);
            e.Property(x => x.Recibido).HasColumnName("recibido");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.EventoId }).IsUnique();
        });
    }

    private static void ConfigurarOrganigrama(ModelBuilder mb)
    {
        mb.Entity<TipoUnidad>(e =>
        {
            e.ToTable("tipo_unidad");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.NivelDefault).HasColumnName("nivel_default");
            e.Property(x => x.Orden).HasColumnName("orden");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
        });
        mb.Entity<Unidad>(e =>
        {
            e.Property(x => x.TipoUnidadId).HasColumnName("tipo_unidad_id");
            e.Property(x => x.NivelJerarquico).HasColumnName("nivel_jerarquico").HasDefaultValue(0);
            // FK compuesta: el tipo debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<TipoUnidad>().WithMany()
                .HasForeignKey(x => new { x.TipoUnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
        });
        // Jefatura con vigencia. El no-solapamiento por unidad (EXCLUDE USING gist) se declara en la migracion.
        mb.Entity<JefaturaUnidad>(e =>
        {
            e.ToTable("jefatura_unidad", t => t.HasCheckConstraint("ck_jefatura_unidad_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.VigenciaDesde).HasColumnName("vigencia_desde");
            e.Property(x => x.VigenciaHasta).HasColumnName("vigencia_hasta");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(500);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.UnidadId, x.VigenciaDesde });
        });
        // Delegacion/suplencia de aprobaciones con vigencia. El solape se valida en el servicio (depende del alcance/tipo de tramite).
        mb.Entity<DelegacionAprobacion>(e =>
        {
            e.ToTable("delegacion_aprobacion", t => t.HasCheckConstraint("ck_delegacion_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaDeleganteId).HasColumnName("persona_delegante_id");
            e.Property(x => x.PersonaSuplenteId).HasColumnName("persona_suplente_id");
            e.Property(x => x.Alcance).HasColumnName("alcance").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TipoTramite).HasColumnName("tipo_tramite").HasMaxLength(50);
            e.Property(x => x.VigenciaDesde).HasColumnName("vigencia_desde");
            e.Property(x => x.VigenciaHasta).HasColumnName("vigencia_hasta");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LimiteMonto).HasColumnName("limite_monto").HasPrecision(18, 2);
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(500);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaDeleganteId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaSuplenteId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaDeleganteId, x.VigenciaDesde });
            e.HasIndex(x => new { x.InstitucionId, x.PersonaSuplenteId });
        });
        // Snapshot append-only de la cadena resuelta al aprobar (referencia polimorfica EntidadTipo/EntidadId, SIN FK).
        mb.Entity<SnapshotCadenaAprobacion>(e =>
        {
            e.ToTable("snapshot_cadena_aprobacion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.EntidadTipo).HasColumnName("entidad_tipo").HasMaxLength(50);
            e.Property(x => x.EntidadId).HasColumnName("entidad_id");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.CadenaJson).HasColumnName("cadena_json");
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.EntidadTipo, x.EntidadId });
        });
    }

    private static void ConfigurarCatalogos(ModelBuilder mb)
    {
        // --- Catalogos GLOBALES: sin institucion_id y sin RLS; la app solo lee (se siembran como admin). ---
        mb.Entity<Pais>(e =>
        {
            e.ToTable("pais");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(10);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.HasIndex(x => x.Codigo).IsUnique();
        });
        mb.Entity<NivelAcademico>(e =>
        {
            e.ToTable("nivel_academico");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.Orden).HasColumnName("orden");
            e.HasIndex(x => x.Nombre).IsUnique();
        });
        mb.Entity<InstitucionEducativa>(e =>
        {
            e.ToTable("institucion_educativa");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.PaisCodigo).HasColumnName("pais_codigo").HasMaxLength(10);
            e.HasIndex(x => x.Nombre).IsUnique();
        });

        // --- Catalogos POR INSTITUCION: institucion_id + RLS (ver migracion). ---
        mb.Entity<Unidad>(e =>
        {
            e.ToTable("unidad");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.PadreId).HasColumnName("padre_id");
            e.Property(x => x.JefaturaPersonaId).HasColumnName("jefatura_persona_id");
            // FK compuesta: la jefatura debe ser una persona de la MISMA institucion.
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.JefaturaPersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: el padre debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne(x => x.Padre).WithMany(x => x.Hijos)
                .HasForeignKey(x => new { x.PadreId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
        });
        ConfigurarSimple<ClasePuesto>(mb, "clase_puesto");
        mb.Entity<ClasePuesto>(e =>
        {
            e.Property(x => x.Estrato).HasColumnName("estrato").HasMaxLength(50).HasDefaultValue("");
            e.Property(x => x.NivelNumerico).HasColumnName("nivel_numerico");
            e.Property(x => x.Subnivel).HasColumnName("subnivel").HasMaxLength(50);
            e.Property(x => x.EsClaseAncha).HasColumnName("es_clase_ancha");
            e.Property(x => x.ClaseAnchaPadreId).HasColumnName("clase_ancha_padre_id");
            e.Property(x => x.Regimen).HasColumnName("regimen").HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(RegimenClasificacion.ServicioCivil);
            e.Property(x => x.CategoriaSalarialId).HasColumnName("categoria_salarial_id");
            e.Property(x => x.FuenteNormativa).HasColumnName("fuente_normativa").HasMaxLength(500);
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde");
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuestas: padre (clase ancha) y categoria deben ser de la MISMA institucion.
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClaseAnchaPadreId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CategoriaSalarial>().WithMany()
                .HasForeignKey(x => new { x.CategoriaSalarialId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<EspecialidadPuesto>(e =>
        {
            e.ToTable("especialidad_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(50);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.ClaseDePuestoId).HasColumnName("clase_de_puesto_id");
            e.Property(x => x.RequisitosAcademicos).HasColumnName("requisitos_academicos").HasMaxLength(2000);
            e.Property(x => x.ColegioProfesionalRequerido).HasColumnName("colegio_profesional_requerido");
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde");
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<ClasePuesto>().WithMany()
                .HasForeignKey(x => new { x.ClaseDePuestoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).IsUnique();
        });
        mb.Entity<CategoriaSalarial>(e =>
        {
            e.ToTable("categoria_salarial");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.CodigoCategoria).HasColumnName("codigo_categoria").HasMaxLength(50);
            e.Property(x => x.NivelSalarial).HasColumnName("nivel_salarial").HasMaxLength(50);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SalarioBase).HasColumnName("salario_base").HasColumnType("numeric(14,2)");
            e.Property(x => x.MontoGlobal).HasColumnName("monto_global").HasColumnType("numeric(14,2)");
            e.Property(x => x.ResolucionEscala).HasColumnName("resolucion_escala").HasMaxLength(500);
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde");
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.Property(x => x.Profesional).HasColumnName("profesional").HasDefaultValue(false);
            e.Property(x => x.Activo).HasColumnName("activo");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasIndex(x => new { x.InstitucionId, x.CodigoCategoria }).IsUnique();
        });
        ConfigurarSimple<TipoDocumental>(mb, "tipo_documental");
        // Clave alterna (id, institucion_id): permite la FK compuesta desde documento (las FK no respetan RLS).
        mb.Entity<TipoDocumental>().HasAlternateKey(x => new { x.Id, x.InstitucionId });
    }

    private static void ConfigurarExpediente(ModelBuilder mb)
    {
        mb.Entity<Persona>(e =>
        {
            e.ToTable("persona");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.TipoIdentificacion).HasColumnName("tipo_identificacion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.NumeroIdentificacion).HasColumnName("numero_identificacion").HasMaxLength(50);
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            e.Property(x => x.PrimerApellido).HasColumnName("primer_apellido").HasMaxLength(200);
            e.Property(x => x.SegundoApellido).HasColumnName("segundo_apellido").HasMaxLength(200);
            e.Property(x => x.FechaNacimiento).HasColumnName("fecha_nacimiento");
            e.Property(x => x.Correo).HasColumnName("correo").HasMaxLength(200);
            e.Property(x => x.Telefono).HasColumnName("telefono").HasMaxLength(50);
            e.Property(x => x.Direccion).HasColumnName("direccion").HasMaxLength(500);
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaIngreso).HasColumnName("fecha_ingreso");
            e.Property(x => x.FechaBaseAntiguedad).HasColumnName("fecha_base_antiguedad");
            e.Property(x => x.ContactosEmergenciaJson).HasColumnName("contactos_emergencia").HasColumnType("jsonb");
            e.Property(x => x.BeneficiariosJson).HasColumnName("beneficiarios").HasColumnType("jsonb");
            e.Property(x => x.CamposAdicionalesJson).HasColumnName("campos_adicionales").HasColumnType("jsonb");
            e.Property(x => x.EstadoCivil).HasColumnName("estado_civil").HasMaxLength(20);
            e.Property(x => x.Nacionalidad).HasColumnName("nacionalidad").HasMaxLength(100);
            e.Property(x => x.Sexo).HasColumnName("sexo").HasMaxLength(20);
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            // FK compuesta: la unidad debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.TipoIdentificacion, x.NumeroIdentificacion }).IsUnique();
            e.HasIndex(x => new { x.InstitucionId, x.Estado });
        });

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

        mb.Entity<DocumentoIngreso>(e =>
        {
            e.ToTable("documento_ingreso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(30);
            e.Property(x => x.FechaEmision).HasColumnName("fecha_emision");
            e.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            e.Property(x => x.DocumentoId).HasColumnName("documento_id");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasMaxLength(30);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaRegistro).HasColumnName("fecha_registro");
            e.Property(x => x.AnuladoPor).HasColumnName("anulado_por");
            e.Property(x => x.FechaAnulacion).HasColumnName("fecha_anulacion");
            e.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(500);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.InstitucionId, x.FechaVencimiento });
        });

        // Nombramiento con vigencia. El no-solapamiento (EXCLUDE USING gist) se declara en la migracion.
        mb.Entity<Nombramiento>(e =>
        {
            e.ToTable("nombramiento", t => t.HasCheckConstraint("ck_nombramiento_rango", "vigencia_hasta IS NULL OR vigencia_hasta > vigencia_desde"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Puesto).HasColumnName("puesto").HasMaxLength(200);
            e.Property(x => x.Clase).HasColumnName("clase").HasMaxLength(200);
            e.Property(x => x.Especialidad).HasColumnName("especialidad").HasMaxLength(200);
            e.Property(x => x.UnidadId).HasColumnName("unidad_id");
            e.Property(x => x.Jornada).HasColumnName("jornada").HasMaxLength(50);
            e.Property(x => x.JornadaId).HasColumnName("jornada_id");
            e.Property(x => x.Condicion).HasColumnName("condicion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.NumeroAccionPersonal).HasColumnName("numero_accion_personal").HasMaxLength(100);
            e.Property(x => x.PlazaId).HasColumnName("plaza_id");
            e.Property(x => x.VigenciaDesde).HasColumnName("vigencia_desde");
            e.Property(x => x.VigenciaHasta).HasColumnName("vigencia_hasta");
            e.Property(x => x.EsSustitucion).HasColumnName("es_sustitucion").HasDefaultValue(false);
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuestas: persona, unidad y plaza de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unidad>().WithMany()
                .HasForeignKey(x => new { x.UnidadId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Gente360.Dominio.Plazas.Plaza>().WithMany()
                .HasForeignKey(x => new { x.PlazaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            // FK compuesta: la jornada debe ser de la MISMA institucion (Inc 27).
            e.HasOne<Jornada>().WithMany()
                .HasForeignKey(x => new { x.JornadaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.VigenciaDesde });
            e.HasIndex(x => new { x.PlazaId, x.InstitucionId });
        });

        mb.Entity<PeriodoNoComputable>(e =>
        {
            e.ToTable("periodo_no_computable", t =>
            {
                t.HasCheckConstraint("ck_periodo_no_computable_tipo", "tipo IN ('licencia_sin_goce','incapacidad')");
                t.HasCheckConstraint("ck_periodo_no_computable_fechas", "hasta IS NULL OR hasta >= desde");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(50);
            e.Property(x => x.Desde).HasColumnName("desde");
            e.Property(x => x.Hasta).HasColumnName("hasta");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuesta: la persona debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        mb.Entity<ReconocimientoAnualidad>(e =>
        {
            e.ToTable("reconocimiento_anualidad", t =>
            {
                t.HasCheckConstraint("ck_reconocimiento_anualidad_estado", "estado IN ('Registrado','Aprobado','Rechazado','Anulado')");
                t.HasCheckConstraint("ck_reconocimiento_anualidad_cantidad", "cantidad BETWEEN 1 AND 60");
                t.HasCheckConstraint("ck_reconocimiento_anualidad_origen",
                    "(origen = 'Institucion' AND primer_anio >= 1 AND entidad IS NULL AND desde IS NULL AND hasta IS NULL) OR "
                    + "(origen = 'OtraInstitucion' AND primer_anio IS NULL AND entidad IS NOT NULL AND desde IS NOT NULL AND hasta >= desde)");
                // Separacion de funciones tambien en la base: aprueba o rechaza otra persona que quien registro.
                t.HasCheckConstraint("ck_reconocimiento_anualidad_resolucion",
                    "(estado = 'Registrado' AND resuelto_por IS NULL) OR estado = 'Anulado' OR (resuelto_por IS NOT NULL AND resuelto_por <> registrado_por)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Entidad).HasColumnName("entidad").HasMaxLength(200);
            e.Property(x => x.PrimerAnio).HasColumnName("primer_anio");
            e.Property(x => x.Desde).HasColumnName("desde");
            e.Property(x => x.Hasta).HasColumnName("hasta");
            e.Property(x => x.Cantidad).HasColumnName("cantidad");
            e.Property(x => x.Rige).HasColumnName("rige");
            e.Property(x => x.Resolucion).HasColumnName("resolucion").HasMaxLength(100);
            e.Property(x => x.DocumentoId).HasColumnName("documento_id");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.FechaResolucion).HasColumnName("fecha_resolucion");
            e.Property(x => x.MotivoResolucion).HasColumnName("motivo_resolucion").HasMaxLength(1000);
            e.Ignore(x => x.Activo);
            e.Ignore(x => x.UltimoAnio);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuestas: la persona y el documento deben ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Documento>().WithMany()
                .HasForeignKey(x => new { x.DocumentoId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        mb.Entity<Documento>(e =>
        {
            e.ToTable("documento", t =>
            {
                t.HasCheckConstraint("ck_documento_confidencialidad", "confidencialidad IN ('normal', 'confidencial', 'reservado')");
                t.HasCheckConstraint("ck_documento_huella", "length(huella_sha256) = 64");
                t.HasCheckConstraint("ck_documento_tamano", "tamano_bytes >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.TipoDocumentalId).HasColumnName("tipo_documental_id");
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(300);
            e.Property(x => x.HuellaSha256).HasColumnName("huella_sha256").HasMaxLength(64);
            e.Property(x => x.ReferenciaObjeto).HasColumnName("referencia_objeto").HasMaxLength(500);
            e.Property(x => x.TamanoBytes).HasColumnName("tamano_bytes");
            e.Property(x => x.Confidencialidad).HasColumnName("confidencialidad").HasMaxLength(20);
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.EntidadTipo).HasColumnName("entidad_tipo").HasMaxLength(60);
            e.Property(x => x.EntidadId).HasColumnName("entidad_id");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuestas: persona y tipo documental deben ser de la MISMA institucion.
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoDocumental>().WithMany()
                .HasForeignKey(x => new { x.TipoDocumentalId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
            e.HasIndex(x => new { x.InstitucionId, x.EntidadTipo, x.EntidadId });
        });

        mb.Entity<Cese>(e =>
        {
            e.ToTable("cese");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.NombramientoId).HasColumnName("nombramiento_id");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(500);
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.Property(x => x.NumeroAccionPersonal).HasColumnName("numero_accion_personal").HasMaxLength(100);
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Nombramiento>().WithMany().HasForeignKey(x => x.NombramientoId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

        ConfigurarAtestado<GradoAcademico>(mb, "grado_academico", e =>
        {
            e.Property(x => x.NivelAcademicoId).HasColumnName("nivel_academico_id");
            e.Property(x => x.InstitucionEducativaId).HasColumnName("institucion_educativa_id");
            e.Property(x => x.PaisId).HasColumnName("pais_id");
            e.Property(x => x.Carrera).HasColumnName("carrera").HasMaxLength(300);
            e.Property(x => x.Enfasis).HasColumnName("enfasis").HasMaxLength(300);
            e.Property(x => x.Titulo).HasColumnName("titulo").HasMaxLength(300);
            e.Property(x => x.FechaObtencion).HasColumnName("fecha_obtencion");
            e.Property(x => x.NumeroTituloRegistro).HasColumnName("numero_titulo_registro").HasMaxLength(100);
            e.Property(x => x.ReconocimientoEquiparacion).HasColumnName("reconocimiento_equiparacion").HasMaxLength(300);
            e.Property(x => x.IncorporacionColegio).HasColumnName("incorporacion_colegio").HasMaxLength(300);
            e.Property(x => x.OrigenLicenciatura).HasColumnName("origen_licenciatura").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.FechaReconocimiento).HasColumnName("fecha_reconocimiento").HasColumnType("date");
            // Catalogos GLOBALES (sin RLS): la FK es segura.
            e.HasOne<NivelAcademico>().WithMany().HasForeignKey(x => x.NivelAcademicoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<InstitucionEducativa>().WithMany().HasForeignKey(x => x.InstitucionEducativaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Pais>().WithMany().HasForeignKey(x => x.PaisId).OnDelete(DeleteBehavior.Restrict);
        });
        ConfigurarAtestado<Certificacion>(mb, "certificacion", e =>
        {
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(300);
            e.Property(x => x.EntidadEmisora).HasColumnName("entidad_emisora").HasMaxLength(300);
            e.Property(x => x.NumeroCertificado).HasColumnName("numero_certificado").HasMaxLength(100);
            e.Property(x => x.FechaEmision).HasColumnName("fecha_emision");
            e.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            e.Property(x => x.EnlaceVerificacionEmisor).HasColumnName("enlace_verificacion_emisor").HasMaxLength(500);
        });
        ConfigurarAtestado<Capacitacion>(mb, "capacitacion", e =>
        {
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(300);
            e.Property(x => x.EntidadOrganizadora).HasColumnName("entidad_organizadora").HasMaxLength(300);
            e.Property(x => x.Modalidad).HasColumnName("modalidad").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Horas).HasColumnName("horas").HasPrecision(7, 1);
            e.Property(x => x.FechaInicio).HasColumnName("fecha_inicio");
            e.Property(x => x.FechaFin).HasColumnName("fecha_fin");
            e.Property(x => x.AreaTematica).HasColumnName("area_tematica").HasMaxLength(200);
            e.Property(x => x.Financiamiento).HasColumnName("financiamiento").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Certificado).HasColumnName("certificado").HasMaxLength(300);
            e.Property(x => x.FechaReconocimiento).HasColumnName("fecha_reconocimiento").HasColumnType("date");
            e.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento").HasColumnType("date");
            e.ToTable("capacitacion", t =>
            {
                t.HasCheckConstraint("ck_capacitacion_horas", "horas > 0");
                t.HasCheckConstraint("ck_capacitacion_fechas", "fecha_fin IS NULL OR fecha_fin >= fecha_inicio");
            });
        });
        ConfigurarAtestado<ExperienciaLaboral>(mb, "experiencia_laboral", e =>
        {
            e.Property(x => x.Empleador).HasColumnName("empleador").HasMaxLength(300);
            e.Property(x => x.Interna).HasColumnName("interna");
            e.Property(x => x.SectorPublico).HasColumnName("sector_publico");
            e.Property(x => x.Puesto).HasColumnName("puesto").HasMaxLength(200);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaInicio).HasColumnName("fecha_inicio");
            e.Property(x => x.FechaFin).HasColumnName("fecha_fin");
            e.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(2000);
            e.Property(x => x.Constancia).HasColumnName("constancia").HasMaxLength(300);
        });
        ConfigurarAtestado<Idioma>(mb, "idioma", e =>
        {
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(100);
            e.Property(x => x.Nivel).HasColumnName("nivel").HasConversion<string>().HasMaxLength(2);
            e.Property(x => x.Constancia).HasColumnName("constancia").HasMaxLength(300);
            e.Property(x => x.Colegio).HasColumnName("colegio").HasMaxLength(200);
            e.Property(x => x.NumeroCarne).HasColumnName("numero_carne").HasMaxLength(100);
            e.Property(x => x.EstadoColegiatura).HasColumnName("estado_colegiatura").HasMaxLength(50);
            e.Property(x => x.FechaVencimientoColegiatura).HasColumnName("fecha_vencimiento_colegiatura");
        });
    }

    private static void ConfigurarAtestado<T>(ModelBuilder mb, string tabla, Action<Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T>> campos)
        where T : Gente360.Dominio.Expediente.Atestados.Atestado =>
        mb.Entity<T>(e =>
        {
            e.ToTable(tabla);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            e.Property(x => x.EstadoVerificacion).HasColumnName("estado_verificacion").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion");
            e.Property(x => x.CreadoPor).HasColumnName("creado_por");
            e.Property(x => x.EnRevisionPor).HasColumnName("en_revision_por");
            e.Property(x => x.VerificadoPor).HasColumnName("verificado_por");
            e.Property(x => x.FechaVerificacion).HasColumnName("fecha_verificacion");
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            campos(e);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            // FK compuesta: la persona debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId });
        });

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
            e.Property(x => x.Activo).HasColumnName("activo").HasDefaultValue(true);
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
            e.Property(x => x.TotpSecret).HasColumnName("totp_secret").HasMaxLength(500); // cifrado (Data Protection), no base32
            e.Property(x => x.TotpUltimoStep).HasColumnName("totp_ultimo_step");
            e.Property(x => x.MfaHabilitado).HasColumnName("mfa_habilitado").HasDefaultValue(false);
            e.Property(x => x.DebeCambiarClave).HasColumnName("debe_cambiar_clave").HasDefaultValue(false);
            e.Property(x => x.PersonaId).HasColumnName("persona_id");
            // Vinculo confirmado por custodia (Inc 33.2). Trigger y CHECK en la migracion Inc332VinculoPersona.
            e.Property(x => x.PersonaConfirmadaId).HasColumnName("persona_confirmada_id");
            // FK compuesta: la persona ligada debe ser de la MISMA institucion (las FK no respetan RLS).
            e.HasOne<Persona>().WithMany()
                .HasForeignKey(x => new { x.PersonaId, x.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.Correo }).IsUnique().AreNullsDistinct(false);
            e.HasMany(x => x.Roles).WithOne(x => x.Usuario).HasForeignKey(x => x.UsuarioId);
            e.HasMany(x => x.AccesosReservados).WithOne().HasForeignKey(x => x.UsuarioId);
        });

        // Recursos reservados (Inc 28): confirmacion de custodia por usuario y recurso.accion. En public: seguridad general
        // (planilla hoy; judicial, dietas y viaticos despues). FK simple a usuario (como usuario_rol): usuario.institucion_id
        // admite nulos, asi que el servicio valida que el usuario sea de la institucion.
        mb.Entity<AccesoReservado>(e =>
        {
            e.ToTable("acceso_reservado", t =>
            {
                t.HasCheckConstraint("ck_acceso_reservado_no_autoconfirmado", "confirmado_por <> usuario_id");
                t.HasCheckConstraint("ck_acceso_reservado_estado", "estado IN ('Confirmado','Suspendido')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Recurso).HasColumnName("recurso").HasMaxLength(50).IsRequired();
            e.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(50).IsRequired();
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.ConfirmadoPor).HasColumnName("confirmado_por");
            e.Property(x => x.ConfirmadoEn).HasColumnName("confirmado_en");
            e.Property(x => x.MotivoSuspension).HasColumnName("motivo_suspension").HasMaxLength(500);
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasIndex(x => new { x.InstitucionId, x.UsuarioId, x.Recurso, x.Accion }).IsUnique();
            e.HasIndex(x => x.UsuarioId);
        });

        mb.Entity<CustodioAcceso>(e =>
        {
            e.ToTable("custodio_acceso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Recurso).HasColumnName("recurso").HasMaxLength(50).IsRequired();
            e.Property(x => x.DesignadoPor).HasColumnName("designado_por");
            e.Property(x => x.DesignadoEn).HasColumnName("designado_en");
            e.Property(x => x.RetiradoEn).HasColumnName("retirado_en");
            e.HasOne<Institucion>().WithMany().HasForeignKey(x => x.InstitucionId);
            e.HasOne<Usuario>().WithMany(u => u.CustodiasAcceso).HasForeignKey(x => x.UsuarioId);
            e.HasIndex(x => new { x.InstitucionId, x.UsuarioId, x.Recurso }).IsUnique()
                .HasDatabaseName("ux_custodio_acceso_vigente").HasFilter("retirado_en IS NULL");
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
            e.Property(x => x.ValorNuevo).HasColumnName("valor_nuevo");
            e.Property(x => x.Fecha).HasColumnName("fecha");
            e.HasIndex(x => x.InstitucionId);
        });
    }
}
