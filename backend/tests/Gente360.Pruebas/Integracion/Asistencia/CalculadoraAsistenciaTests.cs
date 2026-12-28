using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Asistencia;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>
/// La calculadora del estado diario, ejercida con el rol de la app (RLS real) sobre Postgres.
/// Jornada estandar: 7:30-16:00 lunes a viernes, tolerancia 10 min de entrada y de salida.
/// </summary>
public class CalculadoraAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly TimeSpan CR = TimeSpan.FromHours(-6);

    // Semana de referencia: 2027-03-01 es lunes; 2027-03-06 sabado.
    private static readonly DateOnly Lunes = new(2027, 3, 1);
    private static readonly DateOnly Martes = new(2027, 3, 2);
    private static readonly DateOnly Sabado = new(2027, 3, 6);

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private sealed record Escenario(long Inst, long Persona, long JornadaId);

    /// <summary>Crea institucion, persona y una jornada 7:30-16:00 lun-vie (tol 10/10) asignada abierta desde 2020.</summary>
    private async Task<Escenario> Sembrar(string clave)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("calc-" + clave);
        long persona;
        long jornadaId;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "calc-" + clave,
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;

            var j = new Jornada
            {
                InstitucionId = inst, Nombre = "Diurna", Codigo = "DIURNA",
                ToleranciaEntradaMinutos = 10, ToleranciaSalidaMinutos = 10, Activo = true,
            };
            db.Jornadas.Add(j);
            await db.SaveChangesAsync();
            jornadaId = j.Id;

            foreach (var ds in Enum.GetValues<DiaSemana>())
                db.JornadaDias.Add(new JornadaDia
                {
                    InstitucionId = inst, JornadaId = jornadaId, DiaSemana = ds, EsLaborable = ds <= DiaSemana.Viernes,
                    HoraEntrada = new TimeOnly(7, 30), HoraSalida = new TimeOnly(16, 0),
                    InicioAlmuerzo = new TimeOnly(12, 0), FinAlmuerzo = new TimeOnly(13, 0),
                });

            db.AsignacionesJornada.Add(new AsignacionJornada
            {
                InstitucionId = inst, PersonaId = persona, JornadaId = jornadaId, VigenciaDesde = new DateOnly(2020, 1, 1),
            });
            await db.SaveChangesAsync();
        }
        return new Escenario(inst, persona, jornadaId);
    }

    /// <summary>Crea la institucion y la persona pero SIN jornada ni asignacion.</summary>
    private async Task<(long Inst, long Persona)> SembrarSinJornada(string clave)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("calc-" + clave);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "calc-" + clave,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (inst, p.Id);
    }

    private async Task Marca(long inst, long persona, DateOnly f, TimeOnly hora, TipoMarca tipo)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.Marcas.Add(new Marca
        {
            InstitucionId = inst, PersonaId = persona, Fecha = f,
            // La columna es timestamptz: se guarda en UTC (offset 0); el instante corresponde a esa hora local de CR.
            Momento = new DateTimeOffset(f.Year, f.Month, f.Day, hora.Hour, hora.Minute, 0, CR).ToUniversalTime(),
            Tipo = tipo, Origen = OrigenMarca.Web, CreadoPor = "1",
        });
        await db.SaveChangesAsync();
    }

    private async Task<long> TipoPermiso(long inst, UnidadMedidaPermiso unidad)
    {
        await using var db = new DatosTenant(pg).Admin();
        var t = new TipoPermiso { InstitucionId = inst, Nombre = "T", Codigo = "T" + Guid.NewGuid().ToString("N")[..6], ConGoce = true, UnidadMedida = unidad };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private async Task PermisoDia(long inst, long persona, DateOnly desde, DateOnly hasta)
    {
        var tipo = await TipoPermiso(inst, UnidadMedidaPermiso.Dias);
        await using var db = new DatosTenant(pg).Admin();
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, FechaDesde = desde, FechaHasta = hasta,
            Cantidad = 1, Estado = EstadoSolicitudPermiso.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task PermisoHoras(long inst, long persona, DateOnly fecha, TimeOnly ini, TimeOnly fin)
    {
        var tipo = await TipoPermiso(inst, UnidadMedidaPermiso.Horas);
        await using var db = new DatosTenant(pg).Admin();
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, Fecha = fecha, HoraInicio = ini, HoraFin = fin,
            Cantidad = 1, Estado = EstadoSolicitudPermiso.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task Vacacion(long inst, long persona, DateOnly desde, DateOnly hasta)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.SolicitudesVacaciones.Add(new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = desde, FechaHasta = hasta, DiasHabiles = 1,
            Estado = EstadoSolicitud.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task Incapacidad(long inst, long persona, DateOnly ini, DateOnly fin)
    {
        await using var db = new DatosTenant(pg).Admin();
        var tipo = new TipoIncapacidad { InstitucionId = inst, Nombre = "T", Codigo = "I" + Guid.NewGuid().ToString("N")[..6], Emisora = EmisoraIncapacidad.CCSS };
        db.TiposIncapacidad.Add(tipo);
        await db.SaveChangesAsync();
        db.Incapacidades.Add(new Incapacidad
        {
            InstitucionId = inst, PersonaId = persona, TipoIncapacidadId = tipo.Id, Boleta = "B-1", FechaInicio = ini, FechaFin = fin,
            Dias = fin.DayNumber - ini.DayNumber + 1, Estado = EstadoIncapacidad.Registrada, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task Feriado(long inst, DateOnly fecha)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.Feriados.Add(new Feriado { InstitucionId = inst, Fecha = fecha, Nombre = "F" });
        await db.SaveChangesAsync();
    }

    private async Task SolicitudAsistencia(long inst, long persona, DateOnly f, TipoSolicitudAsistencia tipo,
        TimeOnly? entrada = null, TimeOnly? salida = null)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.SolicitudesAsistencia.Add(new Gente360.Dominio.Asistencia.SolicitudAsistencia
        {
            InstitucionId = inst, PersonaId = persona, Fecha = f, Tipo = tipo,
            HoraEntradaPropuesta = entrada, HoraSalidaPropuesta = salida,
            Estado = EstadoSolicitudAsistencia.Aprobada, SolicitadoPor = "1",
        });
        await db.SaveChangesAsync();
    }

    private async Task<ResultadoDia> Calcular(long inst, long persona, DateOnly f, DateOnly hoy)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var calc = new CalculadoraAsistencia(
            new AsignacionJornadaRepositorio(db), new JornadaRepositorio(db), new MarcaRepositorio(db),
            new SolicitudAsistenciaRepositorio(db), new CoberturasAsistencia(db), new RelojFijo(hoy));
        var r = await calc.CalcularAsync(inst, persona, f, f);
        return Assert.Single(r);
    }

    [Fact]
    public async Task Dia_sin_asignacion_o_no_laborable_es_NoLaborable()
    {
        // Sin asignacion de jornada: un dia habil cualquiera es NoLaborable.
        var (inst, persona) = await SembrarSinJornada("nolab-sin");
        var sin = await Calcular(inst, persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.NoLaborable, sin.Estado);

        // Con jornada lun-vie: el sabado es NoLaborable.
        var e = await Sembrar("nolab-sab");
        var sab = await Calcular(e.Inst, e.Persona, Sabado, Sabado);
        Assert.Equal(EstadoDia.NoLaborable, sab.Estado);
    }

    [Fact]
    public async Task Feriado_es_Feriado()
    {
        var e = await Sembrar("feriado");
        await Feriado(e.Inst, Lunes);
        // Aun con marcas completas, el feriado gana.
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Feriado, r.Estado);
    }

    [Fact]
    public async Task Entrada_y_salida_dentro_de_tolerancia_es_Completo()
    {
        var e = await Sembrar("completo");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 35), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 55), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Completo, r.Estado);
        Assert.Equal(new TimeOnly(7, 35), r.HoraEntradaEfectiva);
        Assert.Equal(new TimeOnly(15, 55), r.HoraSalidaEfectiva);
        Assert.Null(r.MinutosTarde);
        Assert.Null(r.MinutosSalidaTemprana);
    }

    [Fact]
    public async Task Entrada_pasada_la_tolerancia_es_Tardia()
    {
        var e = await Sembrar("tardia");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Tardia, r.Estado);
        Assert.Equal(30, r.MinutosTarde);
        Assert.Null(r.MinutosSalidaTemprana);
    }

    [Fact]
    public async Task Salida_anticipada_es_SalidaTemprana()
    {
        var e = await Sembrar("temprana");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.SalidaTemprana, r.Estado);
        Assert.Equal(60, r.MinutosSalidaTemprana);
        Assert.Null(r.MinutosTarde);
    }

    [Fact]
    public async Task Entrada_tardia_y_salida_temprana_es_TardiaYSalidaTemprana()
    {
        var e = await Sembrar("ambas");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.TardiaYSalidaTemprana, r.Estado);
        Assert.Equal(30, r.MinutosTarde);
        Assert.Equal(60, r.MinutosSalidaTemprana);
    }

    [Fact]
    public async Task Entrada_sin_salida_en_dia_pasado_es_MarcaIncompleta()
    {
        var e = await Sembrar("incompleta");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        // "hoy" es despues del dia evaluado: el dia ya termino sin salida.
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.MarcaIncompleta, r.Estado);
    }

    [Fact]
    public async Task Entrada_sin_salida_en_el_dia_en_curso_no_es_MarcaIncompleta()
    {
        var e = await Sembrar("encurso");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        // "hoy" == el dia evaluado: el dia sigue en curso, la salida aun puede llegar.
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.NotEqual(EstadoDia.MarcaIncompleta, r.Estado);
    }

    [Fact]
    public async Task Hoy_laborable_sin_marcas_es_EnCurso_y_el_dia_pasado_sigue_siendo_AusenteInjustificado()
    {
        var e = await Sembrar("hoysinmarcas");
        // "hoy" == el dia evaluado: aun puede marcar, no se penaliza.
        Assert.Equal(EstadoDia.EnCurso, (await Calcular(e.Inst, e.Persona, Lunes, Lunes)).Estado);
        // "hoy" es posterior: el dia ya termino sin marcas.
        Assert.Equal(EstadoDia.AusenteInjustificado, (await Calcular(e.Inst, e.Persona, Lunes, Martes)).Estado);
    }

    [Fact]
    public async Task Dia_laborable_futuro_sin_marcas_es_EnCurso_no_AusenteInjustificado()
    {
        var e = await Sembrar("futurosinmarcas");
        // "hoy" es Lunes: Martes (laborable, futuro) sin marcas todavia no es ausencia.
        Assert.Equal(EstadoDia.EnCurso, (await Calcular(e.Inst, e.Persona, Martes, Lunes)).Estado);
        // Un dia pasado laborable sin marcas sigue siendo ausencia injustificada.
        Assert.Equal(EstadoDia.AusenteInjustificado, (await Calcular(e.Inst, e.Persona, Lunes, Martes)).Estado);
    }

    [Fact]
    public async Task Vacacion_aprobada_cubre_el_dia_es_AusenteJustificado()
    {
        var e = await Sembrar("vac");
        await Vacacion(e.Inst, e.Persona, Lunes, Martes);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.AusenteJustificado, r.Estado);
    }

    [Fact]
    public async Task Incapacidad_registrada_cubre_el_dia_es_AusenteJustificado()
    {
        var e = await Sembrar("inc");
        await Incapacidad(e.Inst, e.Persona, Lunes, Martes);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.AusenteJustificado, r.Estado);
    }

    [Fact]
    public async Task Permiso_de_dia_aprobado_cubre_el_dia_es_AusenteJustificado()
    {
        var e = await Sembrar("permdia");
        await PermisoDia(e.Inst, e.Persona, Lunes, Lunes);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.AusenteJustificado, r.Estado);
    }

    [Fact]
    public async Task Permiso_por_horas_al_inicio_corre_la_entrada_esperada()
    {
        var e = await Sembrar("permh-ini");
        // Permiso 7:30-9:30 cubre el inicio -> la entrada esperada se corre a 9:30.
        await PermisoHoras(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), new TimeOnly(9, 30));
        // Entra 9:35 (dentro de la tolerancia de la nueva entrada) y sale normal: Completo.
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(9, 35), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Completo, r.Estado);
        Assert.Null(r.MinutosTarde);
    }

    [Fact]
    public async Task Permiso_por_horas_al_final_adelanta_la_salida_esperada()
    {
        var e = await Sembrar("permh-fin");
        // Permiso 14:00-16:00 cubre el final -> la salida esperada se adelanta a 14:00.
        await PermisoHoras(e.Inst, e.Persona, Lunes, new TimeOnly(14, 0), new TimeOnly(16, 0));
        // Entra normal y sale 13:55 (dentro de la tolerancia de la nueva salida): Completo.
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(13, 55), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Completo, r.Estado);
        Assert.Null(r.MinutosSalidaTemprana);
    }

    [Fact]
    public async Task Sin_marca_ni_cobertura_es_AusenteInjustificado()
    {
        var e = await Sembrar("ausinj");
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.AusenteInjustificado, r.Estado);
    }

    [Fact]
    public async Task Justificacion_aprobada_lo_vuelve_AusenteJustificado()
    {
        var e = await Sembrar("ausjust");
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionAusencia);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.AusenteJustificado, r.Estado);
    }

    [Fact]
    public async Task Tardia_con_JustificacionTardia_aprobada_queda_justificada_sin_cambiar_estado()
    {
        var e = await Sembrar("jt-tardia");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionTardia);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.Tardia, r.Estado);
        Assert.True(r.Justificado);
    }

    [Fact]
    public async Task SalidaTemprana_con_su_justificacion_queda_justificada()
    {
        var e = await Sembrar("jt-temprana");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 0), TipoMarca.Salida);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionSalidaTemprana);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.SalidaTemprana, r.Estado);
        Assert.True(r.Justificado);
    }

    [Fact]
    public async Task Tardia_sin_justificacion_no_queda_justificada()
    {
        var e = await Sembrar("jt-sin");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.False(r.Justificado);
    }

    [Fact]
    public async Task Tardia_con_justificacion_de_salida_temprana_no_queda_justificada()
    {
        var e = await Sembrar("jt-cruzada");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionSalidaTemprana);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.False(r.Justificado);
    }

    [Fact]
    public async Task TardiaYSalidaTemprana_con_solo_una_justificacion_no_queda_justificada()
    {
        var e = await Sembrar("jt-una");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 0), TipoMarca.Salida);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionTardia);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.TardiaYSalidaTemprana, r.Estado);
        Assert.False(r.Justificado);
    }

    [Fact]
    public async Task TardiaYSalidaTemprana_con_ambas_justificaciones_queda_justificada()
    {
        var e = await Sembrar("jt-ambas");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(15, 0), TipoMarca.Salida);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionTardia);
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.JustificacionSalidaTemprana);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.TardiaYSalidaTemprana, r.Estado);
        Assert.True(r.Justificado);
    }

    [Fact]
    public async Task Correccion_de_marca_aprobada_sustituye_las_marcas_en_el_calculo()
    {
        var e = await Sembrar("correccion");
        // Marca real tardia (9:00) y salida normal.
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(9, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        // Correccion aprobada que propone una entrada a tiempo.
        await SolicitudAsistencia(e.Inst, e.Persona, Lunes, TipoSolicitudAsistencia.CorreccionMarca, entrada: new TimeOnly(7, 30));
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(EstadoDia.Completo, r.Estado);
        Assert.Equal(new TimeOnly(7, 30), r.HoraEntradaEfectiva);
    }

    [Fact]
    public async Task Permiso_retroactivo_aprobado_cambia_un_dia_de_injustificado_a_justificado_al_recalcular()
    {
        var e = await Sembrar("retro");
        var antes = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.AusenteInjustificado, antes.Estado);

        // Se aprueba un permiso retroactivo que cubre ese dia.
        await PermisoDia(e.Inst, e.Persona, Lunes, Lunes);

        var despues = await Calcular(e.Inst, e.Persona, Lunes, Martes);
        Assert.Equal(EstadoDia.AusenteJustificado, despues.Estado);
    }

    [Fact]
    public async Task Primera_entrada_y_ultima_salida_cuando_hay_varias_marcas()
    {
        var e = await Sembrar("varias");
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(7, 45), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(12, 0), TipoMarca.Salida);
        await Marca(e.Inst, e.Persona, Lunes, new TimeOnly(16, 0), TipoMarca.Salida);
        var r = await Calcular(e.Inst, e.Persona, Lunes, Lunes);
        Assert.Equal(new TimeOnly(7, 30), r.HoraEntradaEfectiva);
        Assert.Equal(new TimeOnly(16, 0), r.HoraSalidaEfectiva);
        Assert.Equal(EstadoDia.Completo, r.Estado);
    }
}
