namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Grado academico (RF-EXP-04). Nivel, institucion y pais referencian los catalogos globales.</summary>
public class GradoAcademico : Atestado
{
    public long NivelAcademicoId { get; set; }
    public long InstitucionEducativaId { get; set; }
    public long? PaisId { get; set; }
    public string Carrera { get; set; } = "";
    public string? Enfasis { get; set; }
    public string Titulo { get; set; } = "";
    public DateOnly FechaObtencion { get; set; }
    public DateOnly? FechaReconocimiento { get; set; }
    public string NumeroTituloRegistro { get; set; } = "";
    /// <summary>Reconocimiento o equiparacion (titulos extranjeros).</summary>
    public string? ReconocimientoEquiparacion { get; set; }
    public string? IncorporacionColegio { get; set; }
    /// <summary>Solo para licenciaturas (Inc 27); null en los demas niveles.</summary>
    public OrigenLicenciatura? OrigenLicenciatura { get; set; }
}
