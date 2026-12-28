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
    /// <summary>
    /// Fraccion de tiempo completo (mayor que 0, hasta 1) CONFIRMADA por una persona; null = sin confirmar. La usa la carrera profesional para el
    /// monto y el requisito de media jornada: nunca se presume tiempo completo.
    /// </summary>
    public decimal? Proporcion { get; set; }
}
