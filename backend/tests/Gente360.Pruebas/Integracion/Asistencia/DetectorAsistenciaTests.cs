using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Permisos;
using Gente360.Infraestructura.Asistencia;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>
/// Detector de excepciones del dia en curso (GeneradorAsistencia), ejercido con el rol de la app (RLS real).
/// Jornada estandar: 7:30-16:00 lun-vie, tolerancia 10/10. "Hoy" = lunes 2027-03-01.
/// </summary>
public class DetectorAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly TimeSpan CR = TimeSpan.FromHours(-6);
    private static readonly DateOnly Lunes = new(2027, 3, 1);

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private static DateTimeOffset AhoraCR(int h, int m) => new DateTimeOffset(2027, 3, 1, h, m, 0, CR).ToUniversalTime();

    private sealed record Escenario(long Inst, long Persona, long Usuario);

    private async Task<Escenario> Sembrar(string clave)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("det-" + clave);
        long persona;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "det-" + clave,
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;

            var j = new Jornada { InstitucionId = inst, Nombre = "Diurna", Codigo = "DIURNA", ToleranciaEntradaMinutos = 10, ToleranciaSalidaMinutos = 10, Activo = true };
            db.Jornadas.Add(j);
            await db.SaveChangesAsync();
            foreach (var ds in Enum.GetValues<DiaSemana>())
                db.JornadaDias.Add(new JornadaDia
                {
                    InstitucionId = inst, JornadaId = j.Id, DiaSemana = ds, EsLaborable = ds <= DiaSemana.Viernes,
                    HoraEntrada = new TimeOnly(7, 30), HoraSalida = new TimeOnly(16, 0),
                    InicioAlmuerzo = new TimeOnly(12, 0), FinAlmuerzo = new TimeOnly(13, 0),
                });
            db.AsignacionesJornada.Add(new AsignacionJornada { InstitucionId = inst, PersonaId = persona, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1) });
            await db.SaveChangesAsync();
        }
        var usuario = await d.UsuarioPoblacion(inst, $"u@det-{clave}.test", persona);
        return new Escenario(inst, persona, usuario);
    }

    private async Task Marca(long inst, long persona, TimeOnly hora, TipoMarca tipo)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.Marcas.Add(new Marca
        {
            InstitucionId = inst, PersonaId = persona, Fecha = Lunes,
            Momento = new DateTimeOffset(2027, 3, 1, hora.Hour, hora.Minute, 0, CR).ToUniversalTime(),
            Tipo = tipo, Origen = OrigenMarca.Web, CreadoPor = "1",
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> Correr(long inst, DateTimeOffset ahora, DateOnly? relojHoy = null)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var asign = new AsignacionJornadaRepositorio(db);
        var jorn = new JornadaRepositorio(db);
        var calc = new CalculadoraAsistencia(asign, jorn, new MarcaRepositorio(db), new SolicitudAsistenciaRepositorio(db),
            new CoberturasAsistencia(db), new RelojFijo(relojHoy ?? Lunes));
        var gen = new GeneradorAsistencia(asign, jorn, calc, new DiaAsistenciaRepositorio(db),
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db), db);
        return await gen.GenerarEventosAsync(inst, Lunes, ahora);
    }

    private async Task<List<Gente360.Dominio.Notificaciones.Notificacion>> Notis(long inst)
    {
        await using var db = new DatosTenant(pg).Admin();
        return await db.Notificaciones.AsNoTracking().Where(n => n.InstitucionId == inst && n.Tipo.StartsWith("asistencia_")).ToListAsync();
    }

    [Fact]
    public async Task Marca_tardia_hoy_crea_aviso_al_funcionario_y_persiste_el_snapshot()
    {
        var e = await Sembrar("tardia");
        await Marca(e.Inst, e.Persona, new TimeOnly(8, 0), TipoMarca.Entrada);

        var creadas = await Correr(e.Inst, AhoraCR(9, 0));

        Assert.Equal(1, creadas);
        var n = Assert.Single(await Notis(e.Inst));
        Assert.Equal("asistencia_tardia", n.Tipo);
        Assert.Equal(e.Usuario, n.UsuarioId);
        Assert.Equal("diaasistencia", n.EntidadTipo);
        Assert.Equal($"asist:asistencia_tardia:{e.Persona}:2027-03-01:{e.Usuario}", n.ClaveDedup);

        await using var db = new DatosTenant(pg).Admin();
        var snap = await db.DiasAsistencia.AsNoTracking().SingleAsync(x => x.InstitucionId == e.Inst && x.PersonaId == e.Persona && x.Fecha == Lunes);
        Assert.Equal(EstadoDia.Tardia, snap.Estado);
        Assert.Equal(snap.Id.ToString(), n.EntidadId);
    }

    [Fact]
    public async Task Correr_dos_veces_no_duplica()
    {
        var e = await Sembrar("dedup");
        await Marca(e.Inst, e.Persona, new TimeOnly(8, 0), TipoMarca.Entrada);

        await Correr(e.Inst, AhoraCR(9, 0));
        var segunda = await Correr(e.Inst, AhoraCR(9, 5));

        Assert.Equal(0, segunda);
        Assert.Single(await Notis(e.Inst));
    }

    [Fact]
    public async Task Sin_marca_tras_entrada_mas_tolerancia_emite_entrada_faltante_y_antes_no()
    {
        var e = await Sembrar("faltante");

        // 7:40 = justo la entrada (7:30) + tolerancia (10): aun no vence.
        Assert.Equal(0, await Correr(e.Inst, AhoraCR(7, 40)));
        Assert.Empty(await Notis(e.Inst));

        Assert.Equal(1, await Correr(e.Inst, AhoraCR(7, 41)));
        var n = Assert.Single(await Notis(e.Inst));
        Assert.Equal("asistencia_marca_entrada_faltante", n.Tipo);
        Assert.Equal(e.Usuario, n.UsuarioId);
    }

    [Fact]
    public async Task Entrada_sin_salida_pasada_la_hora_de_salida_emite_salida_faltante()
    {
        var e = await Sembrar("salida");
        await Marca(e.Inst, e.Persona, new TimeOnly(7, 30), TipoMarca.Entrada);

        Assert.Equal(0, await Correr(e.Inst, AhoraCR(16, 10)));
        Assert.Equal(1, await Correr(e.Inst, AhoraCR(16, 11)));
        Assert.Equal("asistencia_marca_salida_faltante", Assert.Single(await Notis(e.Inst)).Tipo);
    }

    private async Task PermisoHoras(long inst, long persona, TimeOnly ini, TimeOnly fin)
    {
        await using var db = new DatosTenant(pg).Admin();
        var t = new TipoPermiso { InstitucionId = inst, Nombre = "T", Codigo = "T" + Guid.NewGuid().ToString("N")[..6], ConGoce = true, UnidadMedida = UnidadMedidaPermiso.Horas };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = persona, TipoPermisoId = t.Id, Fecha = Lunes, HoraInicio = ini, HoraFin = fin,
            Cantidad = 1, Estado = EstadoSolicitudPermiso.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task JustificacionAprobada(long inst, long persona, TipoSolicitudAsistencia tipo)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.SolicitudesAsistencia.Add(new Gente360.Dominio.Asistencia.SolicitudAsistencia
        {
            InstitucionId = inst, PersonaId = persona, Fecha = Lunes, Tipo = tipo,
            Estado = EstadoSolicitudAsistencia.Aprobada, SolicitadoPor = "1",
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Permiso_por_horas_al_inicio_corre_la_entrada_esperada_y_no_da_falsa_alerta()
    {
        var e = await Sembrar("permiso");
        await PermisoHoras(e.Inst, e.Persona, new TimeOnly(7, 30), new TimeOnly(10, 0));

        // 7:41 y hasta 10:10 (10:00 + tolerancia) NO se alerta; 10:11 si.
        Assert.Equal(0, await Correr(e.Inst, AhoraCR(7, 41)));
        Assert.Equal(0, await Correr(e.Inst, AhoraCR(10, 10)));
        Assert.Empty(await Notis(e.Inst));
        Assert.Equal(1, await Correr(e.Inst, AhoraCR(10, 11)));
        Assert.Equal("asistencia_marca_entrada_faltante", Assert.Single(await Notis(e.Inst)).Tipo);
    }

    [Fact]
    public async Task Dia_cerrado_sin_marcas_ni_justificacion_emite_ausencia_injustificada()
    {
        var e = await Sembrar("ausencia");
        // Se procesa el lunes cuando "hoy" del reloj ya es martes: el dia esta cerrado.
        var creadas = await Correr(e.Inst, AhoraCR(18, 0), new DateOnly(2027, 3, 2));
        Assert.Equal(1, creadas);
        var n = Assert.Single(await Notis(e.Inst));
        Assert.Equal("asistencia_ausencia_injustificada", n.Tipo);
        Assert.Equal(e.Usuario, n.UsuarioId);
    }

    [Fact]
    public async Task Tardia_con_justificacion_aprobada_no_alerta()
    {
        var e = await Sembrar("tard-just");
        await Marca(e.Inst, e.Persona, new TimeOnly(8, 0), TipoMarca.Entrada);
        await JustificacionAprobada(e.Inst, e.Persona, TipoSolicitudAsistencia.JustificacionTardia);

        Assert.Equal(0, await Correr(e.Inst, AhoraCR(9, 0)));
        Assert.Empty(await Notis(e.Inst));
    }

    [Fact]
    public async Task Salida_temprana_con_justificacion_aprobada_no_alerta()
    {
        var e = await Sembrar("sal-just");
        await Marca(e.Inst, e.Persona, new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Persona, new TimeOnly(14, 0), TipoMarca.Salida);
        await JustificacionAprobada(e.Inst, e.Persona, TipoSolicitudAsistencia.JustificacionSalidaTemprana);

        Assert.Equal(0, await Correr(e.Inst, AhoraCR(15, 0)));
        Assert.Empty(await Notis(e.Inst));
    }

    [Fact]
    public async Task Aislamiento_por_institucion()
    {
        var a = await Sembrar("aisl-a");
        var b = await Sembrar("aisl-b");

        await Correr(a.Inst, AhoraCR(9, 0));

        Assert.Single(await Notis(a.Inst));
        Assert.Empty(await Notis(b.Inst));
        await using var db = new DatosTenant(pg).Admin();
        Assert.False(await db.DiasAsistencia.AnyAsync(x => x.InstitucionId == b.Inst));
    }
}
