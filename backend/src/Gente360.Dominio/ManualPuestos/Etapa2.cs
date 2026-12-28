namespace Gente360.Dominio.ManualPuestos;

/// <summary>
/// Ausencia del titular de una plaza (incapacidad, permiso, etc.). Mientras esta abierta (Hasta nulo) la plaza admite un
/// nombramiento sustituto en paralelo al del titular. A lo sumo una ausencia abierta por plaza.
/// </summary>
public class AusenciaTitularPlaza
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlazaId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public string Motivo { get; set; } = "";
    public string? Observacion { get; set; }
    public long? RegistradaPor { get; set; }
    public DateTimeOffset FechaRegistro { get; set; }
    public long? CerradaPor { get; set; }
    public DateTimeOffset? FechaCierre { get; set; }
}

/// <summary>Manual de puesto especifico de una plaza (requisitos propios de la plaza, aparte de la clase).</summary>
public class ManualPuestoEspecifico
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlazaId { get; set; }
    public bool ColegioProfesional { get; set; }
    public bool Finalizado { get; set; }
    public long? FinalizadoPor { get; set; }
    public DateTimeOffset? FechaFinalizado { get; set; }
    public DateTimeOffset FechaActualizacion { get; set; }
}

public enum TipoRequisitoEspecifico { Academico, Experiencia, Capacitacion, Legal, Otro }

/// <summary>Requisito de un manual de puesto especifico. Solo los de tipo Academico pueden ligar un grado del catalogo.</summary>
public class RequisitoPuestoEspecifico
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ManualPuestoEspecificoId { get; set; }
    public TipoRequisitoEspecifico Tipo { get; set; }
    public long? GradoAcademicoId { get; set; }
    public string Texto { get; set; } = "";
    public int Orden { get; set; }
}
