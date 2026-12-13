using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Siembra compartida de las pruebas de vacaciones (solicitud y aprobacion).</summary>
internal static class VacSiembra
{
    public sealed record SaldoDto(List<PeriodoDto> Periodos, decimal TotalDisponible, decimal Reservado, bool TienePrograma, List<SolDto> Solicitudes);
    public sealed record PeriodoDto(int AnioOrdinal, decimal Devengado, decimal Consumido, decimal Reintegrado, decimal Disponible);
    public sealed record SolDto(long Id, long PersonaId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, string Estado, string? Observacion);
    public sealed record AltaDto(DateOnly FechaDesde, DateOnly FechaHasta);
    public sealed record MotivoDto(string? Motivo);
    public sealed record ItemDto(long Id, long PersonaId, string PersonaNombre, long? UnidadId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles);
    public sealed record BandejaDto(List<ItemDto> Items, int Total);

    public static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? padre)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo, PadreId = padre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    /// <summary>Persona activa (ingreso 2020-01-01), opcionalmente con programa de 10 dias/anio.</summary>
    public static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad, bool conPrograma = true)
    {
        await using var db = d.Admin();
        long? programaId = null;
        if (conPrograma)
        {
            var prog = new ProgramaVacaciones { InstitucionId = inst, Nombre = "P" + numero };
            prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 0, DiasHabilesPorAnio = 10 });
            db.ProgramasVacaciones.Add(prog);
            await db.SaveChangesAsync();
            programaId = prog.Id;
        }
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "vac-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            ProgramaVacacionesId = programaId, FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    public static async Task Aprobador(DatosTenant d, long inst, long unidad, long persona)
    {
        await using var db = d.Admin();
        db.AprobadoresVacaciones.Add(new AprobadorVacaciones { InstitucionId = inst, UnidadId = unidad, PersonaId = persona });
        await db.SaveChangesAsync();
    }

    public static async Task Feriado(DatosTenant d, long inst, DateOnly fecha)
    {
        await using var db = d.Admin();
        db.Feriados.Add(new Feriado { InstitucionId = inst, Fecha = fecha, Nombre = "F" });
        await db.SaveChangesAsync();
    }

    /// <summary>Solicitud sembrada directamente (sin pasar por la API).</summary>
    public static async Task<long> Solicitud(DatosTenant d, long inst, long persona, DateOnly desde, DateOnly hasta, int dias,
        long solicitadoPor = 1, EstadoSolicitud estado = EstadoSolicitud.Solicitada)
    {
        await using var db = d.Admin();
        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = desde, FechaHasta = hasta, DiasHabiles = dias,
            Estado = estado, SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesVacaciones.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }
}

public class VacacionesSolicitudTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 2027-03-01 es lunes.
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient Rh)> Entorno(string codigo, bool conPrograma = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma);
        var rh = await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", null,
            ("expediente", "ver"), ("expediente", "editar"), ("personas", "ver.todas"));
        return (d, inst, persona, d.Cliente(rh, inst));
    }

    [Fact]
    public async Task Crea_solicitud_con_dias_habiles_sin_fin_de_semana_ni_feriado()
    {
        var (d, inst, persona, c) = await Entorno("vs-ok");
        await VacSiembra.Feriado(d, inst, new DateOnly(2027, 3, 3)); // miercoles feriado

        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, new DateOnly(2027, 3, 7)));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        Assert.Equal(4, s.DiasHabiles); // lun, mar, jue, vie
        Assert.Equal("Solicitada", s.Estado);
        var saldo = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo"))!;
        Assert.True(saldo.TienePrograma);
        Assert.Equal(4, saldo.Reservado);
        Assert.Contains(saldo.Solicitudes, x => x.Id == s.Id);
    }

    [Fact]
    public async Task Excede_el_saldo_da_409()
    {
        var (_, _, persona, c) = await Entorno("vs-exc");
        // 10 dias/anio desde 2020: el saldo (~70) no cubre ~260 dias habiles.
        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, new DateOnly(2028, 2, 28)));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Periodo_sin_dias_habiles_o_invertido_da_400()
    {
        var (_, _, persona, c) = await Entorno("vs-fds");
        var sab = new DateOnly(2027, 3, 6);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(sab, new DateOnly(2027, 3, 7)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Vie, Lun))).StatusCode);
    }

    [Fact]
    public async Task Solapada_da_409()
    {
        var (_, _, persona, c) = await Entorno("vs-sol");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Vie, new DateOnly(2027, 3, 9)))).StatusCode);
    }

    [Fact]
    public async Task Sin_programa_da_409()
    {
        var (_, _, persona, c) = await Entorno("vs-sinp", conPrograma: false);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_alcance_o_sin_permiso_no_ve_ni_crea()
    {
        var (d, inst, persona, _) = await Entorno("vs-alc");
        var u = await d.UsuarioPoblacion(inst, "sin@vs-alc.test", null, ("expediente", "ver"), ("expediente", "editar"));
        var c = d.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{persona}/vacaciones/saldo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);

        var nada = d.Cliente(await d.UsuarioPoblacion(inst, "nada@vs-alc.test", null), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await nada.GetAsync($"/personas/{persona}/vacaciones/saldo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nada.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);
    }
}
