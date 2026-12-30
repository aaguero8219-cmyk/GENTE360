using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Plazas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>
/// Inc 30 §6.7: manual de puestos especifico por plaza. Sin fila hasta el primer guardado, diferencia por id, orden por tipo,
/// marca Finalizado, concurrencia y RLS. HTTP real contra Postgres con el rol de la app.
/// </summary>
public class ManualEspecificoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Mundo(DatosTenant D, long Inst, long Clase, long Plaza, long Grado, HttpClient Gestor, HttpClient Lector);

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private static async Task<long> NuevaPlaza(DatosTenant d, long inst, string numero, long? clase)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            ClaseDePuestoId = clase, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> NuevoGrado(DatosTenant d, long inst, string nombre, bool activo = true)
    {
        await using var db = d.Admin();
        var g = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = nombre, TipoCategoria = TipoCategoriaGrado.Profesional, Activo = activo };
        db.CatalogoGradosAcademicos.Add(g);
        await db.SaveChangesAsync();
        return g.Id;
    }

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long clase;
        await using (var db = d.Admin())
        {
            var x = new ClasePuesto { InstitucionId = inst, Codigo = "CL-" + codigo, Nombre = "Profesional " + codigo };
            db.ClasesPuesto.Add(x);
            await db.SaveChangesAsync();
            clase = x.Id;
        }
        var plaza = await NuevaPlaza(d, inst, "P-" + codigo, clase);
        var grado = await NuevoGrado(d, inst, "Licenciatura " + codigo);
        var g = await d.Usuario(inst, $"g@{codigo}.test", false, ("manual-puestos", "ver"), ("manual-puestos", "gestionar"));
        var l = await d.Usuario(inst, $"l@{codigo}.test", false, ("manual-puestos", "ver"));
        return new Mundo(d, inst, clase, plaza, grado, d.Cliente(g, inst), d.Cliente(l, inst));
    }

    private static string Url(long plaza, string sufijo = "") => $"/manual-puestos/puestos/{plaza}/especifico{sufijo}";

    private static object L(string tipo, string? texto, long? id = null, long? grado = null) => new { id, tipo, gradoAcademicoId = grado, texto };

    private static Task<HttpResponseMessage> Put(HttpClient c, long plaza, object[]? requisitos, bool colegio = false) =>
        c.PutAsJsonAsync(Url(plaza), requisitos is null ? (object)new { colegioProfesional = colegio } : new { colegioProfesional = colegio, requisitos });

    private static async Task<JsonElement> Leer(HttpClient c, long plaza)
    {
        var r = await c.GetAsync(Url(plaza));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static List<JsonElement> Reqs(JsonElement e) => e.GetProperty("requisitos").EnumerateArray().ToList();

    private async Task<long> ContarManuales(long inst, long plaza)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM public.manual_puesto_especifico WHERE plaza_id = @p", cn);
        cmd.Parameters.AddWithValue("p", plaza);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task sin_guardar_devuelve_vacio_con_datos_del_puesto()
    {
        var m = await Preparar("me-vacio");
        var e = await Leer(m.Lector, m.Plaza);
        Assert.Equal(m.Plaza, e.GetProperty("puesto").GetProperty("plazaId").GetInt64());
        Assert.False(e.GetProperty("colegioProfesional").GetBoolean());
        Assert.False(e.GetProperty("finalizado").GetBoolean());
        Assert.Empty(Reqs(e));
        Assert.Equal(0, await ContarManuales(m.Inst, m.Plaza)); // GET no materializa
    }

    [Fact]
    public async Task guardar_crea_y_devuelve_en_orden()
    {
        var m = await Preparar("me-orden");
        var r = await Put(m.Gestor, m.Plaza, [
            L("Otro", "otro 1"), L("Experiencia", "exp A"), L("Academico", "Informatica", grado: m.Grado),
            L("Experiencia", "exp B"), L("Capacitacion", "cap 1"), L("Legal", "ley 1"), L("Experiencia", "exp C"),
        ], colegio: true);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(1, await ContarManuales(m.Inst, m.Plaza));

        var e = await Leer(m.Gestor, m.Plaza);
        Assert.True(e.GetProperty("colegioProfesional").GetBoolean());
        var rs = Reqs(e);
        Assert.Equal(["Academico", "Experiencia", "Experiencia", "Experiencia", "Capacitacion", "Legal", "Otro"],
            rs.Select(x => x.GetProperty("tipo").GetString()!).ToArray());
        Assert.Equal(["exp A", "exp B", "exp C"], rs.Where(x => x.GetProperty("tipo").GetString() == "Experiencia").Select(x => x.GetProperty("texto").GetString()!).ToArray());
        Assert.Equal([0, 1, 2], rs.Where(x => x.GetProperty("tipo").GetString() == "Experiencia").Select(x => x.GetProperty("orden").GetInt32()).ToArray());
        var ac = rs[0];
        Assert.Equal(m.Grado, ac.GetProperty("gradoAcademicoId").GetInt64());
        Assert.StartsWith("Licenciatura", ac.GetProperty("gradoAcademico").GetString());
        Assert.Equal("Informatica", ac.GetProperty("texto").GetString());

        await using var db = m.D.Admin();
        var b = await db.Bitacora.SingleAsync(x => x.InstitucionId == m.Inst && x.Accion == "manual_especifico_guardado");
        Assert.Contains(m.Plaza.ToString(), b.ValorAnterior);
        Assert.DoesNotContain("exp A", b.ValorAnterior);
    }

    [Fact]
    public async Task guardar_conserva_ids_de_lineas_existentes()
    {
        var m = await Preparar("me-ids");
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Experiencia", "uno"), L("Experiencia", "dos"), L("Legal", "ley")])).StatusCode);
        var antes = Reqs(await Leer(m.Gestor, m.Plaza));
        var dos = antes.Single(x => x.GetProperty("texto").GetString() == "dos").GetProperty("id").GetInt64();
        var uno = antes.Single(x => x.GetProperty("texto").GetString() == "uno").GetProperty("id").GetInt64();
        var ley = antes.Single(x => x.GetProperty("texto").GetString() == "ley").GetProperty("id").GetInt64();

        // Reordena (dos antes que uno), edita el texto de uno, agrega una nueva; la ley queda igual.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza,
            [L("Experiencia", "dos", dos), L("Experiencia", "uno editado", uno), L("Experiencia", "tres"), L("Legal", "ley", ley)])).StatusCode);
        var despues = Reqs(await Leer(m.Gestor, m.Plaza));
        var exp = despues.Where(x => x.GetProperty("tipo").GetString() == "Experiencia").ToList();
        Assert.Equal(["dos", "uno editado", "tres"], exp.Select(x => x.GetProperty("texto").GetString()!).ToArray());
        Assert.Equal(dos, exp[0].GetProperty("id").GetInt64());
        Assert.Equal(uno, exp[1].GetProperty("id").GetInt64());
        Assert.Equal(ley, despues.Single(x => x.GetProperty("tipo").GetString() == "Legal").GetProperty("id").GetInt64());
        Assert.Equal(1, await ContarManuales(m.Inst, m.Plaza));
    }

    [Fact]
    public async Task linea_ausente_se_borra()
    {
        var m = await Preparar("me-borra");
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Experiencia", "uno"), L("Otro", "dos")])).StatusCode);
        var otro = Reqs(await Leer(m.Gestor, m.Plaza)).Single(x => x.GetProperty("tipo").GetString() == "Otro").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Otro", "dos", otro)])).StatusCode);
        var rs = Reqs(await Leer(m.Gestor, m.Plaza));
        Assert.Single(rs);
        Assert.Equal(otro, rs[0].GetProperty("id").GetInt64());
        // Arreglo vacio borra todo pero el manual sigue.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [])).StatusCode);
        Assert.Empty(Reqs(await Leer(m.Gestor, m.Plaza)));
    }

    [Fact]
    public async Task id_ajeno_400()
    {
        var a = await Preparar("me-aj-a");
        var b = await Preparar("me-aj-b");
        var otraPlaza = await NuevaPlaza(a.D, a.Inst, "P2-me-aj", a.Clase);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(a.Gestor, a.Plaza, [L("Experiencia", "de A")])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(a.Gestor, otraPlaza, [L("Experiencia", "de A2")])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(b.Gestor, b.Plaza, [L("Experiencia", "de B")])).StatusCode);
        var idA = Reqs(await Leer(a.Gestor, a.Plaza))[0].GetProperty("id").GetInt64();
        var idB = Reqs(await Leer(b.Gestor, b.Plaza))[0].GetProperty("id").GetInt64();

        // Id de otra plaza de la misma institucion, de otra institucion, e inexistente: 400 y nada cambia.
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, otraPlaza, [L("Experiencia", "x", idA)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Experiencia", "x", idB)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Experiencia", "x", long.MaxValue - 9)])).StatusCode);
        Assert.Equal("de A", Reqs(await Leer(a.Gestor, a.Plaza)).Single().GetProperty("texto").GetString());
        Assert.Equal("de A2", Reqs(await Leer(a.Gestor, otraPlaza)).Single().GetProperty("texto").GetString());
        Assert.Equal("de B", Reqs(await Leer(b.Gestor, b.Plaza)).Single().GetProperty("texto").GetString());
        // Un id existente no puede cambiar de tipo.
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Legal", "x", idA)])).StatusCode);
        // Con id sobre una plaza sin manual guardado.
        var vacia = await NuevaPlaza(a.D, a.Inst, "P3-me-aj", a.Clase);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, vacia, [L("Experiencia", "x", idA)])).StatusCode);
        Assert.Equal(0, await ContarManuales(a.Inst, vacia));
    }

    [Fact]
    public async Task academico_exige_grado_valido()
    {
        var a = await Preparar("me-grad-a");
        var b = await Preparar("me-grad-b");
        var inactivo = await NuevoGrado(a.D, a.Inst, "Inactivo", activo: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Academico", "enf")])).StatusCode); // sin grado
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Academico", "enf", grado: inactivo)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Academico", "enf", grado: b.Grado)])).StatusCode); // de otra institucion
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Academico", "enf", grado: long.MaxValue - 4)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Gestor, a.Plaza, [L("Experiencia", "x", grado: a.Grado)])).StatusCode); // grado en otro tipo
        Assert.Equal(0, await ContarManuales(a.Inst, a.Plaza));
        // Enfasis vacio es valido en Academico.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(a.Gestor, a.Plaza, [L("Academico", "", grado: a.Grado)])).StatusCode);
        Assert.Equal("", Reqs(await Leer(a.Gestor, a.Plaza)).Single().GetProperty("texto").GetString());
    }

    [Fact]
    public async Task texto_vacio_400()
    {
        var m = await Preparar("me-txt");
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, null)).StatusCode); // requisitos ausente
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("Experiencia", "  ")])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("Otro", null)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("Legal", new string('x', 1001))])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("Inventado", "x")])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("1", "x")])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza,
            Enumerable.Range(0, 101).Select(i => L("Otro", "l" + i)).ToArray())).StatusCode); // mas de 100 por tipo
        Assert.Equal(0, await ContarManuales(m.Inst, m.Plaza));
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza,
            [.. Enumerable.Range(0, 100).Select(i => L("Otro", "l" + i)), L("Legal", new string('x', 1000))])).StatusCode);
    }

    [Fact]
    public async Task finalizado_no_se_edita_409()
    {
        var m = await Preparar("me-fin");
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Otro", "uno")])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await m.Gestor.PostAsync(Url(m.Plaza, "/finalizar"), null)).StatusCode);
        var e = await Leer(m.Gestor, m.Plaza);
        Assert.True(e.GetProperty("finalizado").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, [L("Otro", "dos")], colegio: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Gestor.PostAsync(Url(m.Plaza, "/finalizar"), null)).StatusCode);
        var despues = await Leer(m.Gestor, m.Plaza);
        Assert.False(despues.GetProperty("colegioProfesional").GetBoolean());
        Assert.Equal("uno", Reqs(despues).Single().GetProperty("texto").GetString());
        await using var db = m.D.Admin();
        var man = await db.ManualesPuestoEspecifico.SingleAsync(x => x.PlazaId == m.Plaza);
        Assert.NotNull(man.FinalizadoPor);
        Assert.NotNull(man.FechaFinalizado);
        Assert.Equal(1, await db.Bitacora.CountAsync(x => x.InstitucionId == m.Inst && x.Accion == "manual_especifico_finalizado"));
    }

    [Fact]
    public async Task finalizar_sin_manual_lo_crea_y_reabrir_permite_editar()
    {
        var m = await Preparar("me-reab");
        Assert.Equal(HttpStatusCode.Conflict, (await m.Gestor.PostAsync(Url(m.Plaza, "/reabrir"), null)).StatusCode); // sin fila: ya esta en edicion
        Assert.Equal(0, await ContarManuales(m.Inst, m.Plaza));
        Assert.Equal(HttpStatusCode.NoContent, (await m.Gestor.PostAsync(Url(m.Plaza, "/finalizar"), null)).StatusCode);
        Assert.Equal(1, await ContarManuales(m.Inst, m.Plaza));
        Assert.True((await Leer(m.Gestor, m.Plaza)).GetProperty("finalizado").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, [L("Otro", "x")])).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await m.Gestor.PostAsync(Url(m.Plaza, "/reabrir"), null)).StatusCode);
        Assert.False((await Leer(m.Gestor, m.Plaza)).GetProperty("finalizado").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await m.Gestor.PostAsync(Url(m.Plaza, "/reabrir"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Otro", "x")])).StatusCode);

        await using var db = m.D.Admin();
        var man = await db.ManualesPuestoEspecifico.SingleAsync(x => x.PlazaId == m.Plaza);
        Assert.Null(man.FinalizadoPor);
        Assert.Null(man.FechaFinalizado);
        Assert.Equal(1, await db.Bitacora.CountAsync(x => x.InstitucionId == m.Inst && x.Accion == "manual_especifico_reabierto"));
    }

    [Fact]
    public async Task guardados_concurrentes_no_duplican_el_manual()
    {
        var m = await Preparar("me-conc");
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Put(m.Gestor, m.Plaza, [L("Otro", "c" + i)])));
        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Equal(1, await ContarManuales(m.Inst, m.Plaza));
        Assert.Single(Reqs(await Leer(m.Gestor, m.Plaza)));
    }

    [Fact]
    public async Task rls_en_manual_y_requisitos()
    {
        var a = await Preparar("me-rls-a");
        var b = await Preparar("me-rls-b");
        Assert.Equal(HttpStatusCode.NoContent, (await Put(a.Gestor, a.Plaza, [L("Otro", "x")])).StatusCode);
        await using (var cn = await ConexionApp(b.Inst))
        {
            foreach (var tabla in new[] { "manual_puesto_especifico", "requisito_puesto_especifico" })
            {
                await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM public.{tabla} WHERE institucion_id = @i", cn);
                cmd.Parameters.AddWithValue("i", a.Inst);
                Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
            }
        }
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO public.manual_puesto_especifico (institucion_id, plaza_id, colegio_profesional, finalizado, fecha_actualizacion) VALUES (@i, @p, false, false, now())", cn))
        {
            cmd.Parameters.AddWithValue("i", a.Inst);
            cmd.Parameters.AddWithValue("p", a.Plaza);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [Fact]
    public async Task solo_ver_403()
    {
        var m = await Preparar("me-403");
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(m.Lector, m.Plaza, [L("Otro", "x")])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Lector.PostAsync(Url(m.Plaza, "/finalizar"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Lector.PostAsync(Url(m.Plaza, "/reabrir"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Lector.GetAsync(Url(m.Plaza))).StatusCode);
        Assert.Equal(0, await ContarManuales(m.Inst, m.Plaza));
    }

    [Fact]
    public async Task otra_institucion_404()
    {
        var a = await Preparar("me-404-a");
        var b = await Preparar("me-404-b");
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(a.Plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b.Gestor, a.Plaza, [L("Otro", "x")])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.PostAsync(Url(a.Plaza, "/finalizar"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.PostAsync(Url(a.Plaza, "/reabrir"), null)).StatusCode);
        var sinClase = await NuevaPlaza(b.D, b.Inst, "SC-me-404", null);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(sinClase))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b.Gestor, sinClase, [L("Otro", "x")])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(long.MaxValue - 3))).StatusCode);
        Assert.Equal(0, await ContarManuales(a.Inst, a.Plaza));
    }

    private static async Task Desactivar(DatosTenant d, long grado)
    {
        await using var db = d.Admin();
        var g = await db.CatalogoGradosAcademicos.SingleAsync(x => x.Id == grado);
        g.Activo = false;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task linea_existente_con_grado_inactivado_se_puede_volver_a_guardar()
    {
        var m = await Preparar("me-ina-ok");
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Academico", "enf", grado: m.Grado)])).StatusCode);
        var id = Reqs(await Leer(m.Gestor, m.Plaza)).Single().GetProperty("id").GetInt64();
        await Desactivar(m.D, m.Grado);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Academico", "enf editado", id, m.Grado), L("Otro", "nuevo")], colegio: true)).StatusCode);
        var rs = Reqs(await Leer(m.Gestor, m.Plaza));
        Assert.Equal(id, rs[0].GetProperty("id").GetInt64());
        Assert.Equal(m.Grado, rs[0].GetProperty("gradoAcademicoId").GetInt64());
        Assert.Equal("enf editado", rs[0].GetProperty("texto").GetString());
    }

    [Fact]
    public async Task linea_nueva_con_grado_inactivo_400()
    {
        var m = await Preparar("me-ina-new");
        var inactivo = await NuevoGrado(m.D, m.Inst, "Inactivo", activo: false);
        var r = await Put(m.Gestor, m.Plaza, [L("Academico", "a", grado: m.Grado), L("Academico", "b", grado: inactivo)]);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Contains("L\u00ednea 2 de Academico", texto.Replace("\\u00ED", "\u00ed"));
        Assert.Equal(0, await ContarManuales(m.Inst, m.Plaza));
        // Una linea existente tampoco puede reutilizar el id para "colar" un grado inactivo distinto: ver cambiar_a_un_grado_inactivo_400.
    }

    [Fact]
    public async Task cambiar_a_un_grado_inactivo_400()
    {
        var m = await Preparar("me-ina-chg");
        var inactivo = await NuevoGrado(m.D, m.Inst, "Inactivo", activo: false);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [L("Academico", "enf", grado: m.Grado)])).StatusCode);
        var id = Reqs(await Leer(m.Gestor, m.Plaza)).Single().GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [L("Academico", "enf", id, inactivo)])).StatusCode);
        Assert.Equal(m.Grado, Reqs(await Leer(m.Gestor, m.Plaza)).Single().GetProperty("gradoAcademicoId").GetInt64());
    }
}
