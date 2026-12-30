using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Clasificacion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Inc 20 T4: importador CSV de la Relacion de Puestos (upsert idempotente, errores por fila, guarda anti-inyeccion).</summary>
public class ImportadorRelacionPuestosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Cab = "codigo_clase,nombre_clase,estrato,regimen,codigo_especialidad,nombre_especialidad,codigo_categoria,nivel_salarial,salario_base,numero_plaza,jornada,condicion,programa,subpartida";

    private async Task<(DatosTenant D, long Inst, HttpClient C)> Armar(string tag, bool? escala = null)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("imp-" + tag);
        var u = await d.Usuario(inst, $"ed@imp-{tag}.test", permisos: ("catalogos", "editar"));
        return (d, inst, escala is { } e ? EscalasAprobadasFalsas.Cliente(pg, u, inst, e) : d.Cliente(u, inst));
    }

    private static async Task<JsonElement> Importar(HttpClient c, string csv)
    {
        using var f = new MultipartFormDataContent();
        f.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "archivo", "relacion.csv");
        var r = await c.PostAsync("/catalogos/importar", f);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string Csv(params string[] filas) => Cab + "\r\n" + string.Join("\r\n", filas) + "\r\n";

    [Fact]
    public void LectorCsv_maneja_comillas_comas_y_saltos()
    {
        var filas = LectorCsv.Leer("a,\"b,c\",\"d\"\"e\"\r\nx,y,z\n\"l1\nl2\",,\n").ToList();
        Assert.Equal(3, filas.Count);
        Assert.Equal(new[] { "a", "b,c", "d\"e" }, filas[0]);
        Assert.Equal(new[] { "x", "y", "z" }, filas[1]);
        Assert.Equal(new[] { "l1\nl2", "", "" }, filas[2]);
    }

    [Fact]
    public async Task Csv_valido_crea_catalogos_y_plazas()
    {
        var (d, inst, c) = await Armar("ok");
        var r = await Importar(c, Csv(
            "PRO1,Profesional 1,Profesional,ServicioCivil,INF,Informatica,CAT1,N1,500000,P-001,Completa,Propiedad,PRG-1,1.01.01",
            "PRO1,Profesional 1,Profesional,ServicioCivil,INF,Informatica,CAT1,N1,500000,P-002,Completa,Interino,PRG-1,1.01.01"));
        Assert.Empty(r.GetProperty("errores").EnumerateArray());
        Assert.Equal(2, r.GetProperty("creados").GetInt32());
        Assert.Equal(0, r.GetProperty("actualizados").GetInt32());

        await using var db = d.Admin();
        Assert.Equal(1, await db.ClasesPuesto.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, await db.EspecialidadesPuesto.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, await db.CategoriasSalariales.CountAsync(x => x.InstitucionId == inst));
        var p = await db.Plazas.AsNoTracking().SingleAsync(x => x.InstitucionId == inst && x.Numero == "P-001");
        Assert.NotNull(p.ClaseDePuestoId);
        Assert.NotNull(p.EspecialidadId);
        Assert.NotNull(p.CategoriaSalarialId);
        Assert.Equal("PRG-1", p.Programa);
        Assert.Equal(2, await db.Plazas.CountAsync(x => x.InstitucionId == inst));
    }

    [Fact]
    public async Task Reimportar_es_idempotente()
    {
        var (d, inst, c) = await Armar("idem");
        var csv = Csv("PRO1,Profesional 1,Profesional,ServicioCivil,INF,Informatica,CAT1,N1,500000,P-001,Completa,Propiedad,PRG-1,1.01.01");
        await Importar(c, csv);
        var r = await Importar(c, csv.Replace("Profesional 1", "Profesional Uno"));
        Assert.Empty(r.GetProperty("errores").EnumerateArray());
        Assert.Equal(0, r.GetProperty("creados").GetInt32());
        Assert.Equal(1, r.GetProperty("actualizados").GetInt32());

        await using var db = d.Admin();
        Assert.Equal(1, await db.ClasesPuesto.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, await db.CategoriasSalariales.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, await db.Plazas.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal("Profesional Uno", (await db.ClasesPuesto.AsNoTracking().SingleAsync(x => x.InstitucionId == inst)).Nombre);
    }

    [Fact]
    public async Task Fila_invalida_no_aborta_el_lote()
    {
        var (d, inst, c) = await Armar("err");
        var r = await Importar(c, Csv(
            "PRO1,Profesional 1,Profesional,ServicioCivil,,,CAT1,N1,500000,P-001,Completa,Propiedad,,",
            "NOEXISTE,,,,,,,,,P-002,Completa,Propiedad,,",
            "PRO1,Profesional 1,Profesional,ServicioCivil,,,CAT1,N1,500000,P-003,Completa,Propiedad,,"));
        var errores = r.GetProperty("errores").EnumerateArray().ToList();
        Assert.Single(errores);
        Assert.Equal(2, errores[0].GetProperty("fila").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(errores[0].GetProperty("mensaje").GetString()));
        Assert.Equal(2, r.GetProperty("creados").GetInt32());

        await using var db = d.Admin();
        Assert.Equal(new[] { "P-001", "P-003" }, await db.Plazas.Where(x => x.InstitucionId == inst).OrderBy(x => x.Numero).Select(x => x.Numero).ToArrayAsync());
    }

    [Theory]
    [InlineData("=CMD()")]
    [InlineData("+1+1")]
    [InlineData("-2+3")]
    [InlineData("@SUM(A1)")]
    public async Task Prefijo_de_formula_se_rechaza_y_no_se_almacena(string celda)
    {
        var (d, inst, c) = await Armar("inj" + (int)celda[0]);
        var r = await Importar(c, Csv(
            $"PRO1,{celda},Profesional,ServicioCivil,,,,,,,,,,",
            "PRO2,Profesional 2,Profesional,ServicioCivil,,,,,,,,,,"));
        var errores = r.GetProperty("errores").EnumerateArray().ToList();
        Assert.Single(errores);
        Assert.Equal(1, errores[0].GetProperty("fila").GetInt32());
        Assert.DoesNotContain(celda, errores[0].GetProperty("mensaje").GetString());

        await using var db = d.Admin();
        var clases = await db.ClasesPuesto.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
        Assert.Single(clases);
        Assert.Equal("PRO2", clases[0].Codigo);
    }

    [Fact]
    public async Task Celda_con_salto_de_linea_inicial_y_formula_se_rechaza()
    {
        var (d, inst, c) = await Armar("injnl");
        var r = await Importar(c, Csv(
            "PRO1,\"\n=x\",Profesional,ServicioCivil,,,,,,,,,,",
            "PRO2,Profesional 2,Profesional,ServicioCivil,,,,,,,,,,"));
        var errores = r.GetProperty("errores").EnumerateArray().ToList();
        Assert.Single(errores);
        Assert.DoesNotContain("=x", errores[0].GetProperty("mensaje").GetString());

        await using var db = d.Admin();
        var clases = await db.ClasesPuesto.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
        Assert.Single(clases);
        Assert.Equal("PRO2", clases[0].Codigo);
    }

    [Theory]
    [InlineData(true, 500000)]
    [InlineData(false, 600000)]
    public async Task El_importador_respeta_la_escala_aprobada_al_escribir_salario_base(bool hayEscala, int esperado)
    {
        var (d, inst, c) = await Armar("esc" + hayEscala, hayEscala);
        var fila = "PRO1,Profesional 1,Profesional,ServicioCivil,,,CAT1,N1,{0},,,,,";
        await Importar(c, Csv(string.Format(fila, 500000)));   // crea la categoria: el monto se escribe siempre
        await Importar(c, Csv(string.Format(fila, 600000)));   // la categoria ya existe

        await using var db = d.Admin();
        var cat = await db.CategoriasSalariales.AsNoTracking().SingleAsync(x => x.InstitucionId == inst && x.CodigoCategoria == "CAT1");
        Assert.Equal(esperado, cat.SalarioBase);
    }
}
