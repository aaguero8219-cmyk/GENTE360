namespace Gente360.Dominio.Expediente.AccionesPersonal;

public enum ResultadoResolucionAccion { Resuelta, NoEncontrada, EstadoInvalido, NoEsAprobador,
    SinVigenteAlAplicar, RangoVacioAlAplicar, TraslapeAlAplicar, PlazaInvalidaAlAplicar, PlazaOcupadaAlAplicar }

/// <summary>Solicitud con su cadena de aprobacion.</summary>
public record SolicitudAccionDetalle(SolicitudAccionPersonal Solicitud, IReadOnlyList<AprobacionAccion> Cadena);

/// <summary>Fila de la bandeja de aprobacion de acciones de personal (proyeccion ligera con nombre de persona y de tipo).</summary>
public record ItemBandejaAccion(long Id, long PersonaId, string PersonaNombre, long? UnidadId, long TipoAccionPersonalId,
    string TipoAccionNombre, int NivelActual, DateOnly FechaEfectiva, DateTimeOffset FechaCreacion);

public interface ISolicitudAccionPersonalRepositorio
{
    /// <summary>Crea la solicitud con el snapshot de los pasos del TipoAprobacion del tipo de accion.</summary>
    Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default);
    Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default);
    /// <summary>
    /// Solicitudes EnAprobacion cuyo NIVEL ACTUAL espera a la persona aprobadora (una fila Pendiente en Orden==NivelActual).
    /// Con <paramref name="todas"/> (admin de institucion) devuelve todas las EnAprobacion de la institucion.
    /// </summary>
    Task<(IReadOnlyList<ItemBandejaAccion> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default);

    // Transaccionales (T4): aprobar avanza la cadena y, en el ultimo paso, aplica el nombramiento atomicamente.
    Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default);
    Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default);
    Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default);
}
