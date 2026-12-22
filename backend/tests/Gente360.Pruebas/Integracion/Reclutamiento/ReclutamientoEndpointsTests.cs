using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Reclutamiento;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gente360.Pruebas.Integracion;

public class ReclutamientoEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class ClienteRs : IClienteReclutamiento
    {
        public int Ingresos;
        public IngresoRs? Ultimo;
        public Exception? Falla;
        public Task<EstadoRs> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> u, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> p, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? d, CancellationToken ct) => throw new NotSupportedException();
        public Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct) => throw new NotSupportedException();
        public Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string u, CancellationToken ct) => throw new NotSupportedException();
        public Task ConfirmarIngresoAsync(string c, IngresoRs i, CancellationToken ct)
        {
            Ingresos++;
            Ultimo = i;
            if (Falla is not null) throw Falla;
            return Task.CompletedTask;
        }
    }

    private sealed class Fabrica(string cadenaApp, ClienteRs cliente) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Almacen:Ruta"] = FabricaApi.RutaAlmacen,
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
            }));
            builder.ConfigureTestServices(s =>
            {
                s.RemoveAll<IClienteReclutamiento>();
                s.AddSingleton<IClienteReclutamiento>(cliente);
                s.AddAuthentication(EsquemaPrueba.Nombre)
                    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { });
            });
        }
    }

    private const string Payload = "{\"persona\":{\"nombre\":\"Ana Mora\",\"correo\":\"ana@x.cr\",\"documentos\":[{\"id\":\"D1\",\"tipo\":\"titulo\",\"titulo\":\"Lic\",\"tieneArchivo\":true}]}," +
        "\"nominaElegibles\":[{\"posicion\":1,\"idCandidato\":\"X\",\"nombre\":\"Otro Postulante\",\"puntaje\":80},{\"posicion\":2,\"nombre\":\"Secreto Nombre\",\"puntaje\":70}]}";

    private async Task Sembrar(long inst, string concurso, EstadoLocalSeleccion estado = EstadoLocalSeleccion.Pendiente,
        ResultadoSeleccion res = ResultadoSeleccion.Adjudicado)
    {
        await using var db = new DatosTenant(pg).Admin();
        db.SeleccionesReclutamiento.Add(new SeleccionReclutamiento
        {
            InstitucionId = inst, Concurso = concurso, TipoConcurso = "externo", Resultado = res, FechaCierre = DateTimeOffset.UtcNow,
            PlazaCodigo = "P-1", Cargo = "Profesional", IdCandidato = "C1", Identificacion = "1-1111-1111", NombreCandidato = "Ana Mora",
            EstadoLocal = estado, Payload = Payload, Recibido = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<(HttpClient c, Fabrica f, ClienteRs cli, long inst)> Preparar(string cod, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(cod);
        var u = permiso ? await d.Usuario(inst, $"u@{cod}.test", permisos: ("reclutamiento", "gestionar")) : await d.Usuario(inst, $"u@{cod}.test");
        var cli = new ClienteRs();
        var f = new Fabrica(pg.CadenaApp, cli);
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", u.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return (c, f, cli, inst);
    }

    private record Fila(string Concurso, string Estado, string? NombreCandidato);
    private record Doc(string? Id);
    private record Eleg(int? Posicion, decimal? Puntaje);
    private record Det(Fila Seleccion, string? Correo, List<Doc> Documentos, List<Eleg> NominaElegibles);

    [Fact]
    public async Task Bandeja_es_por_institucion_filtra_por_estado_y_no_filtra_otros_postulantes()
    {
        var (c, f, _, inst) = await Preparar("rbe-lista");
        using var _f = f;
        var otra = await new DatosTenant(pg).Institucion("rbe-lista-otra");
        await Sembrar(inst, "C-A");
        await Sembrar(inst, "C-B", EstadoLocalSeleccion.Nombrado);
        await Sembrar(otra, "C-AJENO");

        var todas = await c.GetFromJsonAsync<List<Fila>>("/reclutamiento/selecciones");
        Assert.Equal(["C-A", "C-B"], todas!.Select(x => x.Concurso).Order());
        var pend = await c.GetFromJsonAsync<List<Fila>>("/reclutamiento/selecciones?estado=Pendiente");
        Assert.Equal(["C-A"], pend!.Select(x => x.Concurso));

        var raw = await c.GetStringAsync("/reclutamiento/selecciones/C-A");
        Assert.DoesNotContain("Otro Postulante", raw);
        Assert.DoesNotContain("Secreto Nombre", raw);
        var det = await c.GetFromJsonAsync<Det>("/reclutamiento/selecciones/C-A");
        Assert.Equal("ana@x.cr", det!.Correo);
        Assert.Single(det.Documentos);
        Assert.Equal(2, det.NominaElegibles.Count);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/reclutamiento/selecciones/C-AJENO")).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_gestionar_se_rechaza()
    {
        var (c, f, _, _) = await Preparar("rbe-authz", permiso: false);
        using var _f = f;
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/reclutamiento/selecciones")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-1/ingreso", new { estado = "renuncio" })).StatusCode);
    }

    [Fact]
    public async Task Ingreso_valida_estado_fecha_y_concurso()
    {
        var (c, f, cli, inst) = await Preparar("rbe-val");
        using var _f = f;
        await Sembrar(inst, "C-V");
        await Sembrar(inst, "C-DES", EstadoLocalSeleccion.Desierto, ResultadoSeleccion.Desierto);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-V/ingreso", new { estado = "raro" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-V/ingreso", new { estado = "nombrado" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/reclutamiento/selecciones/NO-EXISTE/ingreso", new { estado = "renuncio" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-DES/ingreso", new { estado = "renuncio" })).StatusCode);
        Assert.Equal(0, cli.Ingresos);
    }

    [Fact]
    public async Task Ingreso_nombrado_confirma_en_RS_y_refleja_estado_y_es_idempotente()
    {
        var (c, f, cli, inst) = await Preparar("rbe-ok");
        using var _f = f;
        await Sembrar(inst, "C-OK");

        var r = await c.PostAsJsonAsync("/reclutamiento/selecciones/C-OK/ingreso",
            new { estado = "nombrado", fechaIngreso = "2027-01-04", numeroEmpleado = "E-1" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, cli.Ingresos);
        Assert.Equal("nombrado", cli.Ultimo!.Estado);
        Assert.Equal("2027-01-04", cli.Ultimo.FechaIngreso);
        await using (var db = new DatosTenant(pg).Admin())
            Assert.Equal(EstadoLocalSeleccion.Nombrado, (await db.SeleccionesReclutamiento.SingleAsync(x => x.InstitucionId == inst && x.Concurso == "C-OK")).EstadoLocal);

        var otra = await c.PostAsJsonAsync("/reclutamiento/selecciones/C-OK/ingreso", new { estado = "nombrado", fechaIngreso = "2027-01-04" });
        Assert.Equal(HttpStatusCode.OK, otra.StatusCode);
        Assert.Equal(1, cli.Ingresos);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-OK/ingreso", new { estado = "renuncio" })).StatusCode);
    }

    [Fact]
    public async Task Fallo_de_RS_da_error_limpio_y_deja_la_seleccion_pendiente_y_reintentable()
    {
        var (c, f, cli, inst) = await Preparar("rbe-fail");
        using var _f = f;
        await Sembrar(inst, "C-F");
        cli.Falla = new ErrorReclutamientoException(500, "boom");

        var r = await c.PostAsJsonAsync("/reclutamiento/selecciones/C-F/ingreso", new { estado = "renuncio" });
        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        await using (var db = new DatosTenant(pg).Admin())
            Assert.Equal(EstadoLocalSeleccion.Pendiente, (await db.SeleccionesReclutamiento.SingleAsync(x => x.InstitucionId == inst && x.Concurso == "C-F")).EstadoLocal);

        cli.Falla = null;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/reclutamiento/selecciones/C-F/ingreso", new { estado = "renuncio" })).StatusCode);
        Assert.Equal(2, cli.Ingresos);
    }
}
