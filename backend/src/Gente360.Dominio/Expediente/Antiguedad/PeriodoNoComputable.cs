namespace Gente360.Dominio.Expediente.Antiguedad;

/// <summary>Tipos de periodo que no computan para la antiguedad (decision 11-C: por ahora solo la licencia sin goce).</summary>
public static class TipoPeriodoNoComputable
{
    public const string LicenciaSinGoce = "licencia_sin_goce";
    public const string Incapacidad = "incapacidad";
}

/// <summary>
/// Periodo que no computa para la antiguedad de una persona. <see cref="Desde"/> y <see cref="Hasta"/> son inclusivos;
/// <see cref="Hasta"/> nulo = periodo abierto (sigue vigente a la fecha de corte).
/// </summary>
public class PeriodoNoComputable
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public string Tipo { get; set; } = TipoPeriodoNoComputable.LicenciaSinGoce;
    public DateOnly Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
