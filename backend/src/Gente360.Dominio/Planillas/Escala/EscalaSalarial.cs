namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Encabezado de una escala salarial versionada (Inc 32). Aprobada es inmutable; el doble control lo exige la BD.</summary>
public class EscalaSalarial
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public int Numero { get; set; }
    public EstadoEscala Estado { get; set; } = EstadoEscala.Borrador;
    public DateOnly? FechaAplicacion { get; set; }
    public bool AplicaSalarioGlobal { get; set; }
    public TipoAumento? TipoAumentoProfesional { get; set; }
    public decimal? ValorAumentoProfesional { get; set; }
    public TipoAumento? TipoAumentoNoProfesional { get; set; }
    public decimal? ValorAumentoNoProfesional { get; set; }
    public long? EscalaBaseId { get; set; }
    public string? Resolucion { get; set; }
    public string? Observacion { get; set; }
    public long CreadaPor { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public long? EnviadaPor { get; set; }
    public DateTimeOffset? EnviadaEn { get; set; }
    public long? ResueltaPor { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    public string? MotivoRechazo { get; set; }
    public long? AnuladaPor { get; set; }
    public DateTimeOffset? AnuladaEn { get; set; }
}
