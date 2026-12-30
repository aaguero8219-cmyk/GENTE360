namespace Gente360.Dominio.Expediente;

public enum Condicion { Propiedad, Interino, Confianza, PlazoFijo }

/// <summary>
/// Nombramiento con vigencia (effective dating): el rango es [VigenciaDesde, VigenciaHasta) y VigenciaHasta nulo
/// significa abierto. Nunca se sobrescribe el valor anterior: cerrar = fijar VigenciaHasta. Una persona tiene a lo
/// sumo un nombramiento vigente en cada fecha (restriccion de exclusion en la base).
/// </summary>
public class Nombramiento
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public string Puesto { get; set; } = "";
    public string Clase { get; set; } = "";
    public string? Especialidad { get; set; }
    public long? UnidadId { get; set; }
    public string Jornada { get; set; } = "";
    public long? JornadaId { get; set; }
    public Condicion Condicion { get; set; }
    public string? NumeroAccionPersonal { get; set; }
    public long? PlazaId { get; set; }
    public DateOnly VigenciaDesde { get; set; }
    public DateOnly? VigenciaHasta { get; set; }
    /// <summary>Sustituto del titular ausente: puede coexistir con el nombramiento ordinario de la misma plaza (Inc 30).</summary>
    public bool EsSustitucion { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
