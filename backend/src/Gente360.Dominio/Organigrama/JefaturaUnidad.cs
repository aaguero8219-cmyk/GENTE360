namespace Gente360.Dominio.Organigrama;

/// <summary>
/// Jefatura de una unidad con vigencia (effective dating): rango [VigenciaDesde, VigenciaHasta), hasta nulo = abierta.
/// Fuente de verdad con historia; <c>Unidad.JefaturaPersonaId</c> es solo el cache de la vigente a hoy.
/// A lo sumo una jefatura vigente por unidad en cada fecha (restriccion de exclusion en la base).
/// </summary>
public class JefaturaUnidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UnidadId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly VigenciaDesde { get; set; }
    public DateOnly? VigenciaHasta { get; set; }
    public string? Observacion { get; set; }
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
