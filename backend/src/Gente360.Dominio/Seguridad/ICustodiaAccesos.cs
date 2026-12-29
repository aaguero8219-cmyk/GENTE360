namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Custodia de recursos reservados (planilla): una persona custodia apta confirma, suspende o revoca los accesos que los
/// roles otorgan. La autoridad sigue en IAutorizacion.Puede (permiso en rol Y confirmacion vigente); este servicio solo
/// administra las confirmaciones. Todas las operaciones van acotadas a la institucion recibida.
/// </summary>
public interface ICustodiaAccesos
{
    /// <summary>Custodia vigente (retirado_en null) del recurso en la institucion, con usuario activo de esa institucion.</summary>
    Task<bool> EsCustodioAsync(long inst, long usuarioId, string recurso, CancellationToken ct);

    /// <summary>null = apto para ser custodia; si no, el motivo. No apto: rol EsAdmin, roles.editar/usuarios.editar o un permiso de recurso reservado.</summary>
    Task<string?> ValidarCandidatoAsync(long inst, long usuarioId, CancellationToken ct); // null = apto

    /// <summary>
    /// Una custodia vigente nunca pierde la aptitud por un cambio de roles. Si el usuario es custodia vigente (de cualquier
    /// recurso reservado) en la institucion y los roles dados (activos o no, mismo criterio que ValidarCandidatoAsync) la
    /// harian inapta, devuelve el motivo; null = sin conflicto. Solo lectura.
    /// </summary>
    Task<string?> ConflictoRolesDeCustodiaAsync(long inst, long usuarioId, IReadOnlyCollection<long> rolIds, CancellationToken ct);

    /// <summary>
    /// Edicion de un rol: si pasar a administracion o agregar los permisos dados haria inapta a alguna custodia vigente de
    /// la institucion que tiene el rol, devuelve el motivo; null = sin conflicto. Solo lectura.
    /// </summary>
    Task<string?> ConflictoEdicionRolAsync(long inst, long rolId, bool pasaAAdministracion, IReadOnlyCollection<long> permisosAgregados,
        CancellationToken ct);

    /// <summary>Permisos del recurso que algun rol activo otorga y que no tienen confirmacion vigente.</summary>
    Task<IReadOnlyList<AccesoPorConfirmar>> PendientesAsync(long inst, string recurso, CancellationToken ct);

    /// <summary>Confirmaciones registradas (confirmadas y suspendidas) del recurso en la institucion.</summary>
    Task<IReadOnlyList<AccesoRegistrado>> RegistradosAsync(long inst, string recurso, CancellationToken ct);

    Task<ResultadoConfirmacion> ConfirmarAsync(long inst, long custodioId, long usuarioId, string recurso, string accion, bool verificado, CancellationToken ct);

    /// <summary>
    /// Suspende TODAS las confirmaciones vigentes del usuario y lo retira como custodia (restablecer clave: quien la
    /// restablece conoce la clave temporal y no debe poder operar ni confirmar con esa cuenta).
    /// </summary>
    Task SuspenderAsync(long inst, long usuarioId, string motivo, CancellationToken ct);

    /// <summary>Suspende la confirmacion de un recurso (y accion, si se indica) del usuario. Devuelve cuantas suspendio.</summary>
    Task<int> SuspenderAccesoAsync(long inst, long usuarioId, string recurso, string? accion, string motivo, CancellationToken ct);

    /// <summary>Borra las confirmaciones que ya no respalda ningun rol activo: volver a otorgar exige confirmar otra vez.</summary>
    Task RevocarSinRespaldoAsync(long inst, CancellationToken ct);

    /// <summary>
    /// Usuarios activos de la institucion ligados a una persona cuyo vinculo aun no confirma una custodia de planilla
    /// (persona_confirmada_id distinto de persona_id). Solo lectura.
    /// </summary>
    Task<IReadOnlyList<VinculoPorConfirmar>> VinculosPorConfirmarAsync(long inst, CancellationToken ct);

    /// <summary>
    /// Confirma el vinculo usuario-persona vigente (persona_confirmada_id = persona_id). Mismas reglas que ConfirmarAsync:
    /// custodia vigente y apta de planilla, nunca el propio vinculo, nunca con clave temporal. Usuario de otra institucion,
    /// inactivo o sin persona = UsuarioInactivo (no revela su existencia).
    /// </summary>
    Task<ResultadoConfirmacion> ConfirmarVinculoAsync(long inst, long custodioId, long usuarioId, bool verificado, CancellationToken ct);
}

public sealed record VinculoPorConfirmar(long UsuarioId, string Nombre, string Correo, long PersonaId, string Persona, bool ClaveTemporal);

public sealed record AccesoPorConfirmar(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion, string Rol,
    bool ClaveTemporal);

public sealed record AccesoRegistrado(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion,
    EstadoAccesoReservado Estado, long ConfirmadoPor, DateTimeOffset ConfirmadoEn, string? MotivoSuspension);

public enum ResultadoConfirmacion { Confirmado, NoEsCustodio, EsPropio, SinPermisoEnRol, UsuarioInactivo, DestinoEsCustodio, ClaveTemporal }
