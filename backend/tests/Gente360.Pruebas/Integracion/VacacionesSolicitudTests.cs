using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Siembra compartida de las pruebas de vacaciones (solicitud y aprobacion).</summary>
internal static class VacSiembra
{
    public sealed record SaldoDto(List<PeriodoDto> Periodos, decimal TotalDisponible, decimal Reservado, bool TienePrograma, List<SolDto> Solicitudes);
    public sealed record PeriodoDto(int AnioOrdinal, decimal Devengado, decimal Consumido, decimal Reintegrado, decimal Disponible);
    public sealed record SolDto(long Id, long PersonaId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, string Estado, string? Observacion, List<DiaDto>? Dias = null);
    public sealed record DiaDto(DateOnly Fecha, decimal Fraccion);
    public sealed record AltaDto(List<DiaDto> Dias)
    {
        /// <summary>Compat: todos los dias lun-vie del rango, completos (no conoce feriados).</summary>
        public AltaDto(DateOnly desde, DateOnly hasta) : this(Rango(desde, hasta)) { }
        private static List<DiaDto> Rango(DateOnly desde, DateOnly hasta)
        {
            var l = new List<DiaDto>();
            for (var n = desde.DayNumber; n <= hasta.DayNumber; n++)
            {
                var f = DateOnly.FromDayNumber(n);
                if (f.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) l.Add(new DiaDto(f, 1m));
            }
            return l;
        }
    }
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
    public static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad, bool conPrograma = true, DateOnly? baseAntiguedad = null)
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
            FechaBaseAntiguedad = baseAntiguedad ?? new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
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

        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(
            [new(Lun, 1m), new(Lun.AddDays(1), 1m), new(Lun.AddDays(3), 1m), new(Lun.AddDays(4), 1m)]));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        Assert.Equal(4, s.DiasHabiles); // lun, mar, jue, vie
        Assert.Equal("Solicitada", s.Estado);
        var saldo = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo"))!;
        Assert.True(saldo.TienePrograma);
        Assert.Equal(0, saldo.Reservado); // el consumo ya esta en los periodos: no se cuenta dos veces
        Assert.Equal(4, saldo.Periodos.Sum(p => p.Consumido));
        Assert.Contains(saldo.Solicitudes, x => x.Id == s.Id);
    }

    [Fact]
    public async Task Dia_feriado_en_la_boleta_da_400()
    {
        var (d, inst, persona, c) = await Entorno("vs-fer");
        await VacSiembra.Feriado(d, inst, new DateOnly(2027, 3, 3));
        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(Lun, 1m), new(new DateOnly(2027, 3, 3), 1m)]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Fraccion_invalida_o_fecha_repetida_o_vacia_da_400()
    {
        var (_, _, persona, c) = await Entorno("vs-inv");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(Lun, 0.75m)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(Lun, 1m), new(Lun, 0.5m)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([]))).StatusCode);
    }

    [Fact]
    public async Task Boleta_de_dos_tramos_y_medio_dia_descuenta_fifo()
    {
        var (d, inst, persona, c) = await Entorno("vs-fifo");
        var dias = new List<VacSiembra.DiaDto> { new(new DateOnly(2027, 5, 11), 1m), new(new DateOnly(2027, 5, 12), 1m), new(new DateOnly(2027, 5, 20), 0.5m) };
        var antes = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!;

        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(dias));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        Assert.Equal(2.5m, s.DiasHabiles);
        Assert.Equal(new DateOnly(2027, 5, 11), s.FechaDesde);
        Assert.Equal(new DateOnly(2027, 5, 20), s.FechaHasta);
        var despues = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!;
        Assert.Equal(antes.TotalDisponible - 2.5m, despues.TotalDisponible);
        Assert.Equal(2.5m, despues.Periodos.Sum(p => p.Consumido));
        Assert.Equal(2.5m, despues.Periodos[0].Consumido); // FIFO: todo del periodo mas antiguo
        await using var db = d.Admin();
        var filas = await new Gente360.Infraestructura.Vacaciones.SolicitudVacacionesRepositorio(db).DiasDeAsync(inst, s.Id);
        Assert.Equal(3, filas.Count);
        Assert.Equal(2.5m, filas.Sum(x => x.Fraccion));
        Assert.All(filas, x => Assert.NotEqual(0, x.PeriodoId));
        Assert.Equal(0.5m, filas.Single(x => x.Fecha == new DateOnly(2027, 5, 20)).Fraccion);
        var movs = await db.MovimientosVacaciones.Where(m => m.SolicitudId == s.Id).ToListAsync();
        Assert.All(movs, m => { Assert.Equal(TipoMovimiento.Consumo, m.Tipo); Assert.False(m.Anulado); });
        Assert.Equal(2.5m, movs.Sum(m => m.Dias));
        Assert.Equal(dias.Count, s.Dias.Count);
    }

    [Fact]
    public async Task Cancelar_revierte_movimientos_y_el_saldo_vuelve()
    {
        var (d, inst, persona, c) = await Entorno("vs-rev");
        var inicio = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!.TotalDisponible;
        var s = (await (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones",
            new VacSiembra.AltaDto([new(new DateOnly(2027, 5, 11), 1m), new(new DateOnly(2027, 5, 20), 0.5m)]))).Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;

        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/vacaciones/{s.Id}/cancelar", null)).StatusCode);

        var saldo = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!;
        Assert.Equal(inicio, saldo.TotalDisponible);
        await using var db = d.Admin();
        Assert.All(await db.MovimientosVacaciones.Where(m => m.SolicitudId == s.Id).ToListAsync(), m => Assert.True(m.Anulado));
        Assert.Equal(EstadoSolicitud.Cancelada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == s.Id)).Estado);
        // los dias quedan como historico
        Assert.Equal(2, (await new Gente360.Infraestructura.Vacaciones.SolicitudVacacionesRepositorio(db).DiasDeAsync(inst, s.Id)).Count);
    }

    [Fact]
    public async Task Aprobar_no_cuenta_dos_veces_los_dias_y_rechazar_los_devuelve()
    {
        var (d, inst, persona, c) = await Entorno("vs-apr");
        var central = d.Cliente(await d.UsuarioPoblacion(inst, "c@vs-apr.test", null,
            ("vacaciones", "aprobar"), ("personas", "ver.todas"), ("expediente", "ver")), inst);
        var inicio = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!.TotalDisponible;
        var a = (await (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(new DateOnly(2027, 5, 11), 1m)]))).Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        var b = (await (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(new DateOnly(2027, 5, 12), 1m)]))).Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;

        Assert.Equal(HttpStatusCode.OK, (await central.PostAprobarAsync($"/vacaciones/{a.Id}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await central.PostAsJsonAsync($"/vacaciones/{b.Id}/rechazar", new VacSiembra.MotivoDto("no"))).StatusCode);

        var saldo = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha=2027-05-11"))!;
        Assert.Equal(inicio - 1m, saldo.TotalDisponible); // solo la aprobada descuenta, una vez
        Assert.Equal(0, saldo.Reservado);
        await using var db = d.Admin();
        Assert.All(await db.MovimientosVacaciones.Where(m => m.SolicitudId == b.Id).ToListAsync(), m => Assert.True(m.Anulado));
        Assert.All(await db.MovimientosVacaciones.Where(m => m.SolicitudId == a.Id).ToListAsync(), m => Assert.False(m.Anulado));
    }

    [Fact]
    public async Task Dias_sueltos_no_contiguos_no_chocan_con_el_hueco_de_otra_boleta()
    {
        var (_, _, persona, c) = await Entorno("vs-hueco");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones",
            new VacSiembra.AltaDto([new(Lun, 1m), new(Lun.AddDays(4), 1m)]))).StatusCode);
        // martes a jueves caen dentro del rango envolvente pero no son dias de la primera boleta
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones",
            new VacSiembra.AltaDto([new(Lun.AddDays(1), 1m)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{persona}/vacaciones",
            new VacSiembra.AltaDto([new(Lun, 0.5m)]))).StatusCode);
    }

    [Fact]
    public async Task Inicio_mas_alla_del_horizonte_da_400_y_no_materializa_periodos()
    {
        var (d, _, persona, c) = await Entorno("vs-hor");
        await using (var db0 = d.Admin()) Assert.Equal(0, await db0.PeriodosVacaciones.CountAsync(p => p.PersonaId == persona));

        var r = await c.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto([new(new DateOnly(2099, 3, 1), 1m)]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        await using (var db1 = d.Admin()) Assert.Equal(0, await db1.PeriodosVacaciones.CountAsync(p => p.PersonaId == persona)); // el 400 no materializo nada

        // el GET con fecha lejana se acota al horizonte (hoy + 2 anios): no crea periodos mas alla
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{persona}/vacaciones/saldo?fecha=2099-01-01")).StatusCode);
        await using var db = d.Admin();
        var tope = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(VacacionesEndpointsHorizonte + 1);
        var filas = await db.PeriodosVacaciones.Where(p => p.PersonaId == persona).ToListAsync();
        Assert.NotEmpty(filas);
        Assert.DoesNotContain(filas, p => p.FechaInicio > tope);
    }

    private const int VacacionesEndpointsHorizonte = Gente360.Api.Endpoints.VacacionesEndpoints.HorizonteAnios;

    [Fact]
    public async Task Cruza_aniversario_usa_saldo_proyectado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vs-cruza");
        var persona = await VacSiembra.Persona(d, inst, "vs-cruza", null, true, new DateOnly(2026, 6, 1));
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@vs-cruza.test", null,
            ("expediente", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), inst);
        // 10 dias habiles seguidos. Si arrancan el 31-may-2027 aun faltan dias por devengar (9.17); si arrancan el 1-jun-2027 el periodo 1 ya cerro con 10.
        var antes = new List<VacSiembra.DiaDto> { new(new DateOnly(2027, 5, 31), 1m) };
        antes.AddRange(new VacSiembra.AltaDto(new DateOnly(2027, 6, 1), new DateOnly(2027, 6, 11)).Dias);
        var despues = new VacSiembra.AltaDto(new VacSiembra.AltaDto(new DateOnly(2027, 6, 1), new DateOnly(2027, 6, 14)).Dias);

        Assert.Equal(10, despues.Dias.Count);
        Assert.Equal(HttpStatusCode.Conflict, (await rh.PostAsJsonAsync($"/personas/{persona}/vacaciones", new VacSiembra.AltaDto(antes))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await rh.PostAsJsonAsync($"/personas/{persona}/vacaciones", despues)).StatusCode);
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
