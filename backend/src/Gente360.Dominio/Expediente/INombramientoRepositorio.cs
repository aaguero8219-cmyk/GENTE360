namespace Gente360.Dominio.Expediente;

public enum ResultadoNombramiento { Creado, PersonaInexistente, UnidadInvalida, Solapado, PlazaInvalida, PlazaOcupada, JornadaInvalida,
    SustitutoNoInterino, PlazaConSustituto, SustitutoTraslapado, SustitutoExcedeAusencia }

public enum ResultadoCese { Cesada, PersonaInexistente, SinNombramientoVigente, FechaInvalida }

public interface INombramientoRepositorio
{
    /// <summary>Nombramiento cuyo rango [desde, hasta) contiene la fecha (unico por la restriccion de exclusion).</summary>
    Task<Nombramiento?> VigenteEnAsync(long institucionId, long personaId, DateOnly fecha, CancellationToken ct = default);

    /// <summary>Historial completo ordenado por inicio de vigencia.</summary>
    Task<IReadOnlyList<Nombramiento>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);

    /// <summary>Alta + bitacora en una transaccion. Un rango que cruza otro de la misma persona -> Solapado.</summary>
    Task<(ResultadoNombramiento Resultado, Nombramiento? Nombramiento)> CrearAsync(
        long institucionId, long? usuarioId, Nombramiento datos, CancellationToken ct = default);

    /// <summary>
    /// Cese atomico: registra el cese, cierra el nombramiento vigente (VigenciaHasta = fecha) y pasa la persona
    /// de Activo a Pasivo, con bitacora. Condicional: solo el primer cese concurrente prospera. Persona no Activa
    /// o sin nombramiento vigente a esa fecha -> SinNombramientoVigente; fecha no posterior al inicio -> FechaInvalida.
    /// </summary>
    Task<(ResultadoCese Resultado, Cese? Cese)> CesarAsync(
        long institucionId, long? usuarioId, long personaId, string motivo, DateOnly fecha, string? numeroAccionPersonal,
        CancellationToken ct = default);
}
