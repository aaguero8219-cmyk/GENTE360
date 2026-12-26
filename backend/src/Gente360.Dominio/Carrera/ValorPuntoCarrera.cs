namespace Gente360.Dominio.Carrera;

/// <summary>Valor monetario del punto de carrera profesional a lo largo del tiempo (Inc 27).</summary>
public class ValorPuntoCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public decimal Monto { get; set; }
    public string Resolucion { get; set; } = "";
    public DateOnly VigenteDesde { get; set; }
    public DateOnly? VigenteHasta { get; set; }
}
