namespace Gente360.Dominio.HorasExtra;

public sealed record LineaAlta(DateOnly Fecha, decimal Horas);

public enum ResultadoCrearHE { Creada, SinSalarioBase, SinLineas, FechaPasada, PersonaInexistente, FechaRepetida }

public sealed record SolicitudHoraExtraDetalle(
    SolicitudHoraExtra Cabecera, IReadOnlyList<DetalleHoraExtra> Lineas, IReadOnlyList<AprobacionHoraExtra> Cadena);

/// <summary>Solicitudes de horas extra. Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface ISolicitudHoraExtraRepositorio
{
    /// <summary>
    /// Crea la solicitud con snapshots (salario, divisor, unidad, factor por linea) y snapshot de la cadena activa.
    /// Sin cadena activa con pasos nace Aprobada; con cadena nace EnAprobacion con NivelActual = 1.
    /// </summary>
    Task<(ResultadoCrearHE Resultado, long? Id)> CrearAsync(long inst, long personaId, long proponentePersonaId,
        string justificacion, IReadOnlyList<LineaAlta> lineas, long usuarioId, CancellationToken ct = default);

    Task<SolicitudHoraExtraDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorProponenteAsync(long inst, long proponentePersonaId, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorInstitucionAsync(long inst, EstadoSolicitudHoraExtra? estado, CancellationToken ct = default);
}
