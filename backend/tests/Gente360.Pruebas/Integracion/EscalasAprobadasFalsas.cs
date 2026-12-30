using Gente360.Dominio.Planillas.Escala;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

/// <summary>Doble de <see cref="IEscalasAprobadas"/> para pruebas del Inc 32 (la tabla real nace en la Task 2).</summary>
public sealed class EscalasAprobadasFalsas(bool hay) : IEscalasAprobadas
{
    public Task<bool> HayAlgunaAsync(long inst, CancellationToken ct) => Task.FromResult(hay);

    /// <summary>Cliente HTTP con el doble registrado.</summary>
    public static HttpClient Cliente(PostgresFixture pg, long usuario, long inst, bool hay)
    {
        WebApplicationFactory<Program> f = new FabricaApi(pg.CadenaApp);
        f = f.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<IEscalasAprobadas>(_ => new EscalasAprobadasFalsas(hay))));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }
}
