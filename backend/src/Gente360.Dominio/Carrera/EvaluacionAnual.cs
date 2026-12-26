namespace Gente360.Dominio.Carrera;

/// <summary>Evaluacion anual del desempeno de una persona (Inc 27, insumo por CSV; no se administra aqui). Unica por (institucion, persona, anio). Solo insercion.</summary>
public class EvaluacionAnual
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public int Anio { get; set; }
    public CalificacionEvaluacion Calificacion { get; set; }
    public string Fuente { get; set; } = "";
    /// <summary>Si viene con texto, justifica una excepcion que permite el ajuste aun con calificacion inferior a Muy Bueno.</summary>
    public string? JustificacionExcepcion { get; set; }
    public long? DocumentoId { get; set; }

    /// <summary>Regla (spec 11): el ajuste del ano siguiente exige Muy Bueno o superior, salvo excepcion justificada.</summary>
    public bool HabilitaAjusteAnioSiguiente() =>
        Calificacion >= CalificacionEvaluacion.MuyBueno || !string.IsNullOrWhiteSpace(JustificacionExcepcion);
}
