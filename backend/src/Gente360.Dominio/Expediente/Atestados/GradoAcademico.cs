namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Grado academico (RF-EXP-04). Nivel, institucion educativa y pais pueden referenciar los catalogos globales.</summary>
public class GradoAcademico : Atestado
{
    public long? NivelAcademicoId { get; set; }
    public string Titulo { get; set; } = "";
    public long? InstitucionEducativaId { get; set; }
    public string? InstitucionNombre { get; set; }
    public long? PaisId { get; set; }
    public DateOnly? FechaObtencion { get; set; }
}
