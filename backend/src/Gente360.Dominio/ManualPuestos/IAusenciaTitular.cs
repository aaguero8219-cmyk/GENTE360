namespace Gente360.Dominio.ManualPuestos;

public enum ResultadoAusencia { Ok, PlazaInexistente, SinTitularEnPropiedad, YaHayAusenciaAbierta,
    FechaInvalida, AusenciaInexistente, AusenciaCerrada, SustitutoVigente }

/// <summary>
/// Ausencia temporal del titular en propiedad de una plaza (spec Inc 30 §6.4 y §12.1). Mientras está activa, la plaza
/// admite un nombramiento interino derivado como sustitución. Toda operación bloquea la fila de la plaza dentro de su
/// transacción antes de evaluar las reglas. La ausencia no se borra: se cierra con el reintegro.
/// </summary>
public interface IAusenciaTitular
{
    /// <summary>
    /// Registra la ausencia del titular: exige un nombramiento ordinario vigente en <paramref name="desde"/> con
    /// condición Propiedad y que la plaza no tenga otra ausencia abierta. <paramref name="motivo"/> es obligatorio
    /// (1 a 120 caracteres; en blanco lanza <see cref="ArgumentException"/>: el endpoint lo valida antes).
    /// </summary>
    Task<(ResultadoAusencia, AusenciaTitularPlaza?)> RegistrarAsync(long inst, long? usuarioId, long plazaId,
        DateOnly desde, string motivo, string? observacion, CancellationToken ct = default);

    /// <summary>Corrige motivo y observación de una ausencia aún abierta.</summary>
    Task<ResultadoAusencia> EditarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        string motivo, string? observacion, CancellationToken ct = default);

    /// <summary>
    /// Reintegro: cierra la ausencia con <paramref name="fecha"/> (no anterior a su inicio). Se rechaza si hay un
    /// sustituto cuya vigencia pasa de esa fecha (primero se cierra al sustituto).
    /// </summary>
    Task<ResultadoAusencia> ReintegrarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        DateOnly fecha, CancellationToken ct = default);
}
