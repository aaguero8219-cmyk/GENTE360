namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Un paso de la cadena: el aprobador (persona) que firma en el orden indicado.</summary>
public class PasoAprobacionTipo
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long TipoAprobacionId { get; set; }
    public int Orden { get; set; }
    public long AprobadorPersonaId { get; set; }
}
