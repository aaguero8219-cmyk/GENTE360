using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class DocumentosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<long> TipoDoc(long inst, string codigo)
    {
        await using var db = new DatosTenant(pg).Admin();
        var t = new TipoDocumental { InstitucionId = inst, Codigo = codigo, Nombre = "Tipo " + codigo };
        db.TiposDocumentales.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static MultipartFormDataContent Cuerpo(byte[] contenido, long tipo, string archivo = "titulo.pdf", string? confidencialidad = null, string? nombre = null)
    {
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(contenido);
        parte.Headers.ContentType = new("application/pdf");
        f.Add(parte, "archivo", archivo);
        f.Add(new StringContent(tipo.ToString()), "tipoDocumentalId");
        if (confidencialidad is not null) f.Add(new StringContent(confidencialidad), "confidencialidad");
        if (nombre is not null) f.Add(new StringContent(nombre), "nombre");
        return f;
    }

    private static string Hex(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    [Fact]
    public async Task Carga_documento_calcula_huella_y_lo_lista()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-ok");
        var tipo = await TipoDoc(inst, "TIT");
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 contenido del titulo " + Guid.NewGuid());

        var r = await c.PostAsync($"/personas/{p}/documentos", Cuerpo(bytes, tipo, confidencialidad: "confidencial"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Hex(bytes), creado.GetProperty("huellaSha256").GetString());

        var lector = datos.Cliente(await datos.Usuario(inst, "l@doc-ok.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst); // lo confidencial exige clearance (Inc 18)
        var lista = await lector.GetFromJsonAsync<JsonElement>($"/personas/{p}/documentos");
        var fila = lista.EnumerateArray().Single();
        Assert.Equal(Hex(bytes), fila.GetProperty("huellaSha256").GetString());
        Assert.Equal("titulo.pdf", fila.GetProperty("nombre").GetString());
        Assert.Equal(tipo, fila.GetProperty("tipoDocumentalId").GetInt64());
        Assert.Equal("confidencial", fila.GetProperty("confidencialidad").GetString());
        Assert.Equal(bytes.Length, fila.GetProperty("tamanoBytes").GetInt64());
        // la lista son metadatos: ni bytes ni la referencia interna al almacen
        Assert.False(fila.TryGetProperty("referenciaObjeto", out _));
        Assert.False(fila.TryGetProperty("contenido", out _));
    }

    [Fact]
    public async Task Archivo_no_se_guarda_en_la_base()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-fuera");
        var tipo = await TipoDoc(inst, "TIT");
        var marca = "MARCA-UNICA-" + Guid.NewGuid().ToString("N");
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 " + marca);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(bytes, tipo))).StatusCode);

        await using var db = datos.Admin();
        // la tabla no tiene columnas binarias
        var binarias = await db.Database.SqlQuery<string>(
            $"SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = 'documento' AND data_type = 'bytea'").ToListAsync();
        Assert.Empty(binarias);
        // ninguna columna de la fila contiene el contenido; solo huella + referencia
        var fila = await db.Database.SqlQuery<string>(
            $"SELECT d::text AS \"Value\" FROM documento d WHERE persona_id = {p}").SingleAsync();
        Assert.DoesNotContain(marca, fila);
        Assert.Contains(Hex(bytes), fila);

        var referencia = await db.Database.SqlQuery<string>(
            $"SELECT referencia_objeto AS \"Value\" FROM documento WHERE persona_id = {p}").SingleAsync();
        // el objeto SI esta en el almacen, fuera de la base
        var ruta = Path.Combine(FabricaApi.RutaAlmacen, referencia.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(ruta));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(ruta));
    }

    [Fact]
    public async Task Carga_audita_en_bitacora()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-bit");
        var tipo = await TipoDoc(inst, "TIT");
        var r = await c.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("x" + Guid.NewGuid()), tipo));
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        await using var db = datos.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "documento_carga" && b.EntidadId == id.ToString()));
    }

    [Fact]
    public async Task Carga_valida_entrada()
    {
        var (_, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-val");
        var tipo = await TipoDoc(inst, "TIT");
        var bytes = Encoding.UTF8.GetBytes("contenido");

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo([], tipo))).StatusCode); // vacio
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(bytes, tipo, archivo: "virus.exe"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(bytes, tipo, confidencialidad: "secretisimo"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(bytes, 999999))).StatusCode); // tipo inexistente
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/personas/999999/documentos", Cuerpo(bytes, tipo))).StatusCode);
        // sin multipart
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/documentos", new { })).StatusCode);
    }

    [Fact]
    public async Task Carga_sobredimensionada_se_rechaza_con_413_sin_guardarse()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-grande");
        var tipo = await TipoDoc(inst, "TIT");
        var grande = new byte[11 * 1024 * 1024]; // > 10 MB por defecto
        Random.Shared.NextBytes(grande);

        var r = await c.PostAsync($"/personas/{p}/documentos", Cuerpo(grande, tipo));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        await using var db = datos.Admin();
        Assert.False(await db.Documentos.AnyAsync(d => d.PersonaId == p));
    }

    [Fact]
    public async Task Tipo_documental_de_otra_institucion_se_rechaza()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "doc-tip-a");
        var (_, instB, _, _) = await NombramientosTests.Entorno(pg, "doc-tip-b");
        var tipoAjeno = await TipoDoc(instB, "AJENO");

        var r = await c.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("x"), tipoAjeno));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Documentos_exigen_permiso_y_aislan_instituciones()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-perm");
        var tipo = await TipoDoc(inst, "TIT");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("x"), tipo))).StatusCode);

        var lector = datos.Cliente(await datos.Usuario(inst, "lee@doc-perm.test", permisos: ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("y"), tipo))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/documentos")).StatusCode);

        var sin = datos.Cliente(await datos.Usuario(inst, "sin@doc-perm.test"), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{p}/documentos")).StatusCode);

        var (_, _, otro, _) = await NombramientosTests.Entorno(pg, "doc-perm2");
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/documentos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("z"), tipo))).StatusCode);
    }

    [Fact]
    public async Task Documento_tiene_rls_por_institucion()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-rls");
        var tipo = await TipoDoc(inst, "TIT");
        await c.PostAsync($"/personas/{p}/documentos", Cuerpo(Encoding.UTF8.GetBytes("rls" + Guid.NewGuid()), tipo));
        var otra = await datos.Institucion("doc-rls-otra");

        var ctx = new ContextoPrueba { InstitucionId = otra };
        await using var db = pg.CrearContextoApp(ctx);
        Assert.Equal(0, await db.Documentos.CountAsync());
        ctx.InstitucionId = inst;
        await using var db2 = pg.CrearContextoApp(ctx);
        Assert.True(await db2.Documentos.CountAsync() >= 1);
    }
}
