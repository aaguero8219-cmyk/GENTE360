namespace Gente360.Dominio.Asistencia;

/// <summary>Catalogo de jornadas de la institucion; el horario concreto vive en <see cref="JornadaDia"/>.</summary>
public class Jornada
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public int ToleranciaEntradaMinutos { get; set; }
    public int ToleranciaSalidaMinutos { get; set; }
    public bool Activo { get; set; } = true;
}
