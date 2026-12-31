using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Pruebas.Integracion;

public class MovimientosPersonaEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Diagnostico = "diagnostico-secreto";

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient Rh)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var p = await VacSiembra.Persona(d, inst, codigo, null);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento { InstitucionId = inst, PersonaId = p, Puesto = "=Analista", Clase = "P1", Jornada = "Completa", Condicion = Condicion.Propiedad, VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
            db.SolicitudesVacaciones.Add(new SolicitudVacaciones { InstitucionId = inst, PersonaId = p, FechaDesde = new(2022, 7, 4), FechaHasta = new(2022, 7, 8), DiasHabiles = 5, Estado = EstadoSolicitud.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow });
            var tipo = new TipoIncapacidad { InstitucionId = inst, Nombre = "Enfermedad", Codigo = "ENF", Emisora = EmisoraIncapacidad.CCSS, CuentaAntiguedad = true, Activo = true };
            db.TiposIncapacidad.Add(tipo);
            await db.SaveChangesAsync();
            db.Incapacidades.Add(new Incapacidad { InstitucionId = inst, PersonaId = p, TipoIncapacidadId = tipo.Id, Boleta = "B-9", FechaInicio = new(2023, 2, 1), FechaFin = new(2023, 2, 3), Dias = 3, Diagnostico = Diagnostico, FechaCreacion = DateTimeOffset.UtcNow });
            db.ReconocimientosAnualidad.Add(new ReconocimientoAnualidad { InstitucionId = inst, PersonaId = p, Origen = OrigenAnualidad.Institucion, PrimerAnio = 1, Cantidad = 1, Rige = new(2021, 1, 1), Resolucion = "R-1", RegistradoPor = 1, FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var rh = await d.UsuarioPoblacion(inst, $"rh@{codigo}.test", null, ("expediente", "ver"), ("personas", "ver.todas"), ("incapacidades", "registrar"), ("carrera", "ver"));
        return (d, inst, p, d.Cliente(rh, inst));
    }

    private static async Task<JsonElement> Leer(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static List<string> Tipos(JsonElement h) => h.GetProperty("movimientos").EnumerateArray().Select(x => x.GetProperty("tipo").GetString()!).ToList();

    [Fact]
    public async Task Reune_los_movimientos_del_mas_reciente_al_mas_antiguo()
    {
        var (_, _, p, c) = await Entorno("mv-todo");
        var h = await Leer(c, $"/personas/{p}/movimientos");
        Assert.Equal(["Incapacidad", "Vacaciones", "Anualidad", "Nombramiento", "Nombramiento"], Tipos(h));
        Assert.DoesNotContain(Diagnostico, h.GetRawText());
        Assert.Equal(1, h.GetProperty("conteos").EnumerateArray().Single(x => x.GetProperty("tipo").GetString() == "Vacaciones").GetProperty("cantidad").GetInt32());
    }

    [Fact]
    public async Task Filtra_por_tipo_y_por_fechas_sin_perder_los_conteos()
    {
        var (_, _, p, c) = await Entorno("mv-fil");
        var h = await Leer(c, $"/personas/{p}/movimientos?tipo=Vacaciones,Incapacidad&desde=2022-01-01&hasta=2022-12-31");
        Assert.Equal(["Vacaciones"], Tipos(h));
        Assert.Equal(1, h.GetProperty("conteos").EnumerateArray().Sum(x => x.GetProperty("cantidad").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/personas/{p}/movimientos?tipo=Otro")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/personas/{p}/movimientos?desde=2023-01-01&hasta=2022-01-01")).StatusCode);
    }

    [Fact]
    public async Task Exporta_todo_o_un_solo_tipo_en_excel_y_pdf()
    {
        var (_, _, p, c) = await Entorno("mv-exp");
        async Task<XLWorkbook> Libro(string filtro) => new(new MemoryStream(await c.GetByteArrayAsync($"/personas/{p}/movimientos.xlsx{filtro}")));

        using var todo = await Libro("");
        Assert.Equal(["Resumen", "Todos", "Nombramientos", "Vacaciones", "Incapacidades", "Anualidades"], todo.Worksheets.Select(w => w.Name));
        Assert.Equal(6, todo.Worksheet("Todos").LastRowUsed()!.RowNumber());
        Assert.All(todo.Worksheet("Todos").CellsUsed(), x => Assert.False(x.HasFormula));
        Assert.DoesNotContain(todo.Worksheet("Incapacidades").CellsUsed(), x => x.GetString().Contains(Diagnostico));

        using var uno = await Libro("?tipo=Vacaciones");
        Assert.Equal(["Resumen", "Vacaciones"], uno.Worksheets.Select(w => w.Name));
        Assert.Equal(5, uno.Worksheet("Vacaciones").Cell(2, 7).GetDouble());

        foreach (var filtro in new[] { "", "?tipo=Vacaciones", "?tipo=Cese" })
        {
            var b = await c.GetByteArrayAsync($"/personas/{p}/movimientos.pdf{filtro}");
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(b, 0, 4));
        }
        using var vacio = await Libro("?tipo=Cese");
        Assert.Equal(["Resumen", "Todos"], vacio.Worksheets.Select(w => w.Name));
    }

    [Fact]
    public async Task Sin_permiso_de_incapacidades_no_aparecen_en_ninguna_salida()
    {
        var (d, inst, p, _) = await Entorno("mv-sal");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "ver@mv-sal.test", null, ("expediente", "ver"), ("personas", "ver.todas")), inst);
        var h = await Leer(c, $"/personas/{p}/movimientos");
        Assert.DoesNotContain("Incapacidad", h.GetRawText());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/personas/{p}/movimientos.xlsx?tipo=Incapacidad")).StatusCode);
        using var libro = new XLWorkbook(new MemoryStream(await c.GetByteArrayAsync($"/personas/{p}/movimientos.xlsx")));
        Assert.DoesNotContain("Incapacidades", libro.Worksheets.Select(w => w.Name));
    }

    [Fact]
    public async Task Permisos_alcance_y_consulta_propia()
    {
        var (d, inst, p, c) = await Entorno("mv-per");
        var nada = d.Cliente(await d.UsuarioPoblacion(inst, "nada@mv-per.test", null), inst);
        var sinAlcance = d.Cliente(await d.UsuarioPoblacion(inst, "alc@mv-per.test", null, ("expediente", "ver")), inst);
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mv-per.test", p), inst);
        var ajena = await VacSiembra.Persona(d, await d.Institucion("mv-per2"), "mv-per2", null);
        foreach (var f in new[] { "", ".xlsx", ".pdf" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await nada.GetAsync($"/personas/{p}/movimientos{f}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await sinAlcance.GetAsync($"/personas/{p}/movimientos{f}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{ajena}/movimientos{f}")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await nada.GetAsync($"/me/movimientos{f}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await yo.GetAsync($"/me/movimientos{f}")).StatusCode);
        }
        Assert.Contains("Incapacidad", Tipos(await Leer(yo, "/me/movimientos")));
    }
}
