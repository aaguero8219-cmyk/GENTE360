namespace Gente360.Dominio.Expediente.Atestados;

public enum ModalidadCapacitacion { Aprovechamiento, Participacion, Asistencia, Impartida }

/// <summary>Capacitacion recibida o impartida (RF-EXP-07). Horas &gt; 0 con un decimal; fin no anterior al inicio.</summary>
public class Capacitacion : Atestado
{
    public string Nombre { get; set; } = "";
    public string? EntidadOrganizadora { get; set; }
    public ModalidadCapacitacion Modalidad { get; set; }
    public decimal Horas { get; set; }
    public DateOnly FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
}
