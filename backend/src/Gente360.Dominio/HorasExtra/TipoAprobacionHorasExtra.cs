namespace Gente360.Dominio.HorasExtra;

/// <summary>Catalogo de cadena de aprobacion de horas extra.</summary>
public class TipoAprobacionHorasExtra
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public bool Activo { get; set; } = true;
}
