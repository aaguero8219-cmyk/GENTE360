using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Api.Endpoints;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Firma;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gente360.Pruebas.Integracion;

/// <summary>Doble de ICierreFirma: cuenta invocaciones para verificar el despacho por tipo sin handlers reales (T4).</summary>
public sealed class CierreDoble(TipoFirma tipo) : ICierreFirma
{
    public TipoFirma Tipo => tipo;
    public int Completadas;
    public int NoCompletadas;
    public long UltimoDocumento;
    public long UltimaSolicitud;

    public Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Completadas);
        UltimoDocumento = documentoFirmadoId;
        UltimaSolicitud = s.Id;
        return Task.CompletedTask;
    }

    public Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default)
    {
        Interlocked.Increment(ref NoCompletadas);
        UltimaSolicitud = s.Id;
        return Task.CompletedTask;
    }
}

/// <summary>API en entorno Testing con RUBRICA habilitada y un secreto de avisos en memoria; inyecta dobles de cierre.</summary>
public sealed class FabricaCallback(string cadenaApp, string secreto, params ICierreFirma[] cierres) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Almacen:Ruta"] = FabricaApi.RutaAlmacen,
                // El handler JwtBearer (esquema por defecto) inicializa su llave aunque el callback sea anonimo.
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
                ["Rubrica:Habilitado"] = "true",
                ["Rubrica:BaseUrl"] = "http://localhost:9",
                ["Rubrica:SecretoAvisos"] = secreto,
                ["Rubrica:CodigoSistema"] = "gente360",
            }));
        builder.ConfigureTestServices(s =>
        {
            // T6 registra el ICierreFirma real de la constancia oficial; aqui se aisla el doble para probar el despacho.
            s.RemoveAll<ICierreFirma>();
            foreach (var c in cierres) s.AddSingleton(c);
        });
    }
}

