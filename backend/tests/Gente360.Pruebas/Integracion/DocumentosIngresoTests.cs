using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Documentos de ingreso: lista + checklist derivado, registro multipart, anulacion y autoservicio.</summary>
public class DocumentosIngresoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4 contenido de prueba");

    private static MultipartFormDataContent Cuerpo(string tipo = "hoja_delincuencia", string emision = "2026-01-10",
        string? vencimiento = null, string? observacion = null, bool conArchivo = true)
    {
        var f = new MultipartFormDataContent
        {
            { new StringContent(tipo), "tipo" },
            { new StringContent(emision), "fechaEmision" },
        };
        if (vencimiento is not null) f.Add(new StringContent(vencimiento), "fechaVencimiento");
        if (observacion is not null) f.Add(new StringContent(observacion), "observacion");
        if (conArchivo)
        {
            var parte = new ByteArrayContent(Pdf);
            parte.Headers.ContentType = new("application/pdf");
            f.Add(parte, "archivo", "hoja.pdf");
        }
        return f;
    }

    private static async Task<(DatosTenant D, long Inst, HttpClient Editor, HttpClient Lector, long Persona)> Entorno(PostgresFixture pg, string codigo)
    {
        var (d, inst, _, p) = await NombramientosTests.Entorno(pg, codigo);
        var editor = d.Cliente(await d.Usuario(inst, $"e@{codigo}.test", false, ("personas", "ver"), ("expediente", "ver"), ("expediente", "editar")), inst);
        var lector = d.Cliente(await d.Usuario(inst, $"l@{codigo}.test", false, ("personas", "ver"), ("expediente", "ver")), inst);
        return (d, inst, editor, lector, p);
    }

    private static async Task<JsonElement> Leer(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static string EstadoChecklist(JsonElement lista, string tipo) =>
        lista.GetProperty("checklist").EnumerateArray().Single(x => x.GetProperty("tipo").GetString() == tipo).GetProperty("estado").GetString()!;

    [Fact]
    public async Task Sin_permiso_403()
    {
        var (d, inst, _, _, p) = await Entorno(pg, "di-403");
        var sin = d.Cliente(await d.Usuario(inst, "s@di-403.test", false, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{p}/documentos-ingreso")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo())).StatusCode);
    }

    [Fact]
    public async Task Lector_no_registra_403()
    {
        var (_, _, _, lector, p) = await Entorno(pg, "di-lector");
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/documentos-ingreso")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo())).StatusCode);
    }

    [Fact]
    public async Task Registrar_lista_y_checklist()
    {
        var (_, _, editor, lector, p) = await Entorno(pg, "di-reg");
        var vacio = await Leer(await lector.GetAsync($"/personas/{p}/documentos-ingreso"));
        Assert.Equal(0, vacio.GetProperty("items").GetArrayLength());
        Assert.Equal("pendiente", EstadoChecklist(vacio, "hoja_delincuencia"));

        var r = await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo(observacion: "ok"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = await Leer(r);
        Assert.Equal("hoja_delincuencia", dto.GetProperty("tipo").GetString());
        Assert.Equal("registrado", dto.GetProperty("estado").GetString());
        Assert.NotEqual(JsonValueKind.Null, dto.GetProperty("documentoId").ValueKind);

        var lista = await Leer(await lector.GetAsync($"/personas/{p}/documentos-ingreso"));
        Assert.Equal(1, lista.GetProperty("items").GetArrayLength());
        Assert.Equal("vigente", EstadoChecklist(lista, "hoja_delincuencia"));
        Assert.Equal("pendiente", EstadoChecklist(lista, "dictamen_medico"));
        Assert.Equal(TipoDocumentoIngreso.Validos.Count, lista.GetProperty("checklist").GetArrayLength());
    }

    [Fact]
    public async Task Registrar_sin_archivo_ok()
    {
        var (_, _, editor, _, p) = await Entorno(pg, "di-sinarch");
        var r = await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo("juramentacion", conArchivo: false));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Leer(r)).GetProperty("documentoId").ValueKind);
    }

    [Fact]
    public async Task Vencido_en_checklist()
    {
        var (_, _, editor, lector, p) = await Entorno(pg, "di-venc");
        var r = await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo("dictamen_medico", "2025-01-01", "2025-06-01"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.True((await Leer(r)).GetProperty("vencido").GetBoolean());
        var lista = await Leer(await lector.GetAsync($"/personas/{p}/documentos-ingreso"));
        Assert.Equal("vencido", EstadoChecklist(lista, "dictamen_medico"));
    }

    [Fact]
    public async Task Validaciones_422()
    {
        var (_, _, editor, _, p) = await Entorno(pg, "di-422");
        var url = $"/personas/{p}/documentos-ingreso";
        var futura = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsync(url, Cuerpo("inventado"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsync(url, Cuerpo(emision: futura))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsync(url, Cuerpo(emision: "2026-03-01", vencimiento: "2026-02-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsync(url, Cuerpo(observacion: new string('x', 1001)))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsync(url, Cuerpo(emision: "no-es-fecha"))).StatusCode);
    }

    [Fact]
    public async Task Anular_204_luego_409()
    {
        var (_, _, editor, lector, p) = await Entorno(pg, "di-anular");
        var id = (await Leer(await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo()))).GetProperty("id").GetInt64();
        var url = $"/personas/{p}/documentos-ingreso/{id}/anular";

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await editor.PostAsJsonAsync(url, new { motivo = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsJsonAsync(url, new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PostAsJsonAsync(url, new { motivo = "Error de carga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await editor.PostAsJsonAsync(url, new { motivo = "otra vez" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PostAsJsonAsync($"/personas/{p}/documentos-ingreso/999999/anular", new { motivo = "x" })).StatusCode);

        var lista = await Leer(await lector.GetAsync($"/personas/{p}/documentos-ingreso"));
        Assert.Equal("anulado", lista.GetProperty("items")[0].GetProperty("estado").GetString());
        Assert.Equal("pendiente", EstadoChecklist(lista, "hoja_delincuencia"));
    }

    [Fact]
    public async Task Descargar_archivo()
    {
        var (_, _, editor, lector, p) = await Entorno(pg, "di-desc");
        var con = (await Leer(await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo()))).GetProperty("id").GetInt64();
        var sin = (await Leer(await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo("juramentacion", conArchivo: false)))).GetProperty("id").GetInt64();

        var r = await lector.GetAsync($"/personas/{p}/documentos-ingreso/{con}/archivo");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(Pdf, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await lector.GetAsync($"/personas/{p}/documentos-ingreso/{sin}/archivo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lector.GetAsync($"/personas/{p}/documentos-ingreso/999999/archivo")).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_alcance_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("di-alcance");
        long propia, ajena;
        await using (var db = d.Admin())
        {
            var u1 = new UnidadEntidad { InstitucionId = inst, Codigo = "UP", Nombre = "UP" };
            var u2 = new UnidadEntidad { InstitucionId = inst, Codigo = "UA", Nombre = "UA" };
            db.Unidades.AddRange(u1, u2);
            await db.SaveChangesAsync();
            propia = u1.Id; ajena = u2.Id;
        }
        var jefe = await Persona(d, inst, "60", propia);
        var objetivo = await Persona(d, inst, "61", ajena);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = jefe, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = propia, VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var acotado = d.Cliente(await d.UsuarioPoblacion(inst, "j@di-alcance.test", jefe,
            ("personas", "ver"), ("expediente", "ver"), ("expediente", "editar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.GetAsync($"/personas/{objetivo}/documentos-ingreso")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.PostAsync($"/personas/{objetivo}/documentos-ingreso", Cuerpo())).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_404()
    {
        var (d, _, _, _, p) = await Entorno(pg, "di-inst-a");
        var instB = await d.Institucion("di-inst-b");
        var otra = d.Cliente(await d.Usuario(instB, "a@di-inst-b.test", true), instB);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/personas/{p}/documentos-ingreso")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo())).StatusCode);
    }

    [Fact]
    public async Task Adjunto_sensible_es_confidencial_y_no_sale_en_lista_generica()
    {
        var (d, inst, editor, lector, p) = await Entorno(pg, "di-conf");
        var id = (await Leer(await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo("hoja_delincuencia")))).GetProperty("id").GetInt64();

        // lista generica: personas.ver sin discapacidad.ver no lo ve
        var generica = await Leer(await lector.GetAsync($"/personas/{p}/documentos"));
        Assert.Equal(0, generica.GetArrayLength());
        // con la habilitacion confidencial si aparece
        var conClearance = d.Cliente(await d.Usuario(inst, "c@di-conf.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst);
        Assert.Equal(1, (await Leer(await conClearance.GetAsync($"/personas/{p}/documentos"))).GetArrayLength());

        // el modulo de ingreso lo sigue sirviendo
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/documentos-ingreso/{id}/archivo")).StatusCode);
        var dueno = d.Cliente(await d.UsuarioPoblacion(inst, "d@di-conf.test", p), inst);
        Assert.Equal(HttpStatusCode.OK, (await dueno.GetAsync($"/me/documentos-ingreso/{id}/archivo")).StatusCode);
    }

    [Fact]
    public async Task Autoservicio_me_solo_lectura()
    {
        var (d, inst, editor, _, p) = await Entorno(pg, "di-me");
        var id = (await Leer(await editor.PostAsync($"/personas/{p}/documentos-ingreso", Cuerpo()))).GetProperty("id").GetInt64();

        var dueno = d.Cliente(await d.UsuarioPoblacion(inst, "d@di-me.test", p), inst);
        var lista = await Leer(await dueno.GetAsync("/me/documentos-ingreso"));
        Assert.Equal(1, lista.GetProperty("items").GetArrayLength());
        Assert.Equal("vigente", EstadoChecklist(lista, "hoja_delincuencia"));
        var r = await dueno.GetAsync($"/me/documentos-ingreso/{id}/archivo");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(Pdf, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await dueno.PostAsync("/me/documentos-ingreso", Cuerpo())).StatusCode);

        // otra persona no ve el de este dueno
        var otraPersona = await Persona(d, inst, "999", null);
        var ajeno = d.Cliente(await d.UsuarioPoblacion(inst, "x@di-me.test", otraPersona), inst);
        Assert.Equal(0, (await Leer(await ajeno.GetAsync("/me/documentos-ingreso"))).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/me/documentos-ingreso/{id}/archivo")).StatusCode);
        // sin persona ligada -> 409
        var sinPersona = d.Cliente(await d.UsuarioPoblacion(inst, "n@di-me.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await sinPersona.GetAsync("/me/documentos-ingreso")).StatusCode);
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }
}
