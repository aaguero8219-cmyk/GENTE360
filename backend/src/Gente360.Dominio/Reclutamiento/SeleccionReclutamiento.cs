namespace Gente360.Dominio.Reclutamiento;

/// <summary>Resultado del concurso en Reclutamiento y Seleccion.</summary>
public enum ResultadoSeleccion { Adjudicado, Desierto }

/// <summary>Estado local en TH de la seleccion recibida.</summary>
public enum EstadoLocalSeleccion { Pendiente, Nombrado, Renuncio, NoSePresento, Desierto }

/// <summary>Seleccion de un concurso cerrado conocido por TH (por institucion, con RLS). Unico por (institucion, concurso).</summary>
public class SeleccionReclutamiento
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Concurso { get; set; } = "";
    public string TipoConcurso { get; set; } = "";
    public ResultadoSeleccion Resultado { get; set; }
    public DateTimeOffset FechaCierre { get; set; }
    public string? Motivo { get; set; }
    public string PlazaCodigo { get; set; } = "";
    public string Cargo { get; set; } = "";
    public string? IdCandidato { get; set; }
    public long? PersonaId { get; set; }
    public string? Identificacion { get; set; }
    public string? NombreCandidato { get; set; }
    public EstadoLocalSeleccion EstadoLocal { get; set; } = EstadoLocalSeleccion.Pendiente;
    public int? Puntaje { get; set; }
    /// <summary>Snapshot JSON del detalle de RS (auditoria). jsonb en BD.</summary>
    public string Payload { get; set; } = "{}";
    public DateTimeOffset Recibido { get; set; }
    public DateTimeOffset? Procesado { get; set; }
}
