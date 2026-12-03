using Gente360.Dominio.Constancias;
using Gente360.Infraestructura.Constancias;

namespace Gente360.Pruebas.Unidad;

/// <summary>
/// El generador de PDF produce un documento valido (magic %PDF) para cada tipo de constancia. No se parsea el
/// contenido (ruling PF-4): la correccion del contenido la cubren las pruebas del servicio sobre el snapshot.
/// </summary>
public class GeneradorConstanciaPdfTests
{
    private static readonly byte[] MagicPdf = [0x25, 0x50, 0x44, 0x46]; // "%PDF"

    private static DatosConstancia Datos(TipoConstancia tipo) => new(
        tipo, "Instituto de Fomento y Asesor\u00eda Municipal", "Ana Mar\u00eda Mora Jim\u00e9nez",
        "Cedula", "1-0234-0567", "Analista de Sistemas", "Profesional de Servicio Civil 1",
        "Tiempo completo", "Propiedad", "Unidad de Tecnolog\u00edas de Informaci\u00f3n",
        new DateOnly(2018, 3, 1),
        tipo == TipoConstancia.Salarial ? 1_250_000m : null,
        tipo == TipoConstancia.TiempoLaborado ? 7 : null,
        tipo == TipoConstancia.TiempoLaborado ? 9 : null,
        "CONST-2026-000001", "abc-123_XYZ", new DateOnly(2026, 12, 3),
        "http://localhost:4200/verificar/abc-123_XYZ");

    [Theory]
    [InlineData(TipoConstancia.Laboral)]
    [InlineData(TipoConstancia.Salarial)]
    [InlineData(TipoConstancia.TiempoLaborado)]
    public void Generar_devuelve_un_pdf_valido_para_cada_tipo(TipoConstancia tipo)
    {
        var pdf = new GeneradorConstanciaPdf().Generar(Datos(tipo));

        Assert.NotNull(pdf);
        Assert.True(pdf.Length > 1024, $"PDF demasiado corto: {pdf.Length} bytes");
        Assert.Equal(MagicPdf, pdf[..4]);
    }

    [Fact]
    public void Generar_sin_numero_oficial_no_lanza()
    {
        // El numero lo asigna el repositorio despues; el PDF se genera antes, con el numero vacio.
        var datos = Datos(TipoConstancia.Laboral) with { Numero = "" };
        var pdf = new GeneradorConstanciaPdf().Generar(datos);
        Assert.Equal(MagicPdf, pdf[..4]);
    }
}
