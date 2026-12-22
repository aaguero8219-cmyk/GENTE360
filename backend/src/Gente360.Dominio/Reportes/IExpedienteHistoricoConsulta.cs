namespace Gente360.Dominio.Reportes;

/// <summary>Consulta por persona del historico consolidado del expediente (hoja de servicios, Inc 24).</summary>
public interface IExpedienteHistoricoConsulta
{
    Task<ExpedienteHistorico> ObtenerAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default);
}
