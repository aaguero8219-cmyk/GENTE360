using Gente360.Dominio.Documentos;

namespace Gente360.Dominio.Expediente;

public enum ResultadoAnulacionIngreso { Anulado, NoExiste, YaAnulado }

public interface IDocumentoIngresoRepositorio
{
    Task<IReadOnlyList<DocumentoIngreso>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default);
    Task<DocumentoIngreso?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);
    Task RegistrarAsync(long institucionId, DocumentoIngreso registro, Documento? adjunto, long actorId, CancellationToken ct = default);
    Task<ResultadoAnulacionIngreso> AnularAsync(long institucionId, long id, string motivo, long actorId, CancellationToken ct = default);
}
