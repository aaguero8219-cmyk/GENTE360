namespace Gente360.Dominio.Constancias;

/// <summary>
/// Fila legible publicamente (sin RLS) con solo lo seguro de mostrar al verificar una constancia por codigo.
/// Nunca contiene salario, PDF ni snapshot.
/// </summary>
public class VerificacionConstancia
{
    public string Codigo { get; set; } = "";
    public long InstitucionId { get; set; }
    public string InstitucionNombre { get; set; } = "";
    public string PersonaNombre { get; set; } = "";
    public TipoConstancia Tipo { get; set; }
    public DateOnly FechaEmision { get; set; }
    public string HuellaSha256 { get; set; } = "";
    public bool Vigente { get; set; } = true;
}
