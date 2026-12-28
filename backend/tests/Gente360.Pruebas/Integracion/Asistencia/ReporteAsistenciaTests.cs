using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>Reporte de resumen de asistencia: conteos por persona y por unidad, acotados al alcance del actor.</summary>
public class ReporteAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record FilaDto(long PersonaId, string Nombre, long? UnidadId, int Tardias, int SalidasTempranas,
        int AusenciasJustificadas, int AusenciasInjustificadas, int MarcasIncompletas);
    private record UnidadDto(long? UnidadId, int Personas, int Tardias, int SalidasTempranas,
        int AusenciasJustificadas, int AusenciasInjustificadas, int MarcasIncompletas);
    private record ResumenDto(DateOnly Desde, DateOnly Hasta, List<FilaDto> Personas, List<UnidadDto> Unidades);

    private static readonly TimeSpan CR = TimeSpan.FromHours(-6);
    // Semana pasada fija (el reloj real nunca la considera "hoy"): lunes 2025-03-03 .. martes 2025-03-11.
    private static readonly DateOnly Desde = new(2025, 3, 3);
    private static readonly DateOnly Hasta = new(2025, 3, 11);
    private static readonly (string, string)[] Ver = [("asistencia", "ver")];
    private static readonly (string, string)[] Rh = [("asistencia", "ver"), ("personas", "ver.todas")];

    private static string Url(long? unidad = null) =>
        $"/asistencia/reportes/resumen?desde={Desde:yyyy-MM-dd}&hasta={Hasta:yyyy-MM-dd}" + (unidad is { } u ? $"&unidadId={u}" : "");

    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? jefe = null)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = "U " + codigo, JefaturaPersonaId = jefe, Activo = true };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string clave, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "rep-" + clave,
            Nombre = "N" + clave, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        if (unidad is { } u)
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = p.Id, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = u, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        return p.Id;
    }

    /// <summary>Jornada 7:30-16:00 lun-vie, tolerancia 10/10, asignada a las personas dadas.</summary>
    private static async Task Jornada(DatosTenant d, long inst, params long[] personas)
    {
        await using var db = d.Admin();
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
        foreach (var p in personas)
            db.AsignacionesJornada.Add(new AsignacionJornada { InstitucionId = inst, PersonaId = p, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1) });
        await db.SaveChangesAsync();
    }

    private static async Task Marca(DatosTenant d, long inst, long persona, DateOnly f, TimeOnly hora, TipoMarca tipo)
    {
        await using var db = d.Admin();
        db.Marcas.Add(new Marca
        {
            InstitucionId = inst, PersonaId = persona, Fecha = f,
            Momento = new DateTimeOffset(f.Year, f.Month, f.Day, hora.Hour, hora.Minute, 0, CR).ToUniversalTime(),
            Tipo = tipo, Origen = OrigenMarca.Web, CreadoPor = "1",
        });
        await db.SaveChangesAsync();
    }

    private static async Task Dia(DatosTenant d, long inst, long persona, DateOnly f, TimeOnly entrada, TimeOnly salida)
    {
        await Marca(d, inst, persona, f, entrada, TipoMarca.Entrada);
        await Marca(d, inst, persona, f, salida, TipoMarca.Salida);
    }

    private static async Task Justificacion(DatosTenant d, long inst, long persona, DateOnly f)
    {
        await using var db = d.Admin();
        db.SolicitudesAsistencia.Add(new SolicitudAsistencia
        {
            InstitucionId = inst, PersonaId = persona, Fecha = f, Tipo = TipoSolicitudAsistencia.JustificacionAusencia,
            Motivo = "Cita", Estado = EstadoSolicitudAsistencia.Aprobada, SolicitadoPor = "0",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Persona A (unidad U1), del lunes 03-03 al martes 03-11 (7 dias laborables + sab/dom):
    /// 03 completo, 04 tardia, 05 salida temprana, 06 tardia+salida temprana, 07 solo entrada (incompleta),
    /// 10 sin marcas (injustificada), 11 sin marcas con justificacion aprobada.
    /// Persona B (U1): con jornada y sin una sola marca -> 7 injustificadas. Persona C (U2): sin jornada -> todo en cero.
    /// </summary>
    private async Task<(long Inst, long A, long B, long C, long U1, long U2, DatosTenant D)> Sembrar(string clave)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rep-" + clave);
        var u1 = await Unidad(d, inst, "R1");
        var u2 = await Unidad(d, inst, "R2");
        var a = await Persona(d, inst, clave + "-a", u1);
        var b = await Persona(d, inst, clave + "-b", u1);
        var c = await Persona(d, inst, clave + "-c", u2);
        await Jornada(d, inst, a, b);

        await Dia(d, inst, a, new(2025, 3, 3), new(7, 30), new(16, 0));
        await Dia(d, inst, a, new(2025, 3, 4), new(8, 0), new(16, 0));
        await Dia(d, inst, a, new(2025, 3, 5), new(7, 30), new(15, 0));
        await Dia(d, inst, a, new(2025, 3, 6), new(8, 0), new(15, 0));
        await Marca(d, inst, a, new(2025, 3, 7), new(7, 30), TipoMarca.Entrada);
        await Justificacion(d, inst, a, new(2025, 3, 11));
        return (inst, a, b, c, u1, u2, d);
    }

    [Fact]
    public async Task Resumen_cuenta_estados_por_persona_en_el_rango()
    {
        var (inst, a, b, c, u1, u2, d) = await Sembrar("cuenta");
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "rh@rep-cuenta.test", null, Rh), inst);

        var r = await cli.GetAsync(Url());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var res = (await r.Content.ReadFromJsonAsync<ResumenDto>())!;
        Assert.Equal(Desde, res.Desde);
        Assert.Equal(Hasta, res.Hasta);

        var fa = Assert.Single(res.Personas, x => x.PersonaId == a);
        Assert.Equal((2, 2, 1, 1, 1), (fa.Tardias, fa.SalidasTempranas, fa.AusenciasJustificadas, fa.AusenciasInjustificadas, fa.MarcasIncompletas));
        var fb = Assert.Single(res.Personas, x => x.PersonaId == b);
        Assert.Equal((0, 0, 0, 7, 0), (fb.Tardias, fb.SalidasTempranas, fb.AusenciasJustificadas, fb.AusenciasInjustificadas, fb.MarcasIncompletas));
        var fc = Assert.Single(res.Personas, x => x.PersonaId == c);
        Assert.Equal((0, 0, 0, 0, 0), (fc.Tardias, fc.SalidasTempranas, fc.AusenciasJustificadas, fc.AusenciasInjustificadas, fc.MarcasIncompletas));
        Assert.Equal(3, res.Personas.Count);

        // Agregado por unidad: la suma de sus personas.
        var uu1 = Assert.Single(res.Unidades, x => x.UnidadId == u1);
        Assert.Equal((2, 2, 2, 1, 8, 1), (uu1.Personas, uu1.Tardias, uu1.SalidasTempranas, uu1.AusenciasJustificadas, uu1.AusenciasInjustificadas, uu1.MarcasIncompletas));
        var uu2 = Assert.Single(res.Unidades, x => x.UnidadId == u2);
        Assert.Equal(1, uu2.Personas);
        Assert.Equal(0, uu2.AusenciasInjustificadas);

        // El filtro por unidad acota; el rango se respeta (un dia sin la tardia del 04).
        var soloU2 = (await (await cli.GetAsync(Url(u2))).Content.ReadFromJsonAsync<ResumenDto>())!;
        Assert.Equal(c, Assert.Single(soloU2.Personas).PersonaId);
        var corto = (await (await cli.GetAsync($"/asistencia/reportes/resumen?desde=2025-03-03&hasta=2025-03-03"))
            .Content.ReadFromJsonAsync<ResumenDto>())!;
        var fa1 = Assert.Single(corto.Personas, x => x.PersonaId == a);
        Assert.Equal((0, 0, 0, 0, 0), (fa1.Tardias, fa1.SalidasTempranas, fa1.AusenciasJustificadas, fa1.AusenciasInjustificadas, fa1.MarcasIncompletas));

        // Validaciones.
        Assert.Equal(HttpStatusCode.BadRequest, (await cli.GetAsync("/asistencia/reportes/resumen?desde=2025-03-10&hasta=2025-03-03")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cli.GetAsync("/asistencia/reportes/resumen?desde=2025-01-01&hasta=2025-03-03")).StatusCode);
    }

    private record MarcaEqDto(long Id, string Tipo, bool? DentroDelSitio, double? Latitud);
    private record DiaEqDto(DateOnly Fecha, string DiaSemana, string Estado, bool Justificado, string Ubicacion, bool EnVivo, List<MarcaEqDto> Marcas);
    private record TotalesEqDto(int Tardias, int SalidasTempranas, int AusenciasJustificadas, int AusenciasInjustificadas, int MarcasIncompletas);
    private record PersonaEqDto(long PersonaId, string Nombre, long? UnidadId, List<DiaEqDto> Dias, TotalesEqDto Totales);
    private record PaginaEqDto(List<PersonaEqDto> Items, int Total);

    private static async Task Snapshot(DatosTenant d, long inst, long persona, DateOnly f, EstadoDia estado, bool justificado = false)
    {
        await using var db = d.Admin();
        db.DiasAsistencia.Add(new DiaAsistencia
        {
            InstitucionId = inst, PersonaId = persona, Fecha = f, Estado = estado, Justificado = justificado,
            MinutosTarde = estado is EstadoDia.Tardia ? 30 : null, Procesado = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Equipo_sirve_el_estado_desde_el_snapshot_con_dia_de_semana_justificado_y_totales()
    {
        var (inst, a, b, c, u1, u2, d) = await Sembrar("equipo");
        // Snapshot (fuente de verdad de los dias cerrados): distinto de lo que daria la calculadora con las marcas sembradas.
        await Snapshot(d, inst, a, new(2025, 3, 3), EstadoDia.Completo);
        await Snapshot(d, inst, a, new(2025, 3, 4), EstadoDia.Tardia);
        await Snapshot(d, inst, a, new(2025, 3, 10), EstadoDia.AusenteJustificado, justificado: true);
        await Snapshot(d, inst, a, new(2025, 3, 11), EstadoDia.AusenteInjustificado);
        // Marca con ubicacion fuera del sitio el 04: el dia reporta "Fuera" y lleva la marca para el detalle.
        await using (var db = d.Admin())
        {
            var m = await db.Marcas.SingleAsync(x => x.PersonaId == a && x.Fecha == new DateOnly(2025, 3, 4) && x.Tipo == TipoMarca.Entrada);
            m.DentroDelSitio = false; m.Latitud = 9.93; m.Longitud = -84.08;
            await db.SaveChangesAsync();
        }
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "rh@rep-equipo.test", null, Rh), inst);

        var r = await cli.GetAsync($"/asistencia/equipo?desde={Desde:yyyy-MM-dd}&hasta={Hasta:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var pag = (await r.Content.ReadFromJsonAsync<PaginaEqDto>())!;
        var fa = Assert.Single(pag.Items, x => x.PersonaId == a);

        // Solo dias con snapshot (los dias cerrados no se recalculan en vivo).
        Assert.Equal(4, fa.Dias.Count);
        var lunes = Assert.Single(fa.Dias, x => x.Fecha == new DateOnly(2025, 3, 3));
        Assert.Equal(("Lunes", "Completo", false, "Sin", false), (lunes.DiaSemana, lunes.Estado, lunes.Justificado, lunes.Ubicacion, lunes.EnVivo));
        var martes = Assert.Single(fa.Dias, x => x.Fecha == new DateOnly(2025, 3, 4));
        Assert.Equal(("Martes", "Tardia", "Fuera"), (martes.DiaSemana, martes.Estado, martes.Ubicacion));
        Assert.Equal(2, martes.Marcas.Count);
        Assert.Contains(martes.Marcas, x => x.DentroDelSitio == false && x.Latitud == 9.93);
        var justif = Assert.Single(fa.Dias, x => x.Fecha == new DateOnly(2025, 3, 10));
        Assert.True(justif.Justificado);
        Assert.Equal("Lunes", justif.DiaSemana);

        // Totales por persona calculados sobre lo servido.
        Assert.Equal((1, 0, 1, 1, 0), (fa.Totales.Tardias, fa.Totales.SalidasTempranas, fa.Totales.AusenciasJustificadas,
            fa.Totales.AusenciasInjustificadas, fa.Totales.MarcasIncompletas));
        // B no tiene snapshots: sin dias ni totales.
        var fb = Assert.Single(pag.Items, x => x.PersonaId == b);
        Assert.Empty(fb.Dias);
        Assert.Equal((0, 0, 0, 0, 0), (fb.Totales.Tardias, fb.Totales.SalidasTempranas, fb.Totales.AusenciasJustificadas,
            fb.Totales.AusenciasInjustificadas, fb.Totales.MarcasIncompletas));
    }

    [Fact]
    public async Task Equipo_calcula_en_vivo_solo_hoy_si_su_snapshot_aun_no_existe()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rep-hoyvivo");
        var u = await Unidad(d, inst, "H1");
        var a = await Persona(d, inst, "hoyvivo-a", u);
        await Jornada(d, inst, a);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var ayer = hoy.AddDays(-1);
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "rh@rep-hoyvivo.test", null, Rh), inst);

        var pag = (await (await cli.GetAsync($"/asistencia/equipo?desde={ayer:yyyy-MM-dd}&hasta={hoy:yyyy-MM-dd}")).Content.ReadFromJsonAsync<PaginaEqDto>())!;
        var dias = Assert.Single(pag.Items).Dias;
        // Ayer (cerrado) sin snapshot: no se inventa. Hoy: cae a la calculadora en vivo.
        Assert.DoesNotContain(dias, x => x.Fecha == ayer);
        var delHoy = Assert.Single(dias, x => x.Fecha == hoy);
        Assert.True(delHoy.EnVivo);

        // Con el snapshot de hoy ya procesado, se sirve ese (no en vivo).
        await Snapshot(d, inst, a, hoy, EstadoDia.Completo);
        pag = (await (await cli.GetAsync($"/asistencia/equipo?desde={hoy:yyyy-MM-dd}&hasta={hoy:yyyy-MM-dd}")).Content.ReadFromJsonAsync<PaginaEqDto>())!;
        var snap = Assert.Single(Assert.Single(pag.Items).Dias);
        Assert.False(snap.EnVivo);
        Assert.Equal("Completo", snap.Estado);
    }

    [Fact]
    public async Task Resumen_respeta_el_alcance_del_actor()
    {
        var (inst, a, b, c, u1, u2, d) = await Sembrar("alcance");

        // Jefatura de U1 (con nombramiento en U1): solo ve a A y B; nada de U2.
        var jefe = await Persona(d, inst, "alcance-jefe", null);
        await using (var db = d.Admin())
        {
            (await db.Unidades.SingleAsync(x => x.Id == u1)).JefaturaPersonaId = jefe;
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = jefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = u1, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var cJefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@rep-alcance.test", jefe, Ver), inst);
        var res = (await (await cJefe.GetAsync(Url())).Content.ReadFromJsonAsync<ResumenDto>())!;
        Assert.Equal(new[] { a, b }.OrderBy(x => x), res.Personas.Select(x => x.PersonaId).OrderBy(x => x));
        Assert.All(res.Unidades, x => Assert.Equal(u1, x.UnidadId));
        // Filtrar por una unidad ajena no amplia el alcance.
        Assert.Empty((await (await cJefe.GetAsync(Url(u2))).Content.ReadFromJsonAsync<ResumenDto>())!.Personas);

        // Sin permiso asistencia.ver: 403.
        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "x@rep-alcance.test", null, ("asistencia", "marcar")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync(Url())).StatusCode);

        // RH de OTRA institucion: no ve nada de esta; y apuntando a esta con su token tampoco accede.
        var otra = await d.Institucion("rep-alcance-otra");
        var rhOtra = await d.UsuarioPoblacion(otra, "rh@rep-alcance-otra.test", null, Rh);
        var cOtra = d.Cliente(rhOtra, otra);
        var vacio = (await (await cOtra.GetAsync(Url())).Content.ReadFromJsonAsync<ResumenDto>())!;
        Assert.DoesNotContain(vacio.Personas, x => x.PersonaId == a || x.PersonaId == b || x.PersonaId == c);
        Assert.False((await d.Cliente(rhOtra, inst).GetAsync(Url())).IsSuccessStatusCode);

        // Sin token: 401.
        Assert.Equal(HttpStatusCode.Unauthorized, (await new FabricaApi(pg.CadenaApp).CreateClient().GetAsync(Url())).StatusCode);
    }
}
