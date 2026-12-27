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
    /// Quien custodia un recurso reservado nunca recibe un rol con acceso a ese recurso. Devuelve el recurso reservado que
    /// los roles dados (activos o no, mismo criterio estricto que ValidarCandidatoAsync) otorgan y del que el usuario es
    /// custodia vigente en la institucion; null = sin conflicto.
    /// </summary>
    Task<string?> RecursoCustodiadoEnRolesAsync(long inst, long usuarioId, IReadOnlyCollection<long> rolIds, CancellationToken ct);

    /// <summary>
    /// Para la edicion de un rol: devuelve el recurso reservado, entre los permisos dados, del que alguna custodia vigente
    /// de la institucion tiene asignado ese rol; null = sin conflicto.
    /// </summary>
    Task<string?> RecursoCustodiadoPorTitularesAsync(long inst, long rolId, IReadOnlyCollection<long> permisoIds, CancellationToken ct);

    /// <summary>Permisos del recurso que algun rol activo otorga y que no tienen confirmacion vigente.</summary>
    Task<IReadOnlyList<AccesoPorConfirmar>> PendientesAsync(long inst, string recurso, CancellationToken ct);

    /// <summary>Confirmaciones registradas (confirmadas y suspendidas) del recurso en la institucion.</summary>
    Task<IReadOnlyList<AccesoRegistrado>> RegistradosAsync(long inst, string recurso, CancellationToken ct);

    Task<ResultadoConfirmacion> ConfirmarAsync(long inst, long custodioId, long usuarioId, string recurso, string accion, CancellationToken ct);

    /// <summary>
    /// Suspende TODAS las confirmaciones vigentes del usuario y lo retira como custodia (restablecer clave: quien la
    /// restablece conoce la clave temporal y no debe poder operar ni confirmar con esa cuenta).
    /// </summary>
    Task SuspenderAsync(long inst, long usuarioId, string motivo, CancellationToken ct);

    /// <summary>Suspende la confirmacion de un recurso (y accion, si se indica) del usuario. Devuelve cuantas suspendio.</summary>
    Task<int> SuspenderAccesoAsync(long inst, long usuarioId, string recurso, string? accion, string motivo, CancellationToken ct);

    /// <summary>Borra las confirmaciones que ya no respalda ningun rol activo: volver a otorgar exige confirmar otra vez.</summary>
    Task RevocarSinRespaldoAsync(long inst, CancellationToken ct);
}

public sealed record AccesoPorConfirmar(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion, string Rol);

public sealed record AccesoRegistrado(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion,
    EstadoAccesoReservado Estado, long ConfirmadoPor, DateTimeOffset ConfirmadoEn, string? MotivoSuspension);

public enum ResultadoConfirmacion { Confirmado, NoEsCustodio, EsPropio, SinPermisoEnRol, UsuarioInactivo, DestinoEsCustodio }
