namespace Gente360.Dominio.ManualPuestos;

public enum ResultadoAusencia { Ok, PlazaInexistente, SinTitularEnPropiedad, YaHayAusenciaAbierta,
    FechaInvalida, AusenciaInexistente, AusenciaCerrada, SustitutoVigente }

/// <summary>
/// Ausencia temporal del titular en propiedad de una plaza (spec Inc 30 §6.4 y §12.1). Mientras está activa, la plaza
/// admite un nombramiento interino derivado como sustitución. Toda operación bloquea la fila de la plaza dentro de su
/// transacción antes de evaluar las reglas. La ausencia no se borra: se cierra con el reintegro. <c>Desde</c> y
/// <c>Hasta</c> son inclusivos (<c>Hasta</c> = último día ausente).
/// </summary>
public interface IAusenciaTitular
{
    /// <summary>
    /// Registra la ausencia del titular: exige un nombramiento ordinario en Propiedad vigente en <paramref name="desde"/>
    /// cuya persona siga siendo la titular hoy (si no, <see cref="ResultadoAusencia.SinTitularEnPropiedad"/>). Antes cierra
    /// las ausencias abiertas de personas que ya no son titulares de la plaza (cese o traslado sin reintegro) en el último
    /// día de su último nombramiento ordinario. Rechaza si el titular actual ya tiene una ausencia abierta
    /// (<see cref="ResultadoAusencia.YaHayAusenciaAbierta"/>) o si <paramref name="desde"/> no es posterior al fin de otra
    /// ausencia suya en la plaza (<see cref="ResultadoAusencia.FechaInvalida"/>). <paramref name="motivo"/> es obligatorio
    /// (1 a 120 caracteres; en blanco lanza <see cref="ArgumentException"/>: el endpoint lo valida antes).
    /// </summary>
    Task<(ResultadoAusencia, AusenciaTitularPlaza?)> RegistrarAsync(long inst, long? usuarioId, long plazaId,
        DateOnly desde, string motivo, string? observacion, CancellationToken ct = default);

    /// <summary>Corrige motivo y observación de una ausencia aún abierta.</summary>
    Task<ResultadoAusencia> EditarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        string motivo, string? observacion, CancellationToken ct = default);

    /// <summary>
    /// Reintegro: <paramref name="fecha"/> es el PRIMER día de regreso del titular (posterior al inicio de la ausencia; si no,
    /// <see cref="ResultadoAusencia.FechaInvalida"/>); la ausencia se cierra con <c>Hasta = fecha - 1</c>. Se rechaza si hay
    /// un sustituto abierto o con <c>VigenciaHasta &gt; fecha</c> (primero se cierra al sustituto).
    /// </summary>
    Task<ResultadoAusencia> ReintegrarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        DateOnly fecha, CancellationToken ct = default);
}
