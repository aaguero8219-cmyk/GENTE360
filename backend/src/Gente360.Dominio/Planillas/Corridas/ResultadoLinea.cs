using Gente360.Dominio.Planillas.Motor;

namespace Gente360.Dominio.Planillas.Corridas;

/// <summary>Linea de un resultado (tabla planilla.resultado_linea): lo que el motor calculo, con su explicacion.</summary>
public class ResultadoLinea
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ResultadoId { get; set; }
    public int Orden { get; set; }
    public ClaseLinea Clase { get; set; }
    public string Origen { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal? Base { get; set; }
    public decimal? Cantidad { get; set; }
    public decimal? Tasa { get; set; }
    public decimal Monto { get; set; }
    public decimal? MontoSolicitado { get; set; }
    public string Explicacion { get; set; } = "";
    public bool Cotiza { get; set; }
    public bool GravaRenta { get; set; }
    public bool SumaAguinaldo { get; set; }
    public bool SumaSalarioEscolar { get; set; }
}
