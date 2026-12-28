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
    /// <summary>Si una solicitud devuelta y reenviada dentro del plazo conserva su FechaRecibo original (HU-CAR-14). Si es false, el recibo se reinicia al reenviar.</summary>
    public bool ConservarReciboEnDevolucion { get; set; } = true;
    /// <summary>Dias que tiene la persona para corregir una solicitud devuelta cuando el analista no indica otro plazo (Inc 27.1).</summary>
    public int PlazoDevolucionDias { get; set; } = PlazoDevolucionInicial;
    public const int PlazoDevolucionInicial = 10;
    public const int PlazoDevolucionMaximo = 90;
}
