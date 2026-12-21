namespace Gente360.Dominio.Reportes;

/// <summary>Genera el libro Excel (.xlsx) del reporte historico del expediente (Inc 24).</summary>
public interface IGeneradorExpedienteHistoricoXls
{
    byte[] Generar(ExpedienteHistorico datos);
}
