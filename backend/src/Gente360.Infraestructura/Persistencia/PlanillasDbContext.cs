using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Corridas;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Planillas.Rebajos;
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
    public DbSet<ParametroInstitucion> ParametrosInstitucion => Set<ParametroInstitucion>();
    public DbSet<ConfiguracionPlanilla> Configuraciones => Set<ConfiguracionPlanilla>();
    public DbSet<Concepto> Conceptos => Set<Concepto>();
    public DbSet<ConceptoVersion> ConceptoVersiones => Set<ConceptoVersion>();
    public DbSet<PlusSalarial> Pluses => Set<PlusSalarial>();
    public DbSet<ColumnaEstructuraPlus> ColumnasEstructuraPlus => Set<ColumnaEstructuraPlus>();
    public DbSet<PlusPuesto> PlusesPuesto => Set<PlusPuesto>();

    public DbSet<PeriodoPago> Periodos => Set<PeriodoPago>();
    public DbSet<PerfilPago> PerfilesPago => Set<PerfilPago>();
    public DbSet<CuentaPago> CuentasPago => Set<CuentaPago>();
    public DbSet<CreditoFiscal> CreditosFiscales => Set<CreditoFiscal>();
    public DbSet<ComponentePersona> ComponentesPersona => Set<ComponentePersona>();
    public DbSet<ValorPlusPuesto> ValoresPlusPuesto => Set<ValorPlusPuesto>();
    public DbSet<NovedadPlanilla> Novedades => Set<NovedadPlanilla>();
    public DbSet<EscalaSalarial> EscalasSalariales => Set<EscalaSalarial>();
    public DbSet<EscalaSalarialLinea> LineasEscalaSalarial => Set<EscalaSalarialLinea>();
    public DbSet<RebajoPersona> RebajosPersona => Set<RebajoPersona>();
    public DbSet<LoteRebajos> LotesRebajos => Set<LoteRebajos>();
    public DbSet<LoteRebajosError> ErroresLoteRebajos => Set<LoteRebajosError>();
    public DbSet<Corrida> Corridas => Set<Corrida>();
    public DbSet<ResultadoPersona> ResultadosPersona => Set<ResultadoPersona>();
    public DbSet<ResultadoLinea> ResultadosLinea => Set<ResultadoLinea>();
    public DbSet<ResultadoAlerta> ResultadosAlerta => Set<ResultadoAlerta>();
    public DbSet<SalarioReconocido> SalariosReconocidos => Set<SalarioReconocido>();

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

        // Por institucion: CHECK/EXCLUDE, triggers, FK a public.institucion, RLS aislamiento_institucion y GRANT van por
        // SQL en la migracion Inc28ConfiguracionPlanilla. Llave compuesta (id, institucion_id) para referencias futuras.
        mb.Entity<ParametroInstitucion>(e =>
        {
            e.ToTable("parametro_institucion");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(60).IsRequired();
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.ValorJson).HasColumnName("valor").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde").IsRequired();
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.Property(x => x.Norma).HasColumnName("norma").HasMaxLength(500).IsRequired();
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.PropuestoPor).HasColumnName("propuesto_por").IsRequired();
            e.Property(x => x.PropuestoEn).HasColumnName("propuesto_en").IsRequired();
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
            // Una sola propuesta viva por institucion, codigo y fecha de inicio.
            e.HasIndex(x => new { x.InstitucionId, x.Codigo, x.VigenteDesde })
                .HasDatabaseName("ux_parametro_institucion_codigo_desde_vivo")
                .IsUnique()
                .HasFilter("estado <> 'Rechazado'");
        });

        mb.Entity<ConfiguracionPlanilla>(e =>
        {
            e.ToTable("configuracion_planilla");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.TipoInstitucion).HasColumnName("tipo_institucion").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.AguinaldoMesInicio).HasColumnName("aguinaldo_mes_inicio");
            e.Property(x => x.AguinaldoValidado).HasColumnName("aguinaldo_validado").IsRequired();
            e.Property(x => x.FrecuenciaPago).HasColumnName("frecuencia_pago").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RedondeoDecimales).HasColumnName("redondeo_decimales");
            e.Property(x => x.AdelantoQuincenal).HasColumnName("adelanto_quincenal").HasDefaultValue(false).IsRequired();
            e.Property(x => x.ResponsableCreditosId).HasColumnName("responsable_creditos_id");
            e.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por").IsRequired();
            e.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en").IsRequired();
            e.HasIndex(x => x.InstitucionId).HasDatabaseName("ux_configuracion_planilla_institucion").IsUnique();
        });

        // Conceptos: CHECK/EXCLUDE, triggers, FK a public.institucion, RLS aislamiento_institucion y GRANT van por SQL en
        // la migracion Inc28Conceptos. La version cuelga del concepto por FK COMPUESTA (concepto_id, institucion_id):
        // una version nunca puede apuntar a un concepto de otra institucion.
        mb.Entity<Concepto>(e =>
        {
            e.ToTable("concepto");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(60).IsRequired();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200).IsRequired();
            e.Property(x => x.Naturaleza).HasColumnName("naturaleza").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(30).IsRequired()
                .HasDefaultValueSql("'General'").ValueGeneratedNever();
            e.Property(x => x.ClaseRebajo).HasColumnName("clase_rebajo").HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.CreadoPor).HasColumnName("creado_por").IsRequired();
            e.Property(x => x.CreadoEn).HasColumnName("creado_en").IsRequired();
            // Un solo concepto por institucion para cada origen reservado (carrera, salario base, salario global).
            e.HasIndex(x => new { x.InstitucionId, x.Origen }).HasDatabaseName("ux_concepto_origen_reservado").IsUnique()
                .HasFilter("origen <> 'General'");
            // Unico por institucion; el mismo codigo puede existir en otra institucion.
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).HasDatabaseName("ux_concepto_institucion_codigo").IsUnique();
            e.HasMany(x => x.Versiones).WithOne()
                .HasForeignKey(v => new { v.ConceptoId, v.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .HasConstraintName("fk_concepto_version_concepto")
                .OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ConceptoVersion>(e =>
        {
            e.ToTable("concepto_version");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.ConceptoId).HasColumnName("concepto_id").IsRequired();
            e.Property(x => x.Version).HasColumnName("version").IsRequired();
            e.Property(x => x.Cotiza).HasColumnName("cotiza").IsRequired();
            e.Property(x => x.GravaRenta).HasColumnName("grava_renta").IsRequired();
            e.Property(x => x.SumaAguinaldo).HasColumnName("suma_aguinaldo").IsRequired();
            e.Property(x => x.SumaSalarioEscolar).HasColumnName("suma_salario_escolar").IsRequired();
            e.Property(x => x.PermiteSalarioGlobal).HasColumnName("permite_salario_global").IsRequired();
            e.Property(x => x.TipoCalculo).HasColumnName("tipo_calculo").HasConversion<string>().HasMaxLength(30).IsRequired();
            e.Property(x => x.ParametroCodigo).HasColumnName("parametro_codigo").HasMaxLength(60);
            e.Property(x => x.Orden).HasColumnName("orden").IsRequired();
            e.Property(x => x.Norma).HasColumnName("norma").HasMaxLength(500).IsRequired();
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde").IsRequired();
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            // NOT NULL: proteger_aprobado() compara OLD.estado <> 'Aprobado'.
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.PropuestoPor).HasColumnName("propuesto_por").IsRequired();
            e.Property(x => x.PropuestoEn).HasColumnName("propuesto_en").IsRequired();
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
            e.HasIndex(x => new { x.InstitucionId, x.ConceptoId, x.Version })
                .HasDatabaseName("ux_concepto_version_numero").IsUnique();
            // Una sola version propuesta a la vez por concepto.
            e.HasIndex(x => new { x.InstitucionId, x.ConceptoId })
                .HasDatabaseName("ux_concepto_version_una_propuesta")
                .IsUnique()
                .HasFilter("estado = 'Propuesto'");
        });

        // Pluses salariales: CHECK, trigger de identidad, FK a public.institucion, RLS aislamiento_institucion y GRANT van por
        // SQL en la migracion Inc29Pluses. La columna cuelga del plus por FK COMPUESTA (plus_id, institucion_id) con cascada:
        // la estructura se reemplaza completa y nunca puede apuntar a un plus de otra institucion.
        mb.Entity<PlusSalarial>(e =>
        {
            e.ToTable("plus_salarial");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(60).IsRequired();
            e.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(200).IsRequired();
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Activo).HasColumnName("activo").IsRequired();
            // La llave foranea hacia concepto (institucion + admite_plus) va por SQL en la migracion Inc31PlusConcepto.
            e.Property(x => x.ConceptoId).HasColumnName("concepto_id");
            e.HasIndex(x => new { x.ConceptoId, x.InstitucionId }).HasDatabaseName("ix_plus_salarial_concepto");
            e.Property(x => x.CreadoPor).HasColumnName("creado_por").IsRequired();
            e.Property(x => x.CreadoEn).HasColumnName("creado_en").IsRequired();
            e.HasIndex(x => new { x.InstitucionId, x.Codigo }).HasDatabaseName("ux_plus_salarial_institucion_codigo").IsUnique();
            e.HasMany(x => x.Columnas).WithOne()
                .HasForeignKey(c => new { c.PlusId, c.InstitucionId })
                .HasPrincipalKey(x => new { x.Id, x.InstitucionId })
                .HasConstraintName("fk_columna_estructura_plus_plus")
                .OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<ColumnaEstructuraPlus>(e =>
        {
            e.ToTable("columna_estructura_plus");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.PlusId).HasColumnName("plus_id").IsRequired();
            e.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(100).IsRequired();
            e.Property(x => x.TipoDato).HasColumnName("tipo_dato").HasConversion<string>().HasMaxLength(40).IsRequired();
            e.Property(x => x.Orden).HasColumnName("orden").IsRequired();
            e.Property(x => x.RetiradaEn).HasColumnName("retirada_en");
            e.HasIndex(x => new { x.InstitucionId, x.PlusId, x.Orden }).HasDatabaseName("ux_columna_estructura_plus_orden").IsUnique().HasFilter("retirada_en IS NULL");
        });

        // Resolucion legal del puesto (Inc30PlusPuesto): CHECK, FK a public.plaza (id, institucion_id) y a public.institucion,
        // RLS aislamiento_institucion y GRANT van por SQL en la migracion. El plus cuelga por FK COMPUESTA (plus_id, institucion_id).
        mb.Entity<PlusPuesto>(e =>
        {
            e.ToTable("plus_puesto");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.PlazaId).HasColumnName("plaza_id").IsRequired();
            e.Property(x => x.PlusId).HasColumnName("plus_id").IsRequired();
            e.Property(x => x.AsignadoEn).HasColumnName("asignado_en").IsRequired();
            e.Property(x => x.AsignadoPor).HasColumnName("asignado_por");
            e.Property(x => x.ObservacionAsignacion).HasColumnName("observacion_asignacion").HasMaxLength(1000).IsRequired();
            e.Property(x => x.RetiradoEn).HasColumnName("retirado_en");
            e.Property(x => x.RetiradoPor).HasColumnName("retirado_por");
            e.Property(x => x.ObservacionRetiro).HasColumnName("observacion_retiro").HasMaxLength(1000);
            // Un plus vigente a lo sumo una vez por puesto: la BD es la ultima guarda contra duplicados concurrentes.
            e.HasIndex(x => new { x.InstitucionId, x.PlazaId, x.PlusId }).HasDatabaseName("ux_plus_puesto_vigente")
                .IsUnique().HasFilter("retirado_en IS NULL");
            e.HasIndex(x => new { x.InstitucionId, x.PlazaId }).HasDatabaseName("ix_plus_puesto_plaza");
            e.HasOne<PlusSalarial>().WithMany()
                .HasForeignKey(x => new { x.PlusId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .HasConstraintName("fk_plus_puesto_plus")
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Valores de plus por puesto (Inc 34): CHECK, EXCLUDE de vigencia, trigger de inmutabilidad, FK a institucion, RLS y GRANT van por SQL
        // en la migracion Inc34ValorPlusPuesto. Cuelga de la asignacion y de la columna por FK compuesta con institucion_id.
        mb.Entity<ValorPlusPuesto>(e =>
        {
            e.ToTable("valor_plus_puesto");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.PlusPuestoId).HasColumnName("plus_puesto_id").IsRequired();
            e.Property(x => x.ColumnaId).HasColumnName("columna_id").IsRequired();
            e.Property(x => x.Modo).HasColumnName("modo").HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.ValorNumero).HasColumnName("valor_numero").HasColumnType("numeric(18,4)");
            e.Property(x => x.ValorTexto).HasColumnName("valor_texto").HasMaxLength(200);
            e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde").IsRequired();
            e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por").IsRequired();
            e.Property(x => x.RegistradoEn).HasColumnName("registrado_en").IsRequired();
            e.Property(x => x.CerradoPor).HasColumnName("cerrado_por");
            e.Property(x => x.CerradoEn).HasColumnName("cerrado_en");
            e.HasIndex(x => new { x.InstitucionId, x.PlusPuestoId }).HasDatabaseName("ix_valor_plus_puesto_asignacion");
            e.HasOne<PlusPuesto>().WithMany()
                .HasForeignKey(x => new { x.PlusPuestoId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .HasConstraintName("fk_valor_plus_puesto_asignacion")
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ColumnaEstructuraPlus>().WithMany()
                .HasForeignKey(x => new { x.ColumnaId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .HasConstraintName("fk_valor_plus_puesto_columna")
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Insumos por persona (Inc 33): CHECK/EXCLUDE, triggers, FK a public, RLS y GRANT van por SQL en Inc33BasePago.
        mb.Entity<PeriodoPago>(e =>
        {
            e.ToTable("periodo_pago");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.Anio).HasColumnName("anio").IsRequired();
            e.Property(x => x.Numero).HasColumnName("numero").IsRequired();
            e.Property(x => x.Frecuencia).HasColumnName("frecuencia").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Desde).HasColumnName("desde").IsRequired();
            e.Property(x => x.Hasta).HasColumnName("hasta").IsRequired();
            e.Property(x => x.CorteNovedades).HasColumnName("corte_novedades").IsRequired();
            e.Property(x => x.FechaPago).HasColumnName("fecha_pago").IsRequired();
            e.Property(x => x.FechaAdelanto).HasColumnName("fecha_adelanto");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.CreadoPor).HasColumnName("creado_por").IsRequired();
            e.Property(x => x.CreadoEn).HasColumnName("creado_en").IsRequired();
            e.HasIndex(x => new { x.InstitucionId, x.Anio, x.Numero }).HasDatabaseName("ux_periodo_pago_numero").IsUnique();
        });

        mb.Entity<PerfilPago>(e =>
        {
            Insumo(e, "perfil_pago");
            e.Property(x => x.Esquema).HasColumnName("esquema").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.AnuladoEn).HasColumnName("anulado_en");
            e.Property(x => x.AnuladoPor).HasColumnName("anulado_por");
            e.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(300);
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId }).HasDatabaseName("ux_perfil_pago_una_propuesta").IsUnique().HasFilter("estado = 'Propuesto'");
        });

        mb.Entity<CuentaPago>(e =>
        {
            Insumo(e, "cuenta_pago");
            e.Property(x => x.IbanCifrado).HasColumnName("iban_cifrado").HasMaxLength(1000).IsRequired();
            e.Property(x => x.Ultimos4).HasColumnName("ultimos4").HasMaxLength(4).IsRequired();
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId }).HasDatabaseName("ux_cuenta_pago_una_propuesta").IsUnique().HasFilter("estado = 'Propuesto'");
        });

        mb.Entity<CreditoFiscal>(e =>
        {
            Insumo(e, "credito_fiscal");
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.DependienteIdentificacion).HasColumnName("dependiente_identificacion").HasMaxLength(60).IsRequired();
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.DependienteIdentificacion }).HasDatabaseName("ux_credito_fiscal_una_propuesta").IsUnique().HasFilter("estado = 'Propuesto'");
            e.HasIndex(x => new { x.InstitucionId, x.DependienteIdentificacion }).HasDatabaseName("ix_credito_fiscal_dependiente");
        });

        // Pluses reconocidos (Inc 33.2): FK compuesta al plus, CHECK, EXCLUDE, triggers, RLS y GRANT por SQL en Inc332ComponentePersona.
        mb.Entity<ComponentePersona>(e =>
        {
            Insumo(e, "componente_persona");
            e.Property(x => x.PlusId).HasColumnName("plus_id").IsRequired();
            e.Property(x => x.Cantidad).HasColumnName("cantidad").HasColumnType("numeric(9,2)").IsRequired();
            e.Property(x => x.Monto).HasColumnName("monto").HasColumnType("numeric(18,2)");
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.PlusId }).HasDatabaseName("ux_componente_persona_una_propuesta").IsUnique().HasFilter("estado = 'Propuesto'");
            e.HasIndex(x => new { x.PlusId, x.InstitucionId }).HasDatabaseName("ix_componente_persona_plus");
        });

        // Novedades (Inc 33.2, R13 y R6): FK compuestas a public.persona y a concepto (con admite_plus, columna generada que EF no
        // modela), CHECK, trigger proteger_novedad, RLS y GRANT (sin DELETE) van por SQL en la migracion Inc332Novedad.
        mb.Entity<NovedadPlanilla>(e =>
        {
            e.ToTable("novedad_planilla");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.PersonaId).HasColumnName("persona_id").IsRequired();
            e.Property(x => x.Origen).HasColumnName("origen").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.OrigenId).HasColumnName("origen_id").HasMaxLength(40).IsRequired();
            e.Property(x => x.Version).HasColumnName("version").IsRequired();
            e.Property(x => x.Huella).HasColumnName("huella").HasMaxLength(64).IsRequired();
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.FechaRige).HasColumnName("fecha_rige").IsRequired();
            e.Property(x => x.DetalleJson).HasColumnName("detalle").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.ConceptoId).HasColumnName("concepto_id");
            e.Property(x => x.Monto).HasColumnName("monto").HasColumnType("numeric(18,2)");
            e.Property(x => x.Cantidad).HasColumnName("cantidad").HasColumnType("numeric(9,2)");
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Mensaje).HasColumnName("mensaje").HasMaxLength(500);
            e.Property(x => x.RegistradoPor).HasColumnName("registrado_por");
            e.Property(x => x.RegistradoEn).HasColumnName("registrado_en").IsRequired();
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
            e.Property(x => x.AnuladaEn).HasColumnName("anulada_en");
            e.Property(x => x.AnuladaPor).HasColumnName("anulada_por");
            e.HasIndex(x => new { x.InstitucionId, x.Origen, x.OrigenId, x.Version }).HasDatabaseName("ux_novedad_planilla_origen_version").IsUnique();
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.FechaRige }).HasDatabaseName("ix_novedad_planilla_persona_fecha");
            e.HasIndex(x => new { x.ConceptoId, x.InstitucionId }).HasDatabaseName("ix_novedad_planilla_concepto");
        });

        // Inc 32: escala salarial versionada. FK (a institucion, categoria, usuario y escala base), CHECK, triggers de inmutabilidad,
        // RLS y GRANT sin DELETE van por SQL en la migracion Inc32EscalaSalarial.
        mb.Entity<EscalaSalarial>(e =>
        {
            e.ToTable("escala_salarial");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.Numero).HasColumnName("numero").IsRequired();
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.FechaAplicacion).HasColumnName("fecha_aplicacion");
            e.Property(x => x.AplicaSalarioGlobal).HasColumnName("aplica_salario_global").IsRequired();
            e.Property(x => x.TipoAumentoProfesional).HasColumnName("tipo_aumento_profesional").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ValorAumentoProfesional).HasColumnName("valor_aumento_profesional").HasColumnType("numeric(14,2)");
            e.Property(x => x.TipoAumentoNoProfesional).HasColumnName("tipo_aumento_no_profesional").HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ValorAumentoNoProfesional).HasColumnName("valor_aumento_no_profesional").HasColumnType("numeric(14,2)");
            e.Property(x => x.EscalaBaseId).HasColumnName("escala_base_id");
            e.Property(x => x.Resolucion).HasColumnName("resolucion").HasMaxLength(500);
            e.Property(x => x.Observacion).HasColumnName("observacion").HasMaxLength(1000);
            e.Property(x => x.CreadaPor).HasColumnName("creada_por").IsRequired();
            e.Property(x => x.CreadaEn).HasColumnName("creada_en").IsRequired();
            e.Property(x => x.EnviadaPor).HasColumnName("enviada_por");
            e.Property(x => x.EnviadaEn).HasColumnName("enviada_en");
            e.Property(x => x.ResueltaPor).HasColumnName("resuelta_por");
            e.Property(x => x.ResueltaEn).HasColumnName("resuelta_en");
            e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasMaxLength(500);
            e.Property(x => x.AnuladaPor).HasColumnName("anulada_por");
            e.Property(x => x.AnuladaEn).HasColumnName("anulada_en");
            e.HasIndex(x => new { x.InstitucionId, x.Numero }).HasDatabaseName("ux_escala_salarial_numero").IsUnique();
            e.HasIndex(x => x.InstitucionId).HasDatabaseName("ux_escala_salarial_abierta").IsUnique()
                .HasFilter("estado IN ('Borrador','PorAprobar')");
            e.HasIndex(x => new { x.InstitucionId, x.FechaAplicacion }).HasDatabaseName("ux_escala_salarial_aprobada_fecha").IsUnique()
                .HasFilter("estado = 'Aprobada'");
        });

        mb.Entity<EscalaSalarialLinea>(e =>
        {
            e.ToTable("escala_salarial_linea");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.EscalaId).HasColumnName("escala_id").IsRequired();
            e.Property(x => x.CategoriaSalarialId).HasColumnName("categoria_salarial_id").IsRequired();
            e.Property(x => x.Profesional).HasColumnName("profesional").IsRequired();
            e.Property(x => x.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.MontoBaseAnterior).HasColumnName("monto_base_anterior").HasColumnType("numeric(14,2)");
            e.Property(x => x.MontoGlobalAnterior).HasColumnName("monto_global_anterior").HasColumnType("numeric(14,2)");
            e.Property(x => x.MontoBase).HasColumnName("monto_base").HasColumnType("numeric(14,2)");
            e.Property(x => x.MontoGlobal).HasColumnName("monto_global").HasColumnType("numeric(14,2)");
            e.Property(x => x.AjustadaAMano).HasColumnName("ajustada_a_mano").IsRequired();
            e.Property(x => x.RetiradaEn).HasColumnName("retirada_en");
            e.HasIndex(x => new { x.EscalaId, x.CategoriaSalarialId }).HasDatabaseName("ux_escala_salarial_linea_categoria").IsUnique();
            e.HasIndex(x => new { x.CategoriaSalarialId, x.InstitucionId }).HasDatabaseName("ix_escala_salarial_linea_categoria");
        });

        // Inc 35: rebajas de la persona, lotes de carga, corridas y resultados. FK (a institucion, persona, concepto, periodo, usuario y
        // entre si), CHECK, triggers, RLS y GRANT sin DELETE van por SQL en la migracion Inc35Motor.
        mb.Entity<RebajoPersona>(e =>
        {
            Insumo(e, "rebajo_persona");
            e.Property(x => x.ConceptoId).HasColumnName("concepto_id").IsRequired();
            e.Property(x => x.Forma).HasColumnName("forma").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Monto).HasColumnName("monto").HasColumnType("numeric(18,2)");
            e.Property(x => x.Tasa).HasColumnName("tasa").HasColumnType("numeric(9,6)");
            e.Property(x => x.SaldoInicial).HasColumnName("saldo_inicial").HasColumnType("numeric(18,2)");
            e.Property(x => x.BeneficiarioNombre).HasColumnName("beneficiario_nombre").HasMaxLength(200).IsRequired();
            e.Property(x => x.BeneficiarioIdentificacion).HasColumnName("beneficiario_identificacion").HasMaxLength(60).IsRequired();
            e.Property(x => x.Referencia).HasColumnName("referencia").HasMaxLength(100);
            e.Property(x => x.RecibidoEn).HasColumnName("recibido_en").IsRequired();
            e.Property(x => x.LoteId).HasColumnName("lote_id");
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.ConceptoId }).HasDatabaseName("ix_rebajo_persona_persona_concepto");
            e.HasIndex(x => new { x.ConceptoId, x.InstitucionId }).HasDatabaseName("ix_rebajo_persona_concepto");
            e.HasIndex(x => new { x.LoteId, x.InstitucionId }).HasDatabaseName("ix_rebajo_persona_lote");
        });

        mb.Entity<LoteRebajos>(e =>
        {
            e.ToTable("lote_rebajos");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.NombreArchivo).HasColumnName("nombre_archivo").HasMaxLength(260).IsRequired();
            e.Property(x => x.Huella).HasColumnName("huella").HasColumnType("character(64)").IsRequired();
            e.Property(x => x.FilasLeidas).HasColumnName("filas_leidas").IsRequired();
            e.Property(x => x.FilasValidas).HasColumnName("filas_validas").IsRequired();
            e.Property(x => x.FilasError).HasColumnName("filas_error").IsRequired();
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.CargadoPor).HasColumnName("cargado_por").IsRequired();
            e.Property(x => x.CargadoEn).HasColumnName("cargado_en").IsRequired();
            e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
            e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
            e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasMaxLength(500);
            e.HasIndex(x => new { x.InstitucionId, x.Huella }).HasDatabaseName("ux_lote_rebajos_huella").IsUnique().HasFilter("estado <> 'Rechazado'");
        });

        mb.Entity<LoteRebajosError>(e =>
        {
            e.ToTable("lote_rebajos_error");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.LoteId).HasColumnName("lote_id").IsRequired();
            e.Property(x => x.Fila).HasColumnName("fila").IsRequired();
            e.Property(x => x.Columna).HasColumnName("columna").HasMaxLength(60).IsRequired();
            e.Property(x => x.Mensaje).HasColumnName("mensaje").HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.LoteId, x.InstitucionId }).HasDatabaseName("ix_lote_rebajos_error_lote");
        });

        mb.Entity<Corrida>(e =>
        {
            e.ToTable("corrida");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.PeriodoId).HasColumnName("periodo_id").IsRequired();
            e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Total).HasColumnName("total").IsRequired();
            e.Property(x => x.Listas).HasColumnName("listas").IsRequired();
            e.Property(x => x.VersionMotor).HasColumnName("version_motor").HasMaxLength(40).IsRequired();
            e.Property(x => x.SolicitadaPor).HasColumnName("solicitada_por").IsRequired();
            e.Property(x => x.SolicitadaEn).HasColumnName("solicitada_en").IsRequired();
            e.Property(x => x.IniciadaEn).HasColumnName("iniciada_en");
            e.Property(x => x.TerminadaEn).HasColumnName("terminada_en");
            e.Property(x => x.AnuladaPor).HasColumnName("anulada_por");
            e.Property(x => x.AnuladaEn).HasColumnName("anulada_en");
            e.Property(x => x.Intentos).HasColumnName("intentos").IsRequired();
            e.Property(x => x.ProximoIntentoEn).HasColumnName("proximo_intento_en");
            e.Property(x => x.CodigoError).HasColumnName("codigo_error").HasMaxLength(60);
            // Una sola corrida en curso por periodo y una sola terminada: el recalculo convive con la terminada hasta que termina, y en
            // esa misma transaccion la anterior pasa a Sustituida (Task 7).
            e.HasIndex(x => new { x.InstitucionId, x.PeriodoId }, "ux_corrida_en_curso_periodo").IsUnique()
                .HasFilter("estado IN ('Pendiente','EnProceso')");
            e.HasIndex(x => new { x.InstitucionId, x.PeriodoId }, "ux_corrida_terminada_periodo").IsUnique()
                .HasFilter("estado = 'Terminada'");
            e.HasIndex(x => new { x.PeriodoId, x.InstitucionId }).HasDatabaseName("ix_corrida_periodo");
        });

        mb.Entity<ResultadoPersona>(e =>
        {
            e.ToTable("resultado_persona");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.CorridaId).HasColumnName("corrida_id").IsRequired();
            e.Property(x => x.PersonaId).HasColumnName("persona_id").IsRequired();
            e.Property(x => x.NombramientoIds).HasColumnName("nombramiento_ids").HasColumnType("text").IsRequired();
            e.Property(x => x.InsumosJson).HasColumnName("insumos").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Huella).HasColumnName("huella").HasMaxLength(64).IsRequired();
            e.Property(x => x.Bruto).HasColumnName("bruto").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.CargasPersona).HasColumnName("cargas_persona").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.Renta).HasColumnName("renta").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.OtrasRebajas).HasColumnName("otras_rebajas").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.Neto).HasColumnName("neto").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.CargasPatronales).HasColumnName("cargas_patronales").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.ConError).HasColumnName("con_error").IsRequired();
            e.Property(x => x.CodigoError).HasColumnName("codigo_error").HasMaxLength(60);
            e.Property(x => x.RequiereRevision).HasColumnName("requiere_revision").IsRequired();
            e.HasIndex(x => new { x.CorridaId, x.PersonaId }).HasDatabaseName("ux_resultado_persona_corrida_persona").IsUnique();
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId }).HasDatabaseName("ix_resultado_persona_persona");
        });

        mb.Entity<ResultadoLinea>(e =>
        {
            e.ToTable("resultado_linea");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.ResultadoId).HasColumnName("resultado_id").IsRequired();
            e.Property(x => x.Orden).HasColumnName("orden").IsRequired();
            e.Property(x => x.Clase).HasColumnName("clase").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(100).IsRequired();
            e.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(300).IsRequired();
            e.Property(x => x.Base).HasColumnName("base").HasColumnType("numeric(18,2)");
            e.Property(x => x.Cantidad).HasColumnName("cantidad").HasColumnType("numeric(18,6)");
            e.Property(x => x.Tasa).HasColumnName("tasa").HasColumnType("numeric(9,6)");
            e.Property(x => x.Monto).HasColumnName("monto").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.MontoSolicitado).HasColumnName("monto_solicitado").HasColumnType("numeric(18,2)");
            e.Property(x => x.Explicacion).HasColumnName("explicacion").HasColumnType("text").IsRequired();
            e.Property(x => x.Cotiza).HasColumnName("cotiza").IsRequired();
            e.Property(x => x.GravaRenta).HasColumnName("grava_renta").IsRequired();
            e.Property(x => x.SumaAguinaldo).HasColumnName("suma_aguinaldo").IsRequired();
            e.Property(x => x.SumaSalarioEscolar).HasColumnName("suma_salario_escolar").IsRequired();
            e.HasIndex(x => new { x.ResultadoId, x.InstitucionId, x.Orden }).HasDatabaseName("ix_resultado_linea_resultado");
        });

        mb.Entity<ResultadoAlerta>(e =>
        {
            e.ToTable("resultado_alerta");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.ResultadoId).HasColumnName("resultado_id").IsRequired();
            e.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(60).IsRequired();
            e.Property(x => x.Mensaje).HasColumnName("mensaje").HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.ResultadoId, x.InstitucionId }).HasDatabaseName("ix_resultado_alerta_resultado");
        });

        // Salario reconocido (Inc 38): FK compuestas a public (institucion, accion, persona, categoria) y a la escala, CHECK de
        // coherencia, trigger proteger_salario_reconocido, RLS y GRANT (sin DELETE) van por SQL en Inc38SalarioReconocido.
        // nombramiento_id es solo referencia (sin FK).
        mb.Entity<SalarioReconocido>(e =>
        {
            e.ToTable("salario_reconocido");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
            e.Property(x => x.AccionId).HasColumnName("accion_id").IsRequired();
            e.Property(x => x.PersonaId).HasColumnName("persona_id").IsRequired();
            e.Property(x => x.CategoriaSalarialId).HasColumnName("categoria_salarial_id").IsRequired();
            e.Property(x => x.NombramientoId).HasColumnName("nombramiento_id").IsRequired();
            e.Property(x => x.NombramientoAplicadoId).HasColumnName("nombramiento_aplicado_id");
            e.Property(x => x.EscalaId).HasColumnName("escala_id").IsRequired();
            e.Property(x => x.Resultado).HasColumnName("resultado").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.EsquemaAnterior).HasColumnName("esquema_anterior").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.EsquemaNuevo).HasColumnName("esquema_nuevo").HasConversion<string>().HasMaxLength(20).IsRequired();
            e.Property(x => x.MontoAnterior).HasColumnName("monto_anterior").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.MontoNuevo).HasColumnName("monto_nuevo").HasColumnType("numeric(18,2)").IsRequired();
            e.Property(x => x.CompuestoAnterior).HasColumnName("compuesto_anterior").HasColumnType("numeric(18,2)");
            e.Property(x => x.CompuestoProyectado).HasColumnName("compuesto_proyectado").HasColumnType("numeric(18,2)");
            e.Property(x => x.MontoGlobalCategoria).HasColumnName("monto_global_categoria").HasColumnType("numeric(18,2)");
            e.Property(x => x.RigeDesde).HasColumnName("rige_desde").IsRequired();
            e.Property(x => x.GeneradoPor).HasColumnName("generado_por").IsRequired();
            e.Property(x => x.GeneradoEn).HasColumnName("generado_en").IsRequired();
            e.Property(x => x.AplicadoEn).HasColumnName("aplicado_en");
            e.Property(x => x.AplicadoPor).HasColumnName("aplicado_por");
            e.Property(x => x.AnuladoEn).HasColumnName("anulado_en");
            e.Property(x => x.PerfilAnteriorId).HasColumnName("perfil_anterior_id");
            e.Property(x => x.PerfilGlobalId).HasColumnName("perfil_global_id");
            e.Property(x => x.ComponentesCerrados).HasColumnName("componentes_cerrados").HasColumnType("bigint[]");
            e.Property(x => x.RestituidoDesde).HasColumnName("restituido_desde");
            e.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(300);
            e.HasIndex(x => x.AccionId).HasDatabaseName("ux_salario_reconocido_accion").IsUnique();
            e.HasIndex(x => new { x.InstitucionId, x.EscalaId, x.PersonaId, x.CategoriaSalarialId })
                .HasDatabaseName("ux_salario_reconocido_escala_persona").IsUnique().HasFilter("anulado_en IS NULL");
            e.HasIndex(x => new { x.InstitucionId, x.PersonaId, x.CategoriaSalarialId, x.RigeDesde })
                .HasDatabaseName("ix_salario_reconocido_persona");
            e.HasOne<EscalaSalarial>().WithMany()
                .HasForeignKey(x => new { x.EscalaId, x.InstitucionId })
                .HasPrincipalKey(p => new { p.Id, p.InstitucionId })
                .HasConstraintName("fk_salario_reconocido_escala")
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>Columnas comunes de los insumos con ciclo Propuesto, Aprobado o Rechazado.</summary>
    private static void Insumo<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e, string tabla) where T : InsumoPropuesto
    {
        e.ToTable(tabla);
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.Id, x.InstitucionId });
        e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        e.Property(x => x.InstitucionId).HasColumnName("institucion_id").IsRequired();
        e.Property(x => x.PersonaId).HasColumnName("persona_id").IsRequired();
        e.Property(x => x.Respaldo).HasColumnName("respaldo").HasMaxLength(300).IsRequired();
        e.Property(x => x.VigenteDesde).HasColumnName("vigente_desde").IsRequired();
        e.Property(x => x.VigenteHasta).HasColumnName("vigente_hasta");
        e.Property(x => x.Estado).HasColumnName("estado").HasConversion<string>().HasMaxLength(20).IsRequired();
        e.Property(x => x.PropuestoPor).HasColumnName("propuesto_por").IsRequired();
        e.Property(x => x.PropuestoEn).HasColumnName("propuesto_en").IsRequired();
        e.Property(x => x.ResueltoPor).HasColumnName("resuelto_por");
        e.Property(x => x.ResueltoEn).HasColumnName("resuelto_en");
        e.Property(x => x.MotivoRechazo).HasColumnName("motivo_rechazo").HasMaxLength(500);
    }
}
