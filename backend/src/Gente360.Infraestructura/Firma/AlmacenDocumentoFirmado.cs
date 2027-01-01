using Gente360.Dominio.Documentos;
using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Infraestructura.Firma;

/// <inheritdoc />
public sealed class AlmacenDocumentoFirmado(
    Gente360DbContext db, IAlmacenObjetos almacen, IDocumentoRepositorio documentos) : IAlmacenDocumentoFirmado
{
    public async Task<long> GuardarAsync(long inst, TipoFirma tipo, long personaId, string nombreArchivo, byte[] pdf,
        string huella, CancellationToken ct = default)
    {
        var tipoDocumentalId = await TiposDocumentalesFirma.AsegurarAsync(db, inst, tipo, ct);

        string referencia;
        await using (var ms = new MemoryStream(pdf, writable: false))
            referencia = await almacen.GuardarAsync(ms, nombreArchivo, ct);

        var documento = new Documento
        {
            InstitucionId = inst,
            PersonaId = personaId,
            TipoDocumentalId = tipoDocumentalId,
            Nombre = nombreArchivo,
            HuellaSha256 = huella,
            ReferenciaObjeto = referencia,
            TamanoBytes = pdf.LongLength,
            // Inc 38: la resolucion salarial lleva montos -> confidencial (la compuerta de documentos la restringe).
            Confidencialidad = tipo == TipoFirma.ResolucionAccionSalarial ? NivelConfidencialidad.Confidencial : NivelConfidencialidad.Normal,
        };
        // Actor = sistema (UsuarioId nulo): el callback de RUBRICA no trae JWT. AgregarAsync audita documento_carga.
        var resultado = await documentos.AgregarAsync(inst, null, documento, ct);
        if (resultado != ResultadoDocumento.Creado)
            throw new InvalidOperationException(
                $"No se pudo archivar el PDF firmado (persona {personaId}, instituci\u00f3n {inst}): {resultado}.");
        return documento.Id;
    }
}
