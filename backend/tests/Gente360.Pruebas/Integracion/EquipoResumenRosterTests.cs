using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Vista de jefatura (Inc 10): roster y agregados del equipo acotados a la poblacion propia del actor.</summary>
public class EquipoResumenRosterTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record PersonaDto(long Id, string Nombre, long? UnidadId);
    private record PaginaDto(List<PersonaDto> Items, int Total);
    private record Conteo(string Etiqueta, int Cantidad);
    private record ConteoUnidad(long? UnidadId, string Unidad, int Cantidad);
    private record Dotacion(int TotalActivos, int TotalPasivos, int TotalPreingreso,
        List<Conteo> PorEstado, List<ConteoUnidad> PorUnidad, List<Conteo> PorCondicion);
    private record VacUnidad(long? UnidadId, string Unidad, decimal Devengado, decimal Reservado, decimal Disponible, decimal Consumido);
    private record Vacaciones(decimal TotalDevengado, decimal TotalReservado, decimal TotalDisponible, decimal TotalConsumido, List<VacUnidad> PorUnidad);
    private record Resumen(Dotacion Dotacion, Vacaciones Vacaciones);

    private sealed record Mundo(long Inst, long Ti, long Des, long Sop, long Rh,
        long PJefe, long PDes, long PSop, long PRh, long PSinUnidad);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo, long? padre)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo, PadreId = padre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string numero, long? unidad, long? programa)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            ProgramaVacacionesId = programa,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> NuevoPrograma(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var prog = new ProgramaVacaciones { InstitucionId = inst, Nombre = "Programa " + inst };
        prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 0, DiasHabilesPorAnio = 10 });
        db.ProgramasVacaciones.Add(prog);
        await db.SaveChangesAsync();
        return prog.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long? unidad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
            UnidadId = unidad, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task Reservar(DatosTenant d, long inst, long persona, int dias)
    {
        await using var db = d.Admin();
        db.SolicitudesVacaciones.Add(new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = new DateOnly(2030, 3, 4), FechaHasta = new DateOnly(2030, 3, 4).AddDays(dias),
            DiasHabiles = dias, Estado = EstadoSolicitud.Solicitada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // TI > (DES, SOP); RH aparte. Jefe en TI. Un funcionario por unidad + uno sin unidad. Todos con programa de vacaciones.
    private async Task<(DatosTenant D, Mundo M)> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var ti = await NuevaUnidad(d, inst, "TI", null);
        var des = await NuevaUnidad(d, inst, "TI-DES", ti);
        var sop = await NuevaUnidad(d, inst, "TI-SOP", ti);
        var rh = await NuevaUnidad(d, inst, "RH", null);
        var prog = await NuevoPrograma(d, inst);
        var pJefe = await NuevaPersona(d, inst, codigo + "-1", ti, prog);
        var pDes = await NuevaPersona(d, inst, codigo + "-2", des, prog);
        var pSop = await NuevaPersona(d, inst, codigo + "-3", sop, prog);
        var pRh = await NuevaPersona(d, inst, codigo + "-4", rh, prog);
        var pSin = await NuevaPersona(d, inst, codigo + "-5", null, prog);
        await Nombrar(d, inst, pJefe, ti);
        await Reservar(d, inst, pRh, 4);
        await Reservar(d, inst, pDes, 2);
        return (d, new Mundo(inst, ti, des, sop, rh, pJefe, pDes, pSop, pRh, pSin));
    }

    private static async Task<HttpClient> Jefe(DatosTenant d, Mundo m, string correo) =>
        d.Cliente(await d.UsuarioPoblacion(m.Inst, correo, m.PJefe, ("personas", "ver")), m.Inst);

    [Fact]
    public async Task Roster_de_la_jefatura_es_solo_su_unidad_y_descendientes()
    {
        var (d, m) = await Armar("eq-roster");
        var otra = await d.Institucion("eq-roster-b");
        await NuevaPersona(d, otra, "eqb-1", await NuevaUnidad(d, otra, "TI", null), null);
        var c = await Jefe(d, m, "jefe@eq-roster.test");

        var pagina = (await c.GetFromJsonAsync<PaginaDto>("/equipo/roster"))!;

        Assert.Equal(new[] { m.PJefe, m.PDes, m.PSop }.Order(), pagina.Items.Select(p => p.Id).Order());
        Assert.Equal(3, pagina.Total);
    }

    [Fact]
    public async Task Roster_con_unidadId_dentro_filtra_y_fuera_del_alcance_no_amplia()
    {
        var (d, m) = await Armar("eq-unidad");
        var c = await Jefe(d, m, "jefe@eq-unidad.test");

        var dentro = (await c.GetFromJsonAsync<PaginaDto>($"/equipo/roster?unidadId={m.Des}"))!;
        Assert.Equal([m.PDes], dentro.Items.Select(p => p.Id));

        var fuera = (await c.GetFromJsonAsync<PaginaDto>($"/equipo/roster?unidadId={m.Rh}"))!;
        Assert.Empty(fuera.Items);
        Assert.Equal(0, fuera.Total);
    }

    [Fact]
    public async Task Resumen_cuenta_solo_la_poblacion_de_la_jefatura()
    {
        var (d, m) = await Armar("eq-resumen");
        var jefe = await Jefe(d, m, "jefe@eq-resumen.test");
        var admin = d.Cliente(await d.Usuario(m.Inst, "adm@eq-resumen.test", admin: true), m.Inst);

        var r = (await jefe.GetFromJsonAsync<Resumen>("/equipo/resumen"))!;
        var t = (await admin.GetFromJsonAsync<Resumen>("/equipo/resumen"))!;

        Assert.Equal(3, r.Dotacion.TotalActivos);
        Assert.Equal(3, r.Dotacion.PorUnidad.Sum(u => u.Cantidad));
        Assert.DoesNotContain(r.Dotacion.PorUnidad, u => u.Unidad == "RH" || u.UnidadId is null);
        Assert.Equal(["TI", "TI-DES", "TI-SOP"], r.Dotacion.PorUnidad.Select(u => u.Unidad));
        Assert.Equal(1, r.Dotacion.PorCondicion.Sum(x => x.Cantidad)); // solo la jefatura tiene nombramiento
        // Vacaciones: tres personas de igual antiguedad (3/5 del total) y solo la reserva de DES (2 dias) cuenta
        Assert.True(r.Vacaciones.TotalDevengado > 0m);
        Assert.Equal(t.Vacaciones.TotalDevengado * 3, r.Vacaciones.TotalDevengado * 5);
        Assert.Equal(2m, r.Vacaciones.TotalReservado);
        Assert.Equal(6m, t.Vacaciones.TotalReservado);
        Assert.DoesNotContain(r.Vacaciones.PorUnidad, u => u.Unidad == "RH" || u.UnidadId is null);
    }

    [Fact]
    public async Task Sin_equipo_o_sin_permiso_es_403()
    {
        var (d, m) = await Armar("eq-vacio");
        var sinNombramiento = d.Cliente(await d.UsuarioPoblacion(m.Inst, "a@eq-vacio.test", m.PRh, ("personas", "ver")), m.Inst);
        var sinPersona = d.Cliente(await d.UsuarioPoblacion(m.Inst, "b@eq-vacio.test", null, ("personas", "ver")), m.Inst);
        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(m.Inst, "c@eq-vacio.test", m.PJefe), m.Inst);

        foreach (var c in new[] { sinNombramiento, sinPersona, sinPermiso })
            foreach (var ruta in new[] { "/equipo/roster", "/equipo/resumen" })
                Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task Admin_y_ver_todas_ven_el_total()
    {
        var (d, m) = await Armar("eq-total");
        var admin = d.Cliente(await d.Usuario(m.Inst, "adm@eq-total.test", admin: true), m.Inst);
        var todas = d.Cliente(await d.UsuarioPoblacion(m.Inst, "gh@eq-total.test", null, ("personas", "ver"), ("personas", "ver.todas")), m.Inst);

        foreach (var c in new[] { admin, todas })
        {
            Assert.Equal(5, (await c.GetFromJsonAsync<PaginaDto>("/equipo/roster"))!.Total);
            var r = (await c.GetFromJsonAsync<Resumen>("/equipo/resumen"))!;
            Assert.Equal(5, r.Dotacion.TotalActivos);
            Assert.Equal(6m, r.Vacaciones.TotalReservado);
        }
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (d, m) = await Armar("eq-aisl-a");
        var (_, mb) = await Armar("eq-aisl-b");
        var admin = d.Cliente(await d.Usuario(mb.Inst, "adm@eq-aisl-b.test", admin: true), mb.Inst);
        var jefeB = await Jefe(d, mb, "jefe@eq-aisl-b.test");

        foreach (var c in new[] { admin, jefeB })
        {
            var ids = (await c.GetFromJsonAsync<PaginaDto>("/equipo/roster"))!.Items.Select(p => p.Id).ToHashSet();
            Assert.DoesNotContain(m.PJefe, ids);
            Assert.DoesNotContain(m.PRh, ids);
        }
        Assert.Equal(3, (await jefeB.GetFromJsonAsync<Resumen>("/equipo/resumen"))!.Dotacion.TotalActivos);
    }
}
