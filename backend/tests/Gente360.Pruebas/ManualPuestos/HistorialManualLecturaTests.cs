using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.ManualPuestos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Lectura del historial inmutable del Manual de Puestos: lista, detalle (solo campos modificados) y PDF (RQ 08-08).</summary>
public class HistorialManualLecturaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Mundo(DatosTenant D, long Inst, long Clase, HttpClient Cliente, long Usuario);

    private static DescripcionPuesto Desc(long inst, long clase, int v, EstadoDescripcionPuesto e, long grado, long creador) => new()
    {
        InstitucionId = inst, ClasePuestoId = clase, Version = v, Estado = e, CodigoClase = "c", Proposito = "p" + v,
        ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a", IndependenciaFuncional = "if",
        MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = grado, Categoria = "Profesional", PolizaFidelidad = false,
        CreadoPor = creador, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"u@{codigo}.test");
        long clase;
        await using (var db = d.Admin())
        {
            var c = new ClasePuesto { InstitucionId = inst, Codigo = "c", Nombre = "Profesional 1" };
            var g = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = "Lic", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.ClasesPuesto.Add(c); db.CatalogoGradosAcademicos.Add(g);
            await db.SaveChangesAsync();
            clase = c.Id;
            var v1 = Desc(inst, clase, 1, EstadoDescripcionPuesto.Inhabilitada, g.Id, u);
            var v2 = Desc(inst, clase, 2, EstadoDescripcionPuesto.Vigente, g.Id, u);
            var v3 = Desc(inst, clase, 3, EstadoDescripcionPuesto.Rechazado, g.Id, u);
            db.DescripcionesPuesto.AddRange(v1, v2, v3);
            await db.SaveChangesAsync();
            db.HistorialesManualPuesto.Add(new HistorialManualPuesto
            {
                InstitucionId = inst, ClasePuestoId = clase, Numero = 1, DescripcionPuestoId = v1.Id, Fecha = DateTimeOffset.UtcNow.AddDays(-2), UsuarioId = u, Accion = "Aprobada",
                Cambios = [new() { InstitucionId = inst, Campo = "Proposito", ValorAnterior = null, ValorNuevo = "p1" }],
            });
            db.HistorialesManualPuesto.Add(new HistorialManualPuesto
            {
                InstitucionId = inst, ClasePuestoId = clase, Numero = 2, DescripcionPuestoId = v2.Id, Fecha = DateTimeOffset.UtcNow.AddDays(-1), UsuarioId = u, Accion = "Aprobada",
                Cambios = [new() { InstitucionId = inst, Campo = "Proposito", ValorAnterior = "p1", ValorNuevo = "p2" }],
            });
            // Entrada de una version que no llego a Vigente/Inhabilitada: no debe figurar.
            db.HistorialesManualPuesto.Add(new HistorialManualPuesto
            {
                InstitucionId = inst, ClasePuestoId = clase, Numero = 3, DescripcionPuestoId = v3.Id, Fecha = DateTimeOffset.UtcNow, UsuarioId = u, Accion = "Aprobada",
            });
            await db.SaveChangesAsync();
        }
        return new Mundo(d, inst, clase, d.Cliente(u, inst), u);
    }

    [Fact]
    public async Task Lista_devuelve_solo_Vigente_e_Inhabilitada_ordenadas_con_nombre_de_usuario()
    {
        var m = await Armar("hl-lista");
        var r = await m.Cliente.GetAsync($"/manual-puestos/clases/{m.Clase}/historial");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        Assert.Equal(new[] { 2, 1 }, j.EnumerateArray().Select(x => x.GetProperty("numero").GetInt32()).ToArray());
        Assert.Equal("Aprobada", j[0].GetProperty("accion").GetString());
        Assert.False(string.IsNullOrEmpty(j[0].GetProperty("usuario").GetString()));
    }

    [Fact]
    public async Task Lista_filtra_por_texto_y_esta_aislada_por_institucion()
    {
        var m = await Armar("hl-fil");
        var otro = await Armar("hl-fil2");
        var r = await m.Cliente.GetAsync($"/manual-puestos/clases/{m.Clase}/historial?q=zzz-no-existe");
        Assert.Empty((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        // La clase de otra institucion no es visible (RLS): lista vacia o 404, nunca sus filas.
        var x = await m.Cliente.GetAsync($"/manual-puestos/clases/{otro.Clase}/historial");
        if (x.StatusCode == HttpStatusCode.OK)
            Assert.Empty((await x.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        else Assert.Equal(HttpStatusCode.NotFound, x.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Cliente.GetAsync($"/manual-puestos/historial/2?claseId={otro.Clase}")).StatusCode);
    }

    [Fact]
    public async Task Detalle_devuelve_solo_los_campos_modificados()
    {
        var m = await Armar("hl-det");
        var r = await m.Cliente.GetAsync($"/manual-puestos/historial/2?claseId={m.Clase}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, j.GetProperty("numero").GetInt32());
        var c = j.GetProperty("cambios");
        Assert.Equal(1, c.GetArrayLength());
        Assert.Equal("Proposito", c[0].GetProperty("campo").GetString());
        Assert.Equal("p1", c[0].GetProperty("valorAnterior").GetString());
        Assert.Equal("p2", c[0].GetProperty("valorNuevo").GetString());
    }

    [Fact]
    public async Task Detalle_de_version_rechazada_o_inexistente_es_404()
    {
        var m = await Armar("hl-404");
        Assert.Equal(HttpStatusCode.NotFound, (await m.Cliente.GetAsync($"/manual-puestos/historial/3?claseId={m.Clase}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Cliente.GetAsync($"/manual-puestos/historial/99?claseId={m.Clase}")).StatusCode);
    }

    [Fact]
    public async Task Pdf_responde_application_pdf_con_contenido()
    {
        var m = await Armar("hl-pdf");
        var r = await m.Cliente.GetAsync($"/manual-puestos/historial/2/pdf?claseId={m.Clase}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType!.MediaType);
        var b = await r.Content.ReadAsByteArrayAsync();
        Assert.True(b.Length > 500);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(b, 0, 4));
    }

    [Fact]
    public async Task El_historial_es_inmutable_no_hay_rutas_de_escritura()
    {
        var m = await Armar("hl-inm");
        foreach (var verbo in new[] { HttpMethod.Put, HttpMethod.Delete, HttpMethod.Post, HttpMethod.Patch })
        {
            var r = await m.Cliente.SendAsync(new HttpRequestMessage(verbo, $"/manual-puestos/historial/2?claseId={m.Clase}"));
            Assert.True(r.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound, $"{verbo}: {r.StatusCode}");
        }
    }
}
