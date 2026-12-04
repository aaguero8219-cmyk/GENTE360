namespace Gente360.Dominio.Constancias;

/// <summary>Genera el PDF de una constancia. La implementacion (QuestPDF) vive fuera del dominio.</summary>
public interface IGeneradorConstanciaPdf
{
    /// <summary>
    /// Genera el PDF. Con <paramref name="conQrVerificacion"/> en true (por defecto, constancia simple del Inc 13)
    /// incluye el bloque de verificacion con QR a la pagina publica de GENTE360. En false (constancia OFICIAL que
    /// RUBRICA firma, Inc 14) se omite ese bloque: la autenticidad la aporta el sello/QR propio de RUBRICA.
    /// </summary>
    byte[] Generar(DatosConstancia datos, bool conQrVerificacion = true);
}
