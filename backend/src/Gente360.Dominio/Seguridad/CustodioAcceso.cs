namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Designacion de un usuario como custodio de un recurso reservado en su institucion: puede confirmar o suspender
/// accesos reservados de otros usuarios. Vigente mientras RetiradoEn sea null (una sola vigente por usuario y recurso).
/// </summary>
public class CustodioAcceso
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UsuarioId { get; set; }
    public string Recurso { get; set; } = "";
    public long DesignadoPor { get; set; }
    public DateTimeOffset DesignadoEn { get; set; }
    public DateTimeOffset? RetiradoEn { get; set; }
}
