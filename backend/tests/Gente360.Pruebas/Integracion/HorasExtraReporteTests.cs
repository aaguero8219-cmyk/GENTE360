using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Reporte de horas extra (Task 6): resumen por persona y unidad solo de solicitudes aprobadas, con costo snapshot.</summary>
public class HorasExtraReporteTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record PersonaDto(long PersonaId, string PersonaNombre, long? UnidadId, decimal Horas, decimal Costo);
    private record UnidadDto(long? UnidadId, string? UnidadNombre, decimal Horas, decimal Costo);
    private record ResumenDto(List<PersonaDto> PorPersona, List<UnidadDto> PorUnidad);

    private sealed record Mundo(DatosTenant D, long Inst, long Unidad, long P1, long P2, long Plaza, HttpClient CVer, HttpClient CSin);

    private const string Desde = "2026-01-01";
    private const string Hasta = "2026-12-31";

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long unidad, p1, p2, plaza;
        await using (var db = d.Admin())
        {
            var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "U-" + codigo, Nombre = "Unidad " + codigo };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            unidad = u.Id;
            var pl = new Plaza
            {
                InstitucionId = inst, Numero = "PL-" + codigo, Clase = "P1", Jornada = "Tiempo completo", UnidadId = unidad,
                Condicion = Condicion.Propiedad, MontoBase = 960000m, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(pl);
            await db.SaveChangesAsync();
            plaza = pl.Id;
        }
        p1 = await Persona(d, inst, "uno");
        p2 = await Persona(d, inst, "dos");
        var cVer = d.Cliente(await d.Usuario(inst, "ver@" + codigo + ".test", false, ("horas-extra", "ver")), inst);
        var cSin = d.Cliente(await d.Usuario(inst, "sin@" + codigo + ".test", false), inst);
        return new Mundo(d, inst, unidad, p1, p2, plaza, cVer, cSin);
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "her-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Solicitud con una linea por (fecha, horas, costo); el costo queda como snapshot persistido.</summary>
    private static async Task Solicitud(Mundo m, long persona, EstadoSolicitudHoraExtra estado, params (DateOnly Fecha, decimal Horas, decimal Costo)[] lineas)
    {
        await using var db = m.D.Admin();
        var s = new SolicitudHoraExtra
        {
            InstitucionId = m.Inst, PersonaId = persona, UnidadId = m.Unidad, ProponentePersonaId = m.P1, Justificacion = "Cierre",
            Estado = estado, NivelActual = 1, TotalHoras = lineas.Sum(l => l.Horas), CostoEstimadoTotal = lineas.Sum(l => l.Costo),
            SalarioBaseSnapshot = 960000m, DivisorSnapshot = 240, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesHoraExtra.Add(s);
        await db.SaveChangesAsync();
        db.DetallesHoraExtra.AddRange(lineas.Select(l => new DetalleHoraExtra
        {
            InstitucionId = m.Inst, SolicitudId = s.Id, Fecha = l.Fecha, Horas = l.Horas, Tipo = TipoHoraExtra.Ordinaria,
            FactorAplicado = 1.5m, CostoEstimado = l.Costo,
        }));
        await db.SaveChangesAsync();
    }

    private static async Task<ResumenDto> Resumen(HttpClient c, string desde = Desde, string hasta = Hasta)
    {
        var r = await c.GetAsync($"/horas-extra/reportes/resumen?desde={desde}&hasta={hasta}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ResumenDto>())!;
    }

    [Fact]
    public async Task Dos_aprobadas_de_la_misma_unidad_suman_por_unidad_y_se_separan_por_persona()
    {
        var m = await Preparar("her-suma");
        await Solicitud(m, m.P1, EstadoSolicitudHoraExtra.Aprobada, (new DateOnly(2026, 3, 2), 2m, 12000m));
        await Solicitud(m, m.P2, EstadoSolicitudHoraExtra.Aprobada, (new DateOnly(2026, 3, 3), 3m, 18000m), (new DateOnly(2026, 3, 4), 1m, 6000m));

        var r = await Resumen(m.CVer);
        var u = Assert.Single(r.PorUnidad);
        Assert.Equal((m.Unidad, 6m, 36000m), (u.UnidadId, u.Horas, u.Costo));
        Assert.Equal("Unidad her-suma", u.UnidadNombre);
        Assert.Equal(2, r.PorPersona.Count);
        var a = r.PorPersona.Single(p => p.PersonaId == m.P1);
        var b = r.PorPersona.Single(p => p.PersonaId == m.P2);
        Assert.Equal((2m, 12000m), (a.Horas, a.Costo));
        Assert.Equal((4m, 24000m), (b.Horas, b.Costo));
        Assert.Contains("Nuno", a.PersonaNombre);
    }

    [Fact]
    public async Task Solo_cuentan_aprobadas_y_lineas_dentro_del_rango()
    {
        var m = await Preparar("her-estado");
        await Solicitud(m, m.P1, EstadoSolicitudHoraExtra.EnAprobacion, (new DateOnly(2026, 3, 2), 2m, 12000m));
        await Solicitud(m, m.P1, EstadoSolicitudHoraExtra.Rechazada, (new DateOnly(2026, 3, 2), 2m, 12000m));
        await Solicitud(m, m.P1, EstadoSolicitudHoraExtra.Cancelada, (new DateOnly(2026, 3, 2), 2m, 12000m));
        await Solicitud(m, m.P2, EstadoSolicitudHoraExtra.Aprobada, (new DateOnly(2026, 3, 2), 1m, 6000m), (new DateOnly(2025, 12, 31), 5m, 30000m));

        var r = await Resumen(m.CVer);
        var p = Assert.Single(r.PorPersona);
        Assert.Equal((m.P2, 1m, 6000m), (p.PersonaId, p.Horas, p.Costo));
        Assert.Equal(6000m, Assert.Single(r.PorUnidad).Costo);
    }

    [Fact]
    public async Task Cambiar_MontoBase_despues_de_aprobar_no_altera_el_costo_del_resumen()
    {
        var m = await Preparar("her-snap");
        await Solicitud(m, m.P1, EstadoSolicitudHoraExtra.Aprobada, (new DateOnly(2026, 3, 2), 2m, 12000m));
        await using (var db = m.D.Admin())
            await db.Plazas.Where(p => p.Id == m.Plaza).ExecuteUpdateAsync(s => s.SetProperty(p => p.MontoBase, 1m));

        var r = await Resumen(m.CVer);
        Assert.Equal(12000m, Assert.Single(r.PorPersona).Costo);
        Assert.Equal(12000m, Assert.Single(r.PorUnidad).Costo);
    }

    [Fact]
    public async Task Sin_permiso_horas_extra_ver_es_403_y_el_rango_invalido_400()
    {
        var m = await Preparar("her-perm");
        Assert.Equal(HttpStatusCode.Forbidden, (await m.CSin.GetAsync($"/horas-extra/reportes/resumen?desde={Desde}&hasta={Hasta}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.CVer.GetAsync("/horas-extra/reportes/resumen?desde=2026-05-01&hasta=2026-04-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.CVer.GetAsync("/horas-extra/reportes/resumen?desde=2020-01-01&hasta=2026-04-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.CVer.GetAsync("/horas-extra/reportes/resumen")).StatusCode);
    }
}