public class RubricaCallbackTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Secreto = "secreto-de-avisos-rubrica-pruebas-0123456789";

    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "Ana", PrimerApellido = "Mora", FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> SembrarSolicitud(DatosTenant d, long inst, long personaId, string referencia,
        TipoFirma tipo = TipoFirma.ConstanciaOficial)
    {
        await using var db = d.Admin();
        var s = new SolicitudFirma
        {
            InstitucionId = inst, PersonaId = personaId, Tipo = tipo, ReferenciaExterna = referencia,
            CodigoRubrica = "PKG-1", Estado = EstadoFirma.Enviada, FirmantesJson = "[{\"cedula\":\"1-1\"}]",
            EntidadTipo = "constancia", EntidadId = 10, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesFirma.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    // Construye el 'resumen' EXACTAMENTE como el emisor real (RUBRICA EntregasWorker.ArmarAsync +
    // DocumentosDeSistema.DocumentoDeSistemaDto), serializado con JsonSerializerDefaults.Web:
    //   paquete: { eventoId, codigo, referenciaExterna, estado, fecha, documentos:[...] }
    //   documento: { orden, titulo, nombreArchivo, estado, motivoRechazo, sha256 }
    // 'estadoPaquete' usa los valores de EstadoPaquete (p. ej. "Completado"/"Vencido"); el estado POR documento
    // usa los de EstadoSolicitud (p. ej. "Completada").
    private static byte[] ResumenBytes(Guid evento, string referencia, string estadoPaquete,
        params (int Orden, string Sha256, string Nombre, string EstadoDoc)[] docs)
    {
        var obj = new
        {
            eventoId = evento,
            codigo = "PKG-1",
            referenciaExterna = referencia,
            estado = estadoPaquete,
            fecha = DateTime.UtcNow,
            documentos = docs.Select(x => new
            {
                orden = x.Orden,
                titulo = "Constancia",
                nombreArchivo = x.Nombre,
                estado = x.EstadoDoc,
                motivoRechazo = (string?)null,
                sha256 = x.Sha256,
            }).ToArray(),
        };
        return JsonSerializer.SerializeToUtf8Bytes(obj, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    // Valores reales de los catalogos del emisor (RUBRICA Domain/Paquetes.cs y EstadoSolicitud).
    private const string PaqueteCompletado = "Completado"; // EstadoPaquete.Completado (MASCULINO)
    private const string PaqueteVencido = "Vencido";       // EstadoPaquete.Vencido
    private const string DocCompletada = "Completada";     // EstadoSolicitud.Completada (por documento)

    private static string Firma(byte[] resumen) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto), resumen));

    private static string Huella(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static HttpRequestMessage Peticion(byte[] resumen, string? firma, string? evento,
        params (int Orden, string Nombre, byte[] Bytes)[] docs)
    {
        var cuerpo = new MultipartFormDataContent();
        var parteResumen = new ByteArrayContent(resumen);
        parteResumen.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        cuerpo.Add(parteResumen, "resumen");
        foreach (var (orden, nombre, bytes) in docs)
        {
            var parte = new ByteArrayContent(bytes);
            parte.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            cuerpo.Add(parte, $"documento-{orden}", nombre);
        }
        var req = new HttpRequestMessage(HttpMethod.Post, RubricaCallbackEndpoints.Ruta) { Content = cuerpo };
        if (firma is not null) req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraFirma, firma);
        if (evento is not null) req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraEvento, evento);
        return req;
    }

    [Fact]
    public async Task Firma_hmac_invalida_devuelve_401_sin_tocar_nada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cb-hmac");
        var persona = await SembrarPersona(d, inst, "1-hmac");
        var referencia = $"g360-{inst}-const-1-1";
        var solId = await SembrarSolicitud(d, inst, persona, referencia);
        var doble = new CierreDoble(TipoFirma.ConstanciaOficial);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, doble);
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado");
        var resumen = ResumenBytes(evento, referencia, PaqueteCompletado, (1, Huella(pdf), "c.pdf", DocCompletada));

        var r = await c.SendAsync(Peticion(resumen, "sha256=deadbeef", evento.ToString(), (1, "c.pdf", pdf)));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        await using var db = d.Admin();
        Assert.Equal(EstadoFirma.Enviada, (await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solId)).Estado);
        Assert.False(await db.Documentos.AnyAsync(x => x.PersonaId == persona));
        Assert.Equal(0, doble.Completadas);
    }

    [Fact]
    public async Task Evento_de_cabecera_distinto_al_resumen_devuelve_400()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cb-evt");
        var persona = await SembrarPersona(d, inst, "1-evt");
        var referencia = $"g360-{inst}-const-1-1";
        var solId = await SembrarSolicitud(d, inst, persona, referencia);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, new CierreDoble(TipoFirma.ConstanciaOficial));
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado");
        var resumen = ResumenBytes(evento, referencia, PaqueteCompletado, (1, Huella(pdf), "c.pdf", DocCompletada));
        // Firma valida (sobre los bytes del resumen) pero la cabecera trae OTRO evento.
        var r = await c.SendAsync(Peticion(resumen, Firma(resumen), Guid.NewGuid().ToString(), (1, "c.pdf", pdf)));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        await using var db = d.Admin();
        Assert.Equal(EstadoFirma.Enviada, (await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solId)).Estado);
    }

    [Fact]
    public async Task Completada_archiva_documento_marca_firmada_y_cierra()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cb-ok");
        var persona = await SembrarPersona(d, inst, "1-ok");
        var referencia = $"g360-{inst}-const-7-1";
        var solId = await SembrarSolicitud(d, inst, persona, referencia);
        var doble = new CierreDoble(TipoFirma.ConstanciaOficial);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, doble);
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado-" + Guid.NewGuid());
        var resumen = ResumenBytes(evento, referencia, PaqueteCompletado, (1, Huella(pdf), "constancia.pdf", DocCompletada));

        var r = await c.SendAsync(Peticion(resumen, Firma(resumen), evento.ToString(), (1, "constancia.pdf", pdf)));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        var sol = await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solId);
        Assert.Equal(EstadoFirma.Firmada, sol.Estado);
        Assert.Equal(evento, sol.EventoId);
        Assert.NotNull(sol.DocumentoFirmadoId);
        var doc = await db.Documentos.AsNoTracking().SingleAsync(x => x.PersonaId == persona);
        Assert.Equal(sol.DocumentoFirmadoId, doc.Id);
        Assert.Equal(Huella(pdf), doc.HuellaSha256);
        // tipo documental correcto, sembrado por institucion
        var tipo = await db.TiposDocumentales.AsNoTracking().SingleAsync(x => x.Id == doc.TipoDocumentalId);
        Assert.Equal(TiposDocumentalesFirmaCodigo.Constancia, tipo.Codigo);
        Assert.Equal(1, doble.Completadas);
        Assert.Equal(doc.Id, doble.UltimoDocumento);
    }

    [Fact]
    public async Task Evento_repetido_responde_200_sin_recrear_ni_recerrar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cb-idem");
        var persona = await SembrarPersona(d, inst, "1-idem");
        var referencia = $"g360-{inst}-const-9-1";
        await SembrarSolicitud(d, inst, persona, referencia);
        var doble = new CierreDoble(TipoFirma.ConstanciaOficial);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, doble);
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado-idem");
        var resumen = ResumenBytes(evento, referencia, PaqueteCompletado, (1, Huella(pdf), "c.pdf", DocCompletada));

        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Peticion(resumen, Firma(resumen), evento.ToString(), (1, "c.pdf", pdf)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Peticion(resumen, Firma(resumen), evento.ToString(), (1, "c.pdf", pdf)))).StatusCode);

        await using var db = d.Admin();
        Assert.Equal(1, await db.Documentos.CountAsync(x => x.PersonaId == persona));
        Assert.Equal(1, doble.Completadas);
    }

    [Fact]
    public async Task No_completada_marca_no_completada_y_cierra_sin_archivar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cb-nc");
        var persona = await SembrarPersona(d, inst, "1-nc");
        var referencia = $"g360-{inst}-const-3-1";
        var solId = await SembrarSolicitud(d, inst, persona, referencia);
        var doble = new CierreDoble(TipoFirma.ConstanciaOficial);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, doble);
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var resumen = ResumenBytes(evento, referencia, PaqueteVencido);
        var r = await c.SendAsync(Peticion(resumen, Firma(resumen), evento.ToString()));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        Assert.Equal(EstadoFirma.NoCompletada, (await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solId)).Estado);
        Assert.False(await db.Documentos.AnyAsync(x => x.PersonaId == persona));
        Assert.Equal(1, doble.NoCompletadas);
        Assert.Equal(0, doble.Completadas);
    }

    [Fact]
    public async Task La_institucion_se_fija_desde_referencia_externa_y_no_escribe_en_otra()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cb-inst-a");
        var b = await d.Institucion("cb-inst-b");
        var personaA = await SembrarPersona(d, a, "1-a");
        var personaB = await SembrarPersona(d, b, "1-b");
        // Misma "forma" de referencia en ambas, distinta solo por el inst del prefijo.
        var refA = $"g360-{a}-const-5-1";
        var refB = $"g360-{b}-const-5-1";
        var solA = await SembrarSolicitud(d, a, personaA, refA);
        var solB = await SembrarSolicitud(d, b, personaB, refB);
        using var fab = new FabricaCallback(pg.CadenaApp, Secreto, new CierreDoble(TipoFirma.ConstanciaOficial));
        var c = fab.CreateClient();

        var evento = Guid.NewGuid();
        var pdf = Encoding.UTF8.GetBytes("%PDF-para-A");
        var resumen = ResumenBytes(evento, refA, PaqueteCompletado, (1, Huella(pdf), "a.pdf", DocCompletada));
        var r = await c.SendAsync(Peticion(resumen, Firma(resumen), evento.ToString(), (1, "a.pdf", pdf)));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        Assert.Equal(EstadoFirma.Firmada, (await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solA)).Estado);
        // La institucion B queda intacta: su solicitud sigue Enviada y su persona sin documentos.
        Assert.Equal(EstadoFirma.Enviada, (await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.Id == solB)).Estado);
        Assert.True(await db.Documentos.AnyAsync(x => x.PersonaId == personaA));
        Assert.False(await db.Documentos.AnyAsync(x => x.PersonaId == personaB));
    }
}

/// <summary>Espejo de los codigos sembrados (evita acoplar el test al namespace de infraestructura en cada aserto).</summary>
internal static class TiposDocumentalesFirmaCodigo
{
    public const string Constancia = "constancia-firmada";
    public const string Resolucion = "resolucion-accion-firmada";
}
