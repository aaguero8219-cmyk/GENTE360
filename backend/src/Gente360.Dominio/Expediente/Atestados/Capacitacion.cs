namespace Gente360.Dominio.Expediente.Atestados;

public enum ModalidadCapacitacion { Aprovechamiento, Participacion, Asistencia, Impartido }

/// <summary>Capacitacion recibida o impartida (RF-EXP-08). Horas &gt; 0 con un decimal; fin no anterior al inicio.</summary>
public class Capacitacion : Atestado
{
    public string Nombre { get; set; } = "";
    public string? EntidadOrganizadora { get; set; }
    public ModalidadCapacitacion Modalidad { get; set; }
    public decimal Horas { get; set; }
    public DateOnly FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
    /// <summary>Fecha en que RH reconoce el curso (Inc 23).</summary>
    public DateOnly? FechaReconocimiento { get; set; }
    /// <summary>Vencimiento del reconocimiento; alimenta las alertas (Inc 23).</summary>
    public DateOnly? FechaVencimiento { get; set; }
    public string? AreaTematica { get; set; }
    public Gente360.Dominio.Carrera.OrigenFinanciamiento Financiamiento { get; set; }
    /// <summary>Referencia textual del certificado (el PDF vive en el modulo documental).</summary>
    public string? Certificado { get; set; }
}
