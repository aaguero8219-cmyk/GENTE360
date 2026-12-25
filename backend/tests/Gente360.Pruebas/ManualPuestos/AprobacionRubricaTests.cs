using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Api.Endpoints;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Firma;
using Gente360.Dominio.ManualPuestos;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>API en Testing con RUBRICA habilitada (o no) y el cliente SALIENTE reemplazado por un falso.</summary>
public sealed class FabricaManualRubrica(string cadenaApp, IClienteRubrica cliente, bool habilitado, string secreto) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Almacen:Ruta"] = FabricaApi.RutaAlmacen,
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
                ["Rubrica:Habilitado"] = habilitado ? "true" : "false",
                ["Rubrica:BaseUrl"] = "http://localhost:9",
                ["Rubrica:UrlRetornoBase"] = "https://gente360.test/firma/retorno",
                ["Rubrica:SecretoAvisos"] = secreto,
                ["Rubrica:CodigoSistema"] = "gente360",
            }));
        builder.ConfigureTestServices(s =>
        {
            s.AddAuthentication(EsquemaPrueba.Nombre)
                .AddScheme<AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { });
            if (habilitado) s.AddSingleton<IClienteRubrica>(cliente);
        });
    }
}

/// <summary>Firma digital RUBRICA del Manual de Puestos: aprobar elige firma -> EnFirma; el callback de cierre consolida (RQ 08-09).</summary>
public class AprobacionRubricaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Secreto = "secreto-de-avisos-rubrica-pruebas-0123456789";
    private static readonly DateOnly Hoy = new(2026, 6, 15);

    private sealed record Mundo(DatosTenant D, long Inst, long Clase, long Vigente, long Pendiente, long PersonaAprobadora,
        long UsuarioAprobador, HttpClient Aprobador, FabricaManualRubrica Fab, ClienteRubricaFalsoAccion Rubrica, HttpClient Anonimo);

    private async Task<Mundo> Armar(string codigo, bool habilitado = true, string? cedulaAprobador = null)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long pApr, pRed;
        await using (var db0 = d.Admin())
        {
            var a = new Persona { InstitucionId = inst, NumeroIdentificacion = cedulaAprobador ?? codigo + "-a", Nombre = "Apr", PrimerApellido = "X", Estado = EstadoPersona.Activo, FechaIngreso = Hoy, FechaBaseAntiguedad = Hoy };
            var r = new Persona { InstitucionId = inst, NumeroIdentificacion = codigo + "-r", Nombre = "Red", PrimerApellido = "X", Estado = EstadoPersona.Activo, FechaIngreso = Hoy, FechaBaseAntiguedad = Hoy };
            db0.Personas.AddRange(a, r);
            await db0.SaveChangesAsync();
            pApr = a.Id; pRed = r.Id;
        }
        var uApr = await d.UsuarioPoblacion(inst, $"a@{codigo}.test", pApr, ("manual-puestos", "aprobar"));
        var uRed = await d.UsuarioPoblacion(inst, $"r@{codigo}.test", pRed, ("manual-puestos", "gestionar"), ("manual-puestos", "aprobar"));
        long clase, vig, pend;
        await using (var db = d.Admin())
        {
            db.ParametrosManualPuestos.Add(new ParametrosManualPuestos { InstitucionId = inst, PersonaAprobadoraId = pApr });
            var c = new ClasePuesto { InstitucionId = inst, Codigo = "c", Nombre = "Profesional 1" };
            var g = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = "Lic", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.ClasesPuesto.Add(c); db.CatalogoGradosAcademicos.Add(g);
            await db.SaveChangesAsync();
            clase = c.Id;
            var v = Desc(inst, clase, 1, EstadoDescripcionPuesto.Vigente, g.Id, uRed, "Proposito viejo");
            db.DescripcionesPuesto.Add(v);
            await db.SaveChangesAsync();
            vig = v.Id;
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = v.Id, Tipo = TipoItemDescripcion.Experiencia, Orden = 1, Texto = "1 a\u00f1o" });
            var p = Desc(inst, clase, 2, EstadoDescripcionPuesto.Pendiente, g.Id, uRed, "Proposito nuevo");
            db.DescripcionesPuesto.Add(p);
            await db.SaveChangesAsync();
            pend = p.Id;
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = p.Id, Tipo = TipoItemDescripcion.Experiencia, Orden = 1, Texto = "3 a\u00f1os" });
            await db.SaveChangesAsync();
        }
        var rubrica = new ClienteRubricaFalsoAccion();
        var fab = new FabricaManualRubrica(pg.CadenaApp, rubrica, habilitado, Secreto);
        var c1 = fab.CreateClient();
        c1.DefaultRequestHeaders.Add("X-Usuario", uApr.ToString());
        c1.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return new Mundo(d, inst, clase, vig, pend, pApr, uApr, c1, fab, rubrica, fab.CreateClient());
    }

    private static DescripcionPuesto Desc(long inst, long clase, int version, EstadoDescripcionPuesto estado, long grado, long creador, string proposito) => new()
    {
        InstitucionId = inst, ClasePuestoId = clase, Version = version, Estado = estado, CodigoClase = "c", Proposito = proposito,
        ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a", IndependenciaFuncional = "if",
        MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = grado, Categoria = "Profesional", PolizaFidelidad = false,
        CreadoPor = creador, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static string Url(long id, string accion = "") => $"/manual-puestos/aprobacion/{id}{accion}";

    private static Task<HttpResponseMessage> AprobarConFirma(Mundo m) =>
        m.Aprobador.PostAsJsonAsync(Url(m.Pendiente, "/aprobar"), new { metodo = "firma" });

    private static async Task<EstadoDescripcionPuesto> Estado(Mundo m, long id)
    {
        await using var db = m.D.Admin();
        return (await db.DescripcionesPuesto.AsNoTracking().SingleAsync(x => x.Id == id)).Estado;
    }

    // Callback de entrega de RUBRICA (resumen firmado con HMAC sobre los bytes crudos).
    private static async Task<HttpResponseMessage> Entregar(Mundo m, string referencia, string estadoPaquete, Guid evento, byte[]? pdf)
    {
        var docs = pdf is null ? Array.Empty<object>() : [new { orden = 1, titulo = "Manual", nombreArchivo = "manual.pdf", estado = "Completada", motivoRechazo = (string?)null, sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)) }];
        var resumen = JsonSerializer.SerializeToUtf8Bytes(new { eventoId = evento, codigo = "PKG-MAN", referenciaExterna = referencia, estado = estadoPaquete, fecha = DateTime.UtcNow, documentos = docs },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var cuerpo = new MultipartFormDataContent();
        var parte = new ByteArrayContent(resumen);
        parte.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        cuerpo.Add(parte, "resumen");
        if (pdf is not null)
        {
            var p = new ByteArrayContent(pdf);
            p.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            cuerpo.Add(p, "documento-1", "manual.pdf");
        }
        var req = new HttpRequestMessage(HttpMethod.Post, RubricaCallbackEndpoints.Ruta) { Content = cuerpo };
        req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraFirma,
            "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto), resumen)));
        req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraEvento, evento.ToString());
        return await m.Anonimo.SendAsync(req);
    }

    [Fact]
    public async Task Elegir_firma_digital_deja_EnFirma_crea_SolicitudFirma_devuelve_urlFirma_y_no_toca_la_Vigente()
    {
        var m = await Armar("ar-ini");
        var r = await AprobarConFirma(m);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("EnFirma", json.GetProperty("estado").GetString());
        Assert.Equal("https://firma.test/firmar/PKG-ACC", json.GetProperty("urlFirma").GetString());

        Assert.Equal(EstadoDescripcionPuesto.EnFirma, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Vigente));
        Assert.NotNull(m.Rubrica.UltimoPdf);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(m.Rubrica.UltimoPdf!, 0, 4));
        Assert.Equal(new[] { "ar-ini-a" }, m.Rubrica.UltimosDatos!.Firmantes.ToArray());
        await using var db = m.D.Admin();
        var sf = await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst);
        Assert.Equal("manual_puesto", sf.EntidadTipo);
        Assert.Equal(m.Pendiente, sf.EntidadId);
        Assert.Equal(TipoFirma.ManualPuesto, sf.Tipo);
        Assert.Equal(EstadoFirma.Enviada, sf.Estado);
        Assert.Equal(m.PersonaAprobadora, sf.PersonaId);
        Assert.Equal(0, await db.HistorialesManualPuesto.CountAsync(x => x.InstitucionId == m.Inst));

        // Con la version EnFirma, el aprobar por clic ya no resuelve: 409 con la url de firma.
        var otra = await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"));
        Assert.Equal(HttpStatusCode.Conflict, otra.StatusCode);
        var cuerpo = await otra.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("http://localhost:9/firmar/PKG-ACC", cuerpo.GetProperty("urlFirma").GetString());
    }

    [Fact]
    public async Task Firma_digital_con_RUBRICA_deshabilitada_se_rechaza_y_no_cambia_nada()
    {
        var m = await Armar("ar-off", habilitado: false);
        var r = await AprobarConFirma(m);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == m.Inst));
        // La rama step-up sigue funcionando con RUBRICA apagada.
        Assert.Equal(HttpStatusCode.OK, (await m.Aprobador.PostAprobarAsync(Url(m.Pendiente, "/aprobar"))).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Pendiente));
    }

    [Fact]
    public async Task Si_RUBRICA_rechaza_el_paquete_la_version_sigue_Pendiente_sin_SolicitudFirma()
    {
        var m = await Armar("ar-err");
        m.Rubrica.ErrorEstado = 422;
        var r = await AprobarConFirma(m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == m.Inst));
    }

    [Fact]
    public async Task Callback_Completada_consolida_igual_que_step_up_y_es_idempotente()
    {
        var m = await Armar("ar-cb");
        Assert.Equal(HttpStatusCode.OK, (await AprobarConFirma(m)).StatusCode);
        string referencia;
        await using (var db0 = m.D.Admin())
            referencia = (await db0.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst)).ReferenciaExterna;
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado-" + Guid.NewGuid());
        var evento = Guid.NewGuid();

        var r = await Entregar(m, referencia, "Completado", evento, pdf);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Inhabilitada, await Estado(m, m.Vigente));
        await using (var db = m.D.Admin())
        {
            var n = await db.DescripcionesPuesto.AsNoTracking().SingleAsync(x => x.Id == m.Pendiente);
            Assert.Equal(m.UsuarioAprobador, n.AprobadoPor);
            Assert.NotNull(n.FechaAprobacion);
            var h = await db.HistorialesManualPuesto.Include(x => x.Cambios).SingleAsync(x => x.DescripcionPuestoId == m.Pendiente);
            Assert.Equal(2, h.Numero);
            Assert.Equal(m.UsuarioAprobador, h.UsuarioId);
            Assert.Equal(new[] { "Items.Experiencia", "Proposito" }, h.Cambios.Select(c => c.Campo).Order().ToArray());
            Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "manual_puesto_aprobado"));
            var sf = await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst);
            Assert.Equal(EstadoFirma.Firmada, sf.Estado);
            Assert.True(await db.Documentos.AnyAsync(x => x.Id == sf.DocumentoFirmadoId));
        }

        // Entrega repetida (mismo evento y otro evento): sin efectos.
        Assert.Equal(HttpStatusCode.OK, (await Entregar(m, referencia, "Completado", evento, pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Entregar(m, referencia, "Completado", Guid.NewGuid(), pdf)).StatusCode);
        await using var db2 = m.D.Admin();
        Assert.Equal(1, await db2.HistorialesManualPuesto.CountAsync(x => x.InstitucionId == m.Inst));
        Assert.Equal(1, await db2.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "manual_puesto_aprobado"));
        Assert.Equal(EstadoDescripcionPuesto.Inhabilitada, await Estado(m, m.Vigente));
    }

    [Fact]
    public async Task Callback_no_completada_devuelve_la_version_a_Pendiente_y_no_toca_la_Vigente()
    {
        var m = await Armar("ar-nc");
        Assert.Equal(HttpStatusCode.OK, (await AprobarConFirma(m)).StatusCode);
        string referencia;
        await using (var db0 = m.D.Admin())
            referencia = (await db0.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst)).ReferenciaExterna;

        Assert.Equal(HttpStatusCode.OK, (await Entregar(m, referencia, "Vencido", Guid.NewGuid(), null)).StatusCode);

        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
        Assert.Equal(EstadoDescripcionPuesto.Vigente, await Estado(m, m.Vigente));
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.HistorialesManualPuesto.CountAsync(x => x.InstitucionId == m.Inst));
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "manual_puesto_firma_no_completada"));
        // Se puede reintentar: segunda referencia (intento 2).
        Assert.Equal(HttpStatusCode.OK, (await AprobarConFirma(m)).StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.EnFirma, await Estado(m, m.Pendiente));
    }

    [Fact]
    public async Task Aprobador_sin_cedula_no_puede_iniciar_firma()
    {
        var m = await Armar("ar-ced", cedulaAprobador: " ");
        var r = await AprobarConFirma(m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal(EstadoDescripcionPuesto.Pendiente, await Estado(m, m.Pendiente));
    }
}
