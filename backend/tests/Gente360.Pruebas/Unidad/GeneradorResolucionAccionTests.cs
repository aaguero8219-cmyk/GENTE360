using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Infraestructura.AccionesPersonal;

namespace Gente360.Pruebas.Unidad;

/// <summary>
/// El generador de la resolucion de accion de personal produce un PDF valido (magic %PDF). Como en las constancias
/// (ruling PF-4) no se parsea el contenido: el texto va comprimido en el flujo del PDF.
/// </summary>
public class GeneradorResolucionAccionTests
{
    private static readonly byte[] MagicPdf = [0x25, 0x50, 0x44, 0x46]; // "%PDF"

    private static DatosResolucion Datos(IReadOnlyList<FirmanteResolucion>? firmantes = null) => new(
        "Instituto de Fomento y Asesor\u00eda Municipal", "AP-2026-000042",
        "Ana Mar\u00eda Mora Jim\u00e9nez", "Analista de Sistemas 2", "Profesional de Servicio Civil 2",
        "Unidad de Tecnolog\u00edas de Informaci\u00f3n", "Ascenso",
        new DateOnly(2026, 12, 15), new DateOnly(2027, 12, 14),
        "Se aprueba el ascenso conforme al estudio t\u00e9cnico.",
        firmantes ?? [new("Jefatura Inmediata", "Carlos Rojas"), new("Gesti\u00f3n Humana", "Laura Vargas")]);

    [Fact]
    public void Generar_devuelve_un_pdf_valido()
    {
        var pdf = new GeneradorResolucionAccionPdf().Generar(Datos());

        Assert.True(pdf.Length > 1024, $"PDF demasiado corto: {pdf.Length} bytes");
        Assert.Equal(MagicPdf, pdf[..4]);
    }

    [Fact]
    public void Generar_sin_vigencia_ni_firmantes_no_lanza()
    {
        var datos = Datos([]) with { VigenciaHasta = null };
        var pdf = new GeneradorResolucionAccionPdf().Generar(datos);
        Assert.Equal(MagicPdf, pdf[..4]);
    }

    [Fact]
    public void Estados_nuevos_caben_en_la_columna()
    {
        Assert.Equal(23, nameof(EstadoSolicitudAccion.FirmadaPendienteAplicar).Length);
        Assert.True(Enum.IsDefined(EstadoSolicitudAccion.EnFirma));
    }
}
