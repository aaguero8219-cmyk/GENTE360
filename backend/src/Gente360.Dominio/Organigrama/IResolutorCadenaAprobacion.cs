namespace Gente360.Dominio.Organigrama;

/// <summary>
/// Un paso de la cadena de aprobacion resuelta. Rol: "Jefatura", "Designado" o "SinAprobador" (hueco explicito).
/// PersonaEfectivaId = quien aprueba hoy (el suplente si EsSuplente); PersonaTitularId = el titular del cargo.
/// </summary>
public sealed record PasoCadenaResuelto(int Orden, long? UnidadId, string Rol, long? PersonaTitularId, long? PersonaEfectivaId, bool EsSuplente, string? Nota);

/// <summary>Cadena resuelta a una fecha. TieneHuecos = algun nivel sin aprobador (nunca una lista vacia "valida").</summary>
public sealed record CadenaAprobacionResuelta(string Tramite, long SolicitanteId, DateOnly Fecha, IReadOnlyList<PasoCadenaResuelto> Pasos, bool TieneHuecos);

public interface IResolutorCadenaAprobacion
{
    /// <summary>
    /// Resuelve quien aprueba el tramite del solicitante a la fecha: jefatura vigente y designados de su unidad y de cada
    /// ancestro (de la mas cercana a la raiz), con suplencia por delegacion vigente. Nunca incluye al propio solicitante.
    /// </summary>
    Task<CadenaAprobacionResuelta> ResolverAsync(long inst, string tramite, long solicitanteId, DateOnly fecha, CancellationToken ct);
}
