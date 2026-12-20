using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Inc 20 T3: la plaza lleva clase/especialidad/categoria + codigo presupuestario; el snapshot los espeja y el aislamiento por institucion se respeta.</summary>
public class PlazaClasificadaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Cat(long Clase, long Esp, long Categoria);

    private async Task<(DatosTenant D, long Inst, HttpClient Rh)> Armar(string tag)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plz-c-" + tag);
        var rh = await d.Usuario(inst, $"rh@plzc-{tag}.test", false, ("plazas", "ver"), ("plazas", "gestionar"));
        return (d, inst, d.Cliente(rh, inst));
    }

    private static async Task<Cat> Sembrar(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var cat = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = "CS-" + sufijo };
        var clase = new ClasePuesto { InstitucionId = inst, Codigo = "CP-" + sufijo, Nombre = "Profesional", Estrato = "Profesional" };
        db.CategoriasSalariales.Add(cat);
        db.ClasesPuesto.Add(clase);
        await db.SaveChangesAsync();
        var esp = new EspecialidadPuesto { InstitucionId = inst, Codigo = "ES-" + sufijo, Nombre = "Informatica", ClaseDePuestoId = clase.Id };
        db.EspecialidadesPuesto.Add(esp);
        await db.SaveChangesAsync();
        return new Cat(clase.Id, esp.Id, cat.Id);
    }

    private static object Alta(string numero, Cat? c) => new
    {
        numero, clase = "Profesional 1", jornada = "Completa", condicion = "Propiedad", justificacion = "alta", fecha = "2026-01-01",
        claseDePuestoId = c?.Clase, especialidadId = c?.Esp, categoriaSalarialId = c?.Categoria,
        programa = c is null ? null : "PRG-1", subprograma = c is null ? null : "SUB-1", actividad = c is null ? null : "ACT-1",
        subpartida = c is null ? null : "1.01.01", fuenteFinanciamiento = c is null ? null : "FF-001",
    };

    [Fact]
    public async Task Alta_clasificada_persiste_y_el_movimiento_inicial_la_espeja()
    {
        var (d, inst, rh) = await Armar("a");
        var c = await Sembrar(d, inst);

        var r = await rh.PostAsJsonAsync("/plazas", Alta("CL-1", c));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        await using var db = d.Admin();
        var p = await db.Plazas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal((c.Clase, c.Esp, c.Categoria), (p.ClaseDePuestoId!.Value, p.EspecialidadId!.Value, p.CategoriaSalarialId!.Value));
        Assert.Equal(("PRG-1", "SUB-1", "ACT-1", "1.01.01", "FF-001"), (p.Programa, p.Subprograma, p.Actividad, p.Subpartida, p.FuenteFinanciamiento));
        var m = await db.MovimientosPlaza.AsNoTracking().SingleAsync(x => x.PlazaId == id);
        Assert.Equal((c.Clase, c.Esp, c.Categoria), (m.ClaseDePuestoId!.Value, m.EspecialidadId!.Value, m.CategoriaSalarialId!.Value));
        Assert.Equal(("PRG-1", "SUB-1", "ACT-1", "1.01.01", "FF-001"), (m.Programa, m.Subprograma, m.Actividad, m.Subpartida, m.FuenteFinanciamiento));
    }

    [Fact]
    public async Task Movimiento_posterior_captura_el_estado_clasificado()
    {
        var (d, inst, rh) = await Armar("m");
        var c = await Sembrar(d, inst);
        var r = await rh.PostAsJsonAsync("/plazas", Alta("CL-M", null));
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var rec = await rh.PostAsJsonAsync($"/plazas/{id}/reclasificar", new
        {
            clase = "Profesional 2", jornada = "Completa", condicion = "Propiedad", justificacion = "reclasif",
            claseDePuestoId = c.Clase, especialidadId = c.Esp, categoriaSalarialId = c.Categoria, programa = "PRG-9", fuenteFinanciamiento = "FF-9",
        });
        Assert.Equal(HttpStatusCode.OK, rec.StatusCode);

        await using var db = d.Admin();
        var ultimo = await db.MovimientosPlaza.AsNoTracking().Where(x => x.PlazaId == id).OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal((c.Clase, c.Esp, c.Categoria), (ultimo.ClaseDePuestoId!.Value, ultimo.EspecialidadId!.Value, ultimo.CategoriaSalarialId!.Value));
        Assert.Equal(("PRG-9", "FF-9"), (ultimo.Programa, ultimo.FuenteFinanciamiento));
        var p = await db.Plazas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal(c.Clase, p.ClaseDePuestoId);

        // Un movimiento que no trae clasificacion (congelar) conserva la ya asignada en su snapshot.
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "c" })).StatusCode);
        var cong = await db.MovimientosPlaza.AsNoTracking().Where(x => x.PlazaId == id).OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(c.Clase, cong.ClaseDePuestoId);
    }

    [Fact]
    public async Task Catalogo_de_otra_institucion_se_rechaza_y_no_se_persiste()
    {
        var (d, instA, _) = await Armar("xa");
        var (_, instB, rhB) = await Armar("xb");
        var ajeno = await Sembrar(d, instA);
        var propio = await Sembrar(d, instB);

        foreach (var (nombre, cat) in new[]
        {
            ("clase", propio with { Clase = ajeno.Clase }),
            ("especialidad", propio with { Esp = ajeno.Esp }),
            ("categoria", propio with { Categoria = ajeno.Categoria }),
        })
        {
            var r = await rhB.PostAsJsonAsync("/plazas", Alta("X-" + nombre, cat));
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        // id inexistente
        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync("/plazas", Alta("X-nada", propio with { Clase = 999_999_999 }))).StatusCode);

        await using var db = d.Admin();
        Assert.Empty(await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == instB && p.Numero.StartsWith("X-")).ToListAsync());

        // Tambien en un movimiento: se rechaza y la plaza no cambia.
        var ok = await rhB.PostAsJsonAsync("/plazas", Alta("X-ok", propio));
        var id = (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rec = await rhB.PostAsJsonAsync($"/plazas/{id}/reclasificar", new
        {
            clase = "Otra", jornada = "Completa", condicion = "Propiedad", justificacion = "x", claseDePuestoId = ajeno.Clase,
        });
        Assert.Equal(HttpStatusCode.BadRequest, rec.StatusCode);
        var p2 = await db.Plazas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal(propio.Clase, p2.ClaseDePuestoId);
        Assert.Equal("Profesional 1", p2.Clase);
        Assert.Equal(1, await db.MovimientosPlaza.AsNoTracking().CountAsync(x => x.PlazaId == id));
    }

    [Fact]
    public async Task Sin_clasificacion_sigue_funcionando()
    {
        var (d, _, rh) = await Armar("n");
        var r = await rh.PostAsJsonAsync("/plazas", Alta("N-1", null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsJsonAsync($"/plazas/{id}/presupuesto", new { categoriaSalarial = "C2", montoBase = 10m, justificacion = "p" })).StatusCode);

        await using var db = d.Admin();
        var movs = await db.MovimientosPlaza.AsNoTracking().Where(x => x.PlazaId == id).ToListAsync();
        Assert.Equal(2, movs.Count);
        Assert.All(movs, m => { Assert.Null(m.ClaseDePuestoId); Assert.Null(m.Programa); });
    }

    [Fact]
    public async Task Movimiento_parcial_solo_cambia_los_campos_enviados_y_conserva_el_resto()
    {
        var (d, inst, rh) = await Armar("p");
        var c = await Sembrar(d, inst);
        var r = await rh.PostAsJsonAsync("/plazas", Alta("CL-P", c));
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var pr = await rh.PostAsJsonAsync($"/plazas/{id}/presupuesto", new { categoriaSalarial = "C2", montoBase = 5m, justificacion = "p", programa = "PRG-NUEVO" });
        Assert.Equal(HttpStatusCode.OK, pr.StatusCode);
        var rc = await rh.PostAsJsonAsync($"/plazas/{id}/reclasificar", new { clase = "Profesional 2", jornada = "Completa", condicion = "Propiedad", justificacion = "r", actividad = "ACT-NUEVA" });
        Assert.Equal(HttpStatusCode.OK, rc.StatusCode);

        await using var db = d.Admin();
        var p = await db.Plazas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal((c.Clase, c.Esp, c.Categoria), (p.ClaseDePuestoId!.Value, p.EspecialidadId!.Value, p.CategoriaSalarialId!.Value));
        Assert.Equal(("PRG-NUEVO", "SUB-1", "ACT-NUEVA", "1.01.01", "FF-001"), (p.Programa, p.Subprograma, p.Actividad, p.Subpartida, p.FuenteFinanciamiento));

        var movs = await db.MovimientosPlaza.AsNoTracking().Where(x => x.PlazaId == id).OrderBy(x => x.Id).ToListAsync();
        var m1 = movs[1]; // presupuesto: programa nuevo, resto conservado
        Assert.Equal((c.Clase, c.Esp, c.Categoria), (m1.ClaseDePuestoId!.Value, m1.EspecialidadId!.Value, m1.CategoriaSalarialId!.Value));
        Assert.Equal(("PRG-NUEVO", "SUB-1", "ACT-1", "1.01.01", "FF-001"), (m1.Programa, m1.Subprograma, m1.Actividad, m1.Subpartida, m1.FuenteFinanciamiento));
        var m2 = movs[2];
        Assert.Equal(("PRG-NUEVO", "ACT-NUEVA"), (m2.Programa, m2.Actividad));
        Assert.Equal(c.Clase, m2.ClaseDePuestoId);
    }

    [Fact]
    public async Task Ids_inexistentes_y_ajenos_se_rechazan_en_alta_y_en_movimiento()
    {
        var (d, instA, _) = await Armar("ia");
        var (_, instB, rhB) = await Armar("ib");
        var ajeno = await Sembrar(d, instA);
        var propio = await Sembrar(d, instB);

        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync("/plazas", Alta("I-esp", propio with { Esp = 999_999_999 }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync("/plazas", Alta("I-cat", propio with { Categoria = 999_999_999 }))).StatusCode);

        var ok = await rhB.PostAsJsonAsync("/plazas", Alta("I-ok", propio));
        var id = (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync($"/plazas/{id}/reclasificar", new { clase = "X", jornada = "Completa", condicion = "Propiedad", justificacion = "x", especialidadId = ajeno.Esp })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync($"/plazas/{id}/reclasificar", new { clase = "X", jornada = "Completa", condicion = "Propiedad", justificacion = "x", categoriaSalarialId = ajeno.Categoria })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await rhB.PostAsJsonAsync($"/plazas/{id}/presupuesto", new { justificacion = "x", claseDePuestoId = 999_999_999L })).StatusCode);

        await using var db = d.Admin();
        var p = await db.Plazas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal((propio.Clase, propio.Esp, propio.Categoria), (p.ClaseDePuestoId!.Value, p.EspecialidadId!.Value, p.CategoriaSalarialId!.Value));
        Assert.Equal(1, await db.MovimientosPlaza.AsNoTracking().CountAsync(x => x.PlazaId == id));
    }
}
