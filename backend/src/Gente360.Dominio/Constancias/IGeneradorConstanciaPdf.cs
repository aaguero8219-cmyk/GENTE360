namespace Gente360.Dominio.Constancias;

/// <summary>Genera el PDF de una constancia. La implementacion (QuestPDF) vive fuera del dominio.</summary>
public interface IGeneradorConstanciaPdf
{
    byte[] Generar(DatosConstancia datos);
}
