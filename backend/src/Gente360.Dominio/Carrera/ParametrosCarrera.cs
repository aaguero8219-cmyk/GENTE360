namespace Gente360.Dominio.Carrera;

/// <summary>Parametros de Carrera Profesional por institucion (Inc 27): activacion y regimen. Uno por institucion (RLS).</summary>
public class ParametrosCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public RegimenCarrera? Regimen { get; set; }
    public ModoActivacionCarrera ModoActivacion { get; set; } = ModoActivacionCarrera.Inactivo;
    public long? TipoAprobacionId { get; set; }
    public int[] DiasAviso { get; set; } = [180, 90, 30];
    public DateOnly FechaCorteLey9635 { get; set; } = new(2018, 12, 4);
    public int MesesValidezSalarioReferencia { get; set; } = 6;
}
