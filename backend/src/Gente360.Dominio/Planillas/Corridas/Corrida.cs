namespace Gente360.Dominio.Planillas.Corridas;

/// <summary>
/// Corrida de calculo de un periodo (tabla planilla.corrida). Por periodo: una sola en curso (Pendiente o EnProceso) y una sola Terminada;
/// un recalculo convive con la terminada y, al terminar, la deja Sustituida en la misma transaccion.
/// </summary>
public class Corrida
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PeriodoId { get; set; }
    public EstadoCorrida Estado { get; set; } = EstadoCorrida.Pendiente;
    public int Total { get; set; }
    public int Listas { get; set; }
    public string VersionMotor { get; set; } = "";
    public long SolicitadaPor { get; set; }
    public DateTimeOffset SolicitadaEn { get; set; }
    public DateTimeOffset? IniciadaEn { get; set; }
    public DateTimeOffset? TerminadaEn { get; set; }
    public long? AnuladaPor { get; set; }
    public DateTimeOffset? AnuladaEn { get; set; }
}
