namespace Gente360.Dominio.Reportes;

/// <summary>Genera el PDF de la hoja de servicios (reporte historico del expediente, Inc 24).</summary>
public interface IGeneradorExpedienteHistoricoPdf
{
    byte[] Generar(ExpedienteHistorico datos);
}
