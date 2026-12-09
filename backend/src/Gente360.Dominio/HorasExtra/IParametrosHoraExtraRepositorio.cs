namespace Gente360.Dominio.HorasExtra;

public interface IParametrosHoraExtraRepositorio
{
    /// <summary>La fila de la institucion o, si no existe, una instancia con los valores por defecto (sin persistir).</summary>
    Task<ParametrosHoraExtra> ObtenerOEfimeroAsync(long inst, CancellationToken ct = default);
    /// <summary>Upsert: una sola fila por institucion.</summary>
    Task GuardarAsync(long inst, ParametrosHoraExtra parametros, long usuarioId, CancellationToken ct = default);
}
