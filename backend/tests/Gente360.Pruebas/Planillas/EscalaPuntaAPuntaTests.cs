using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 32, de punta a punta: armar (escala inicial) -> enviar -> aprobar otra persona con step-up (fecha de aplicacion = hoy) ->
/// el catalogo recibe el monto -> IEscalaSalarial lo devuelve -> el reporte de datos faltantes deja de informar escala_sin_monto.
/// </summary>
public class EscalaPuntaAPuntaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaInsumos _s = new(pg);

    private static DateOnly HoyCR() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    private async Task<(IReadOnlyList<DatoFaltante> Reporte, MontoEscala? Monto)> Leer(long inst, long categoria)
    {
        await using var app = new FabricaApi(pg.CadenaApp);
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        var reporte = await scope.ServiceProvider.GetRequiredService<IReporteDatosFaltantes>().GenerarAsync(inst, SemillaInsumos.Fecha, default);
        var monto = await scope.ServiceProvider.GetRequiredService<IEscalaSalarial>().MontoAprobadoAsync(inst, categoria, HoyCR(), default);
        return (reporte, monto);
    }

    [Fact]
    public async Task Escala_aprobada_llega_al_catalogo_a_IEscalaSalarial_y_al_reporte()
    {
        var e = await _s.Institucion("esc-punta");
        await _s.Periodo(e);
        var p = await _s.Persona(e);
        var cat = p.CategoriaId!.Value;
        var arma = e.D.Cliente(await e.D.UsuarioPlanilla(e.Inst, "arma@esc-punta.test", "ver", "configurar"), e.Inst);
        var revisa = e.D.Cliente(await e.D.UsuarioPlanilla(e.Inst, "revisa2@esc-punta.test", "ver", "revisar"), e.Inst);

        var antes = await Leer(e.Inst, cat);
        Assert.Contains(antes.Reporte, x => x.Codigo == "escala_sin_monto" && x.PersonaId == p.Id);
        Assert.Null(antes.Monto);

        var creada = await arma.PostAsJsonAsync("/planillas/escalas", new
        {
            fechaAplicacion = HoyCR().ToString("yyyy-MM-dd"), aplicaSalarioGlobal = false, tipoProfesional = (string?)null, valorProfesional = (decimal?)null,
            tipoNoProfesional = (string?)null, valorNoProfesional = (decimal?)null, resolucion = (string?)null, observacion = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var id = JsonDocument.Parse(await creada.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt64();
        var detalle = JsonDocument.Parse(await arma.GetStringAsync($"/planillas/escalas/{id}")).RootElement;
        var linea = detalle.GetProperty("lineas")[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{linea}", new { montoBase = 250000m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await arma.PostAsync($"/planillas/escalas/{id}/enviar", null)).StatusCode);
        var ok = await revisa.PostAprobarAsync($"/planillas/escalas/{id}/aprobar");
        Assert.True(ok.StatusCode == HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());

        await using (var db = e.D.Admin())
            Assert.Equal(250000m, await db.CategoriasSalariales.AsNoTracking().Where(c => c.Id == cat).Select(c => c.SalarioBase).SingleAsync());

        var despues = await Leer(e.Inst, cat);
        Assert.Equal(250000m, Assert.IsType<MontoEscala>(despues.Monto).Monto);
        Assert.DoesNotContain(despues.Reporte, x => x.Codigo == "escala_sin_monto" && x.PersonaId == p.Id);
    }
}
