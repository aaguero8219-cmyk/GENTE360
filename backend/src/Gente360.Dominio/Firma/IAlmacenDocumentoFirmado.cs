namespace Gente360.Dominio.Firma;

/// <summary>
/// Archiva en el expediente el PDF firmado que entrego RUBRICA: lo guarda en el almacen de objetos y lo registra como
/// Documento del tipo documental que corresponde a <paramref name="tipo"/>. La huella ya viene verificada contra los
/// bytes por el callback. Devuelve el id del Documento creado. Requiere el contexto de institucion ya fijado (RLS).
/// </summary>
public interface IAlmacenDocumentoFirmado
{
    Task<long> GuardarAsync(long inst, TipoFirma tipo, long personaId, string nombreArchivo, byte[] pdf,
        string huella, CancellationToken ct = default);
}
