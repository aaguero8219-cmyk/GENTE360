using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>
/// Pase DIARIO de asistencia: resumen agrupado a la jefatura (excepciones NO justificadas del equipo del dia recien
/// cerrado) y relleno acotado de dias cerrados sin snapshot. Dia cerrado = lunes 2027-03-01; el pase corre el martes.
/// </summary>
public class ResumenJefaturaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly TimeSpan CR = TimeSpan.FromHours(-6);
    private static readonly DateOnly Lunes = new(2027, 3, 1);
    private static readonly DateOnly Martes = new(2027, 3, 2);
    private static readonly DateTimeOffset AhoraMartes = new DateTimeOffset(2027, 3, 2, 6, 0, 0, CR).ToUniversalTime();

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private sealed record Equipo(long Inst, long Unidad, long JefePersona, long JefeUsuario, List<long> Miembros);

    private async Task<long> Persona(Gente360.Infraestructura.Persistencia.Gente360DbContext db, long inst, string doc, long? unidad)
    {
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = doc,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo, UnidadId = unidad,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Institucion con jefe (sin jornada) y <paramref name="miembros"/> personas con jornada estandar 7:30-16:00.</summary>
    private async Task<Equipo> Sembrar(string clave, int miembros = 3)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-" + clave);
        long jefe, unidadId;
        var ids = new List<long>();
        await using (var db = d.Admin())
        {
            jefe = await Persona(db, inst, $"res-{clave}-jefe", null);
            var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-R", Nombre = "Unidad", JefaturaPersonaId = jefe, Activo = true };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            unidadId = u.Id;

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
            for (var i = 0; i < miembros; i++)
            {
                var pid = await Persona(db, inst, $"res-{clave}-{i}", unidadId);
                ids.Add(pid);
                db.AsignacionesJornada.Add(new AsignacionJornada { InstitucionId = inst, PersonaId = pid, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1) });
            }
            await db.SaveChangesAsync();
        }
        for (var i = 0; i < ids.Count; i++) await d.UsuarioPoblacion(inst, $"m{i}@res-{clave}.test", ids[i]);
        var jefeUsuario = await d.UsuarioPoblacion(inst, $"jefe@res-{clave}.test", jefe);
        return new Equipo(inst, unidadId, jefe, jefeUsuario, ids);
    }

    private async Task Marca(long inst, long persona, TimeOnly hora, TipoMarca tipo, bool? dentro = null)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.Marcas.Add(new Marca
        {
            InstitucionId = inst, PersonaId = persona, Fecha = Lunes,
            Momento = new DateTimeOffset(2027, 3, 1, hora.Hour, hora.Minute, 0, CR).ToUniversalTime(),
            Tipo = tipo, Origen = OrigenMarca.Web, CreadoPor = "1", DentroDelSitio = dentro,
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> Correr(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var asign = new AsignacionJornadaRepositorio(db);
        var jorn = new JornadaRepositorio(db);
        var calc = new CalculadoraAsistencia(asign, jorn, new MarcaRepositorio(db), new SolicitudAsistenciaRepositorio(db),
            new CoberturasAsistencia(db), new RelojFijo(Martes));
        var gen = new GeneradorAsistencia(asign, jorn, calc, new DiaAsistenciaRepositorio(db),
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db), db);
        return await gen.GenerarResumenJefaturaAsync(inst, Martes, AhoraMartes);
    }

    private async Task<List<Gente360.Dominio.Notificaciones.Notificacion>> Resumenes(long inst)
    {
        await using var db = new DatosTenant(pg).Admin();
        return await db.Notificaciones.AsNoTracking().Where(n => n.InstitucionId == inst && n.Tipo == "asistencia_resumen_jefatura").ToListAsync();
    }

    [Fact]
    public async Task Equipo_con_2_tardias_y_1_ausencia_da_UNA_notificacion_que_cuenta_3()
    {
        var e = await Sembrar("tres");
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(16, 0), TipoMarca.Salida);
        await Marca(e.Inst, e.Miembros[1], new TimeOnly(8, 5), TipoMarca.Entrada);
        await Marca(e.Inst, e.Miembros[1], new TimeOnly(16, 0), TipoMarca.Salida);
        // Miembros[2]: sin marcas ni justificacion -> ausencia injustificada.

        var creadas = await Correr(e.Inst);

        Assert.Equal(1, creadas);
        var n = Assert.Single(await Resumenes(e.Inst));
        Assert.Equal(e.JefeUsuario, n.UsuarioId);
        Assert.Equal("/asistencia/equipo", n.Ruta);
        Assert.Equal("asistdigest:" + e.JefeUsuario + ":2027-03-01", n.ClaveDedup);
        Assert.Contains("3 excepciones", n.Cuerpo);
        Assert.Contains("2 tard\u00edas", n.Cuerpo);
        Assert.Contains("1 ausencia", n.Cuerpo);
    }

    [Fact]
    public async Task Correr_dos_veces_el_mismo_dia_no_duplica()
    {
        var e = await Sembrar("dup", 1);
        var primera = await Correr(e.Inst);
        var segunda = await Correr(e.Inst);

        Assert.Equal(1, primera);
        Assert.Equal(0, segunda);
        Assert.Single(await Resumenes(e.Inst));
        await using var db = new DatosTenant(pg).Admin();
        Assert.Equal(1, await db.DiasAsistencia.CountAsync(x => x.InstitucionId == e.Inst && x.Fecha == Lunes));
        Assert.Equal(1, await db.Notificaciones.CountAsync(x => x.InstitucionId == e.Inst && x.Tipo == "asistencia_ausencia_injustificada" && x.ClaveDedup.Contains(":2027-03-01:")));
        // Los 4 dias laborables previos de la ventana (23-26 feb) tambien se rellenaron, una sola vez cada uno.
        Assert.Equal(5, await db.Notificaciones.CountAsync(x => x.InstitucionId == e.Inst && x.Tipo == "asistencia_ausencia_injustificada"));
    }

    [Fact]
    public async Task Jefatura_sin_excepciones_en_su_equipo_no_recibe_notificacion()
    {
        var e = await Sembrar("limpio", 1);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(7, 30), TipoMarca.Entrada);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(16, 0), TipoMarca.Salida);

        Assert.Equal(0, await Correr(e.Inst));
        Assert.Empty(await Resumenes(e.Inst));
    }

    [Fact]
    public async Task Excepcion_justificada_no_se_cuenta()
    {
        var e = await Sembrar("just", 2);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(16, 0), TipoMarca.Salida);
        await Marca(e.Inst, e.Miembros[1], new TimeOnly(8, 0), TipoMarca.Entrada);
        await Marca(e.Inst, e.Miembros[1], new TimeOnly(16, 0), TipoMarca.Salida);
        await using (var db = new DatosTenant(pg).Admin())
        {
            db.SolicitudesAsistencia.Add(new SolicitudAsistencia
            {
                InstitucionId = e.Inst, PersonaId = e.Miembros[0], Fecha = Lunes, Tipo = TipoSolicitudAsistencia.JustificacionTardia,
                Estado = EstadoSolicitudAsistencia.Aprobada, SolicitadoPor = "1",
            });
            await db.SaveChangesAsync();
        }

        await Correr(e.Inst);

        var n = Assert.Single(await Resumenes(e.Inst));
        Assert.Contains("1 excepci\u00f3n", n.Cuerpo);
        Assert.DoesNotContain("2 excepciones", n.Cuerpo);
    }

    [Fact]
    public async Task Marca_fuera_de_sitio_cuenta_como_excepcion()
    {
        var e = await Sembrar("fuera", 1);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(7, 30), TipoMarca.Entrada, dentro: false);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(16, 0), TipoMarca.Salida, dentro: true);

        await Correr(e.Inst);

        var n = Assert.Single(await Resumenes(e.Inst));
        Assert.Contains("1 excepci\u00f3n", n.Cuerpo);
        Assert.Contains("fuera de sitio", n.Cuerpo);
    }

    [Fact]
    public async Task Dia_cerrado_sin_snapshot_se_rellena_en_el_pase_diario()
    {
        var e = await Sembrar("relleno", 1);
        // Un dia cerrado mas atras (viernes 26-feb) sin snapshot: el pase lo rellena y dispara su aviso pendiente.
        await Correr(e.Inst);

        await using var db = new DatosTenant(pg).Admin();
        var viernes = new DateOnly(2027, 2, 26);
        Assert.True(await db.DiasAsistencia.AnyAsync(x => x.InstitucionId == e.Inst && x.PersonaId == e.Miembros[0] && x.Fecha == viernes));
        Assert.True(await db.DiasAsistencia.AnyAsync(x => x.InstitucionId == e.Inst && x.PersonaId == e.Miembros[0] && x.Fecha == Lunes));
        // Nunca el dia en curso (martes).
        Assert.False(await db.DiasAsistencia.AnyAsync(x => x.InstitucionId == e.Inst && x.Fecha == Martes));
    }

    [Fact]
    public async Task Salida_faltante_de_dia_cerrado_se_emite_en_el_pase_diario()
    {
        var e = await Sembrar("salfalt", 1);
        await Marca(e.Inst, e.Miembros[0], new TimeOnly(7, 30), TipoMarca.Entrada);

        await Correr(e.Inst);

        await using var db = new DatosTenant(pg).Admin();
        Assert.True(await db.Notificaciones.AnyAsync(n => n.InstitucionId == e.Inst && n.Tipo == "asistencia_marca_salida_faltante"));
    }

    [Fact]
    public async Task Aislamiento_por_institucion()
    {
        var a = await Sembrar("aisl-a", 1);
        var b = await Sembrar("aisl-b", 1);

        await Correr(a.Inst);

        Assert.Single(await Resumenes(a.Inst));
        Assert.Empty(await Resumenes(b.Inst));
        await using var db = new DatosTenant(pg).Admin();
        Assert.False(await db.DiasAsistencia.AnyAsync(x => x.InstitucionId == b.Inst));
    }
}
