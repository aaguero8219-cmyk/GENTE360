namespace Gente360.Dominio.Vacaciones;

/// <summary>
/// Funcionario seleccionado por la UTH en un proceso colectivo. Al solicitar el proceso, quien no recibe boleta
/// queda con el <see cref="MotivoExclusion"/> (sin programa, inactivo, traslape, sin dias habiles, fuera de alcance).
/// </summary>
public class ParticipanteProcesoColectivo
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ProcesoId { get; set; }
    public long PersonaId { get; set; }
    public string? MotivoExclusion { get; set; }
}
