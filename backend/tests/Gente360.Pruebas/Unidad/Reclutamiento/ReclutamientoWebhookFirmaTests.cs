using System.Security.Cryptography;
using System.Text;
using Gente360.Api.Endpoints;

namespace Gente360.Pruebas.Unidad.Reclutamiento;

public class ReclutamientoWebhookFirmaTests
{
    private const string Secreto = "secreto-webhook-pruebas";
    private static readonly byte[] Cuerpo = Encoding.UTF8.GetBytes("{\"id\":\"x\"}");

    private static string Firmar(string secreto, string fecha, byte[] cuerpo) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto),
            Encoding.UTF8.GetBytes(fecha + ".").Concat(cuerpo).ToArray()));

    [Fact]
    public void Firma_valida_se_acepta() =>
        Assert.True(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "1797737048", Cuerpo, Firmar(Secreto, "1797737048", Cuerpo)));

    [Fact]
    public void Firma_con_otro_secreto_o_cuerpo_alterado_o_otra_fecha_se_rechaza()
    {
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "1", Cuerpo, Firmar("otro", "1", Cuerpo)));
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "1", Encoding.UTF8.GetBytes("{}"), Firmar(Secreto, "1", Cuerpo)));
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "2", Cuerpo, Firmar(Secreto, "1", Cuerpo)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha256=deadbeef")]
    public void Firma_ausente_o_malformada_se_rechaza(string? cabecera) =>
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "1", Cuerpo, cabecera));

    [Fact]
    public void Secreto_o_fecha_en_blanco_nunca_valida()
    {
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida("", "1", Cuerpo, Firmar("", "1", Cuerpo)));
        Assert.False(ReclutamientoWebhookEndpoints.FirmaValida(Secreto, "", Cuerpo, Firmar(Secreto, "", Cuerpo)));
    }

    [Fact]
    public void Fecha_dentro_de_5_min_es_vigente_y_fuera_no()
    {
        var ahora = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.True(ReclutamientoWebhookEndpoints.FechaVigente("1800000000", ahora));
        Assert.True(ReclutamientoWebhookEndpoints.FechaVigente("1799999800", ahora));
        Assert.False(ReclutamientoWebhookEndpoints.FechaVigente("1799999600", ahora));
        Assert.False(ReclutamientoWebhookEndpoints.FechaVigente("1800000400", ahora));
        Assert.False(ReclutamientoWebhookEndpoints.FechaVigente("abc", ahora));
        Assert.False(ReclutamientoWebhookEndpoints.FechaVigente(null, ahora));
    }
}
