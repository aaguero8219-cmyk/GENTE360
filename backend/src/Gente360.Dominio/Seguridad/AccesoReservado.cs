namespace Gente360.Dominio.Seguridad;

/// <summary>Estado de la confirmacion de un acceso reservado.</summary>
public enum EstadoAccesoReservado
{
    /// <summary>Confirmado por un custodio: concede el recurso.accion (si ademas lo da un rol).</summary>
    Confirmado,
    /// <summary>Suspendido: no concede nada; se conserva el registro.</summary>
    Suspendido,
}

/// <summary>
/// Confirmacion de custodia de un usuario para un recurso.accion reservado (p. ej. planilla.ver). Sin ella, ni el
/// administrador de la institucion ni la plataforma acceden. Quien confirma nunca es el propio usuario (CHECK en BD).
/// </summary>
public class AccesoReservado
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UsuarioId { get; set; }
    public string Recurso { get; set; } = "";
    public string Accion { get; set; } = "";
    public EstadoAccesoReservado Estado { get; set; } = EstadoAccesoReservado.Confirmado;
    public long ConfirmadoPor { get; set; }
    public DateTimeOffset ConfirmadoEn { get; set; }
    public string? MotivoSuspension { get; set; }
}
