namespace Gente360.Dominio.Vacaciones;

public class Feriado
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public DateOnly Fecha { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
}
