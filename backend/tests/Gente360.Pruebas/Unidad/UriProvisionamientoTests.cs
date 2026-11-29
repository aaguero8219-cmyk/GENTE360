using Gente360.Infraestructura.Seguridad;

namespace Gente360.Pruebas.Unidad;

public class UriProvisionamientoTests
{
    [Fact]
    public void UriProvisionamiento_arma_otpauth()
    {
        var uri = TotpServicio.UriProvisionamiento("JBSWY3DPEHPK3PXP", "ana+x@ifam.test");
        Assert.Equal(
            "otpauth://totp/Gente360:ana%2Bx%40ifam.test?secret=JBSWY3DPEHPK3PXP&issuer=Gente360&digits=6&period=30", uri);
    }

    [Fact]
    public void UriProvisionamiento_codifica_el_emisor_con_espacios()
    {
        var uri = TotpServicio.UriProvisionamiento("ABC", "a@b.c", "Mi Inst");
        Assert.StartsWith("otpauth://totp/Mi%20Inst:a%40b.c?secret=ABC&issuer=Mi%20Inst", uri);
    }
}
