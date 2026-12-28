namespace Gente360.Dominio.Carrera;

/// <summary>Regla de puntaje por tipo de atestado (modalidad de curso o nivel de grado), versionada por vigencia (Inc 27).</summary>
public class ReglaCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public RegimenCarrera Regimen { get; set; }
    /// <summary>Modalidad de curso o nivel de grado academico.</summary>
    public string TipoAtestado { get; set; } = "";
    public decimal? PuntosPorUnidad { get; set; }
    public decimal? HorasPorPunto { get; set; }
    public decimal? MaxPuntosPorActividad { get; set; }
    /// <summary>Tope total de capacitacion; null = tope desactivado.</summary>
    public decimal? TopeTotalCapacitacion { get; set; }
    public int AniosVigencia { get; set; }
    public string Norma { get; set; } = "";
    public DateOnly VigenteDesde { get; set; }
    public DateOnly? VigenteHasta { get; set; }
}
