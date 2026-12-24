namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Fichaje de asistencia. Es bitacora append-only: el rol de la app solo tiene SELECT e INSERT sobre la tabla,
/// de modo que una marca nunca se edita ni se borra (una correccion futura seria una marca nueva).
/// </summary>
public class Marca
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    /// <summary>Fecha local de Costa Rica en que se marco.</summary>
    public DateOnly Fecha { get; set; }
    public DateTimeOffset Momento { get; set; }
    public TipoMarca Tipo { get; set; }
    public OrigenMarca Origen { get; set; }
    public string CreadoPor { get; set; } = "";
    // Ubicacion opcional (geocerca blanda): nunca condiciona el registro de la marca.
    public double? Latitud { get; set; }
    public double? Longitud { get; set; }
    public int? ExactitudMetros { get; set; }
    /// <summary>Sitio de trabajo efectivo de la persona al marcar (null si no tenia).</summary>
    public long? SitioTrabajoId { get; set; }
    /// <summary>true/false segun la geocerca; null si falta ubicacion o sitio.</summary>
    public bool? DentroDelSitio { get; set; }
}
