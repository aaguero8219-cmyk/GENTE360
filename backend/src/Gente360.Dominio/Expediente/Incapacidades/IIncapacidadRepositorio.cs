using Gente360.Dominio.Expediente.Antiguedad;

namespace Gente360.Dominio.Expediente.Incapacidades;

public interface IIncapacidadRepositorio
{
    /// <summary>Crea la incapacidad y, si se indica, el periodo no computable, en una sola transaccion.</summary>
    Task<ResultadoIncapacidad> AgregarAsync(Incapacidad inc, PeriodoNoComputable? periodoACrear, long usuarioId, CancellationToken ct = default);
    Task<Incapacidad?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<Incapacidad>> ListarDePersonaAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Marca la incapacidad como anulada (y cierra/retira su periodo no computable asociado).</summary>
    Task AnularAsync(Incapacidad inc, long usuarioId, string motivo, CancellationToken ct = default);
}
