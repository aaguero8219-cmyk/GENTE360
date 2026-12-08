namespace Gente360.Dominio.HorasExtra;

/// <summary>Configuracion de calculo de horas extra por institucion (una fila por institucion).</summary>
public class ParametrosHoraExtra
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    /// <summary>Divisor del valor hora: salario mensual / divisor (30 dias x 8 h = 240).</summary>
    public int DivisorHoras { get; set; } = 240;
    public decimal FactorOrdinaria { get; set; } = 1.5m;
    public decimal FactorFeriadoDescanso { get; set; } = 2.0m;
    /// <summary>Base del aviso: jornada + extra por dia.</summary>
    public int TopeHorasDia { get; set; } = 12;
    /// <summary>Cadena activa que se snapshotea al crear una solicitud. Nulo o sin pasos: la solicitud nace Aprobada.</summary>
    public long? TipoAprobacionId { get; set; }
}
