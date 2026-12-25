using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.ManualPuestos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Catalogo de grados academicos del Manual de Puestos (RQ 08-02): CRUD, validacion, baja logica y RLS.</summary>
public class CatalogoGradoAcademicoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/manual-puestos/catalogo-grados";

    private async Task<(HttpClient c, long inst)> Editor(string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"ed@{codigo}.test", permisos: ("catalogos", "editar"));
        return (datos.Cliente(u, inst), inst);
    }

    [Fact]
    public async Task Crud_completo_con_baja_logica()
    {
        var (c, _) = await Editor("cga-crud");
        var r = await c.PostAsJsonAsync(Ruta, new { nombre = "Licenciatura", tipoCategoria = "Profesional" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = creado.GetProperty("id").GetInt64();
        Assert.Equal("Profesional", creado.GetProperty("tipoCategoria").GetString());
        Assert.True(creado.GetProperty("activo").GetBoolean());

        var lista = await c.GetFromJsonAsync<List<JsonElement>>(Ruta);
        Assert.Contains(lista!, x => x.GetProperty("id").GetInt64() == id);

        var put = await c.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Licenciatura 2", tipoCategoria = "NoProfesional" });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var editado = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("NoProfesional", editado.GetProperty("tipoCategoria").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"{Ruta}/{id}")).StatusCode);
        var tras = await c.GetFromJsonAsync<JsonElement>($"{Ruta}/{id}");
        Assert.False(tras.GetProperty("activo").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"{Ruta}/999999")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Otro")]
    [InlineData(null)]
    public async Task TipoCategoria_invalido_da_400(string? tipo)
    {
        var (c, _) = await Editor("cga-enum-" + (tipo ?? "nulo") + tipo?.Length);
        var r = await c.PostAsJsonAsync(Ruta, new { nombre = "X", tipoCategoria = tipo });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Nombre_vacio_da_400_y_duplicado_da_409()
    {
        var (c, _) = await Editor("cga-nombre");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Ruta, new { nombre = " ", tipoCategoria = "Profesional" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, new { nombre = "Maestria", tipoCategoria = "Profesional" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, new { nombre = "Maestria", tipoCategoria = "Profesional" })).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_de_escritura_da_403_pero_lee()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cga-403");
        var u = await datos.Usuario(inst, "lector@cga-403.test");
        var c = datos.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(Ruta, new { nombre = "X", tipoCategoria = "Profesional" })).StatusCode);
    }

    [Fact]
    public async Task Rls_aisla_el_catalogo_entre_instituciones()
    {
        var (ca, _) = await Editor("cga-rls-a");
        var (cb, _) = await Editor("cga-rls-b");
        var r = await ca.PostAsJsonAsync(Ruta, new { nombre = "Solo A", tipoCategoria = "Profesional" });
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var listaB = await cb.GetFromJsonAsync<List<JsonElement>>(Ruta);
        Assert.DoesNotContain(listaB!, x => x.GetProperty("id").GetInt64() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.DeleteAsync($"{Ruta}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Rls_a_nivel_de_tabla_con_el_rol_de_la_app()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cga-tab-a");
        var b = await d.Institucion("cga-tab-b");
        await using (var db = d.Admin())
        {
            db.CatalogoGradosAcademicos.AddRange(
                new CatalogoGradoAcademico { InstitucionId = a, Nombre = "A", TipoCategoria = TipoCategoriaGrado.Profesional },
                new CatalogoGradoAcademico { InstitucionId = b, Nombre = "B", TipoCategoria = TipoCategoriaGrado.NoProfesional });
            await db.SaveChangesAsync();
        }
        foreach (var inst in new[] { a, b })
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            {
                set.Parameters.AddWithValue("i", inst.ToString());
                await set.ExecuteScalarAsync();
            }
            await using var cmd = new NpgsqlCommand("SELECT count(*)::int FROM catalogo_grado_academico", cn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task Descripcion_no_puede_apuntar_a_un_grado_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cga-fk-a");
        var b = await d.Institucion("cga-fk-b");
        long claseA, gradoB;
        await using (var db = d.Admin())
        {
            var cl = new Gente360.Dominio.Catalogos.ClasePuesto { InstitucionId = a, Codigo = "FK1", Nombre = "FK1" };
            var gr = new CatalogoGradoAcademico { InstitucionId = b, Nombre = "B", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.ClasesPuesto.Add(cl); db.CatalogoGradosAcademicos.Add(gr);
            await db.SaveChangesAsync();
            claseA = cl.Id; gradoB = gr.Id;
        }
        await using var db2 = d.Admin();
        db2.DescripcionesPuesto.Add(new DescripcionPuesto
        {
            InstitucionId = a, ClasePuestoId = claseA, Version = 1, CodigoClase = "FK1", Proposito = "p", ResultadosEsperados = "r",
            ImpactoGestion = "i", RelacionesTrabajo = "t", ActivosEquipoMateriales = "a", IndependenciaFuncional = "f",
            MedioAmbiente = "m", PersonalACargo = "0", CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
            CatalogoGradoAcademicoId = gradoB,
        });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
        Assert.True(ex.InnerException is PostgresException { SqlState: "23503" });
    }
}
