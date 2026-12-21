namespace Gente360.Dominio.Documentos;

public enum ResultadoDocumento { Creado, PersonaInexistente, TipoDocumentalInvalido }

public interface IDocumentoRepositorio
{
    /// <summary>El tipo documental existe, esta activo y es de la institucion.</summary>
    Task<bool> TipoDocumentalValidoAsync(long institucionId, long tipoDocumentalId, CancellationToken ct = default);

    /// <summary>Alta de metadatos + bitacora en una transaccion. Persona o tipo invalidos se reportan sin escribir.</summary>
    Task<ResultadoDocumento> AgregarAsync(long institucionId, long? usuarioId, Documento documento, CancellationToken ct = default);

    Task<IReadOnlyList<Documento>> ListarAsync(long institucionId, long personaId, string? entidadTipo = null, long? entidadId = null, CancellationToken ct = default);

    /// <summary>Un documento por id dentro de la institucion (sin seguimiento). Null si no existe.</summary>
    Task<Documento?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);
}
