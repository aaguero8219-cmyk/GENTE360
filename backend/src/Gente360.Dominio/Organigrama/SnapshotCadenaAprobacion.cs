namespace Gente360.Dominio.Organigrama;

/// <summary>
/// Foto inmutable (append-only) de la cadena de aprobacion resuelta al momento de aprobar una solicitud. Referencia polimorfica
/// (EntidadTipo + EntidadId, sin FK) como SolicitudFirma/Documento. CadenaJson serializa CadenaAprobacionResuelta.
/// </summary>
public sealed class SnapshotCadenaAprobacion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string EntidadTipo { get; set; } = "";
    public long EntidadId { get; set; }
    public DateOnly FechaResolucion { get; set; }
    public string CadenaJson { get; set; } = "";
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}

public static class EntidadTipoSnapshot
{
    public const string Vacaciones = "vacaciones", Permisos = "permisos";
}
