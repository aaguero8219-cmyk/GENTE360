namespace Gente360.Dominio.HorasExtra;

public sealed record LineaAlta(DateOnly Fecha, decimal Horas);

public enum ResultadoCrearHE { Creada, SinSalarioBase, SinLineas, FechaPasada, PersonaInexistente, FechaRepetida }

public enum ResultadoResolucionHE { Resuelta, NoEncontrada, EstadoInvalido, NoEsAprobador }

public sealed record ItemBandejaHE(long Id, long PersonaId, string PersonaNombre, long? UnidadId, decimal TotalHoras,
    decimal CostoEstimadoTotal, int NivelActual, DateTimeOffset FechaCreacion);

public sealed record ResumenPersonaHE(long PersonaId, string PersonaNombre, long? UnidadId, decimal Horas, decimal Costo);
public sealed record ResumenUnidadHE(long? UnidadId, string? UnidadNombre, decimal Horas, decimal Costo);
public sealed record ResumenHE(IReadOnlyList<ResumenPersonaHE> PorPersona, IReadOnlyList<ResumenUnidadHE> PorUnidad);

public sealed record LineaEstimadaHE(DateOnly Fecha, decimal Horas, TipoHoraExtra Tipo, decimal FactorAplicado,
    decimal CostoEstimado, bool ExcedeTope);

/// <summary>Estimacion sin persistir. Resultado distinto de Creada = no se pudo estimar (mismos codigos que crear).</summary>
public sealed record EstimacionHE(ResultadoCrearHE Resultado, IReadOnlyList<LineaEstimadaHE> Lineas, decimal TotalHoras,
    decimal CostoEstimadoTotal);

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

    /// <summary>Calcula tipo, factor, costo y aviso de tope por linea con la misma logica de crear, SIN persistir nada.</summary>
    Task<EstimacionHE> EstimarAsync(long inst, long personaId, IReadOnlyList<LineaAlta> lineas, CancellationToken ct = default);

    Task<SolicitudHoraExtraDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorProponenteAsync(long inst, long proponentePersonaId,
        EstadoSolicitudHoraExtra? estado = null, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorInstitucionAsync(long inst, EstadoSolicitudHoraExtra? estado, CancellationToken ct = default);

    /// <summary>Solicitudes EnAprobacion cuyo NivelActual tiene un paso Pendiente de la persona aprobadora; todas=true (admin) devuelve todas.</summary>
    Task<(IReadOnlyList<ItemBandejaHE> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default);

    /// <summary>Aprueba el nivel actual (cualquiera del nivel lo satisface). El proponente nunca aprueba (separacion de deberes).</summary>
    Task<ResultadoResolucionHE> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default);

    Task<ResultadoResolucionHE> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default);

    /// <summary>Cancelacion condicional: solo prospera si sigue EnAprobacion (la autorizacion del actor la resuelve el endpoint).</summary>
    Task<ResultadoResolucionHE> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default);

    /// <summary>
    /// Resumen de horas y costo por persona y por unidad: solo solicitudes Aprobada, solo lineas con Fecha en [desde, hasta],
    /// agrupado por la UnidadId snapshot de la cabecera y con el CostoEstimado persistido por linea.
    /// </summary>
    Task<ResumenHE> ResumenAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct = default);
}
