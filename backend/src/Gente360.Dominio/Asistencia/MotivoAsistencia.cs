namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Motivo reutilizable de justificacion, propio de la institucion. <see cref="AplicaA"/> es una lista CSV de valores de
/// <see cref="TipoSolicitudAsistencia"/> a los que aplica (p. ej. "JustificacionTardia,JustificacionAusencia").
/// </summary>
public class MotivoAsistencia
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string AplicaA { get; set; } = "";
    public bool Activo { get; set; } = true;
}
