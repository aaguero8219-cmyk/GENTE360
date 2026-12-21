using System.Globalization;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Documentos;

public sealed class DocumentoRepositorio(Gente360DbContext db) : IDocumentoRepositorio
{
    public Task<bool> TipoDocumentalValidoAsync(long institucionId, long tipoDocumentalId, CancellationToken ct = default) =>
        db.TiposDocumentales.AnyAsync(t => t.Id == tipoDocumentalId && t.InstitucionId == institucionId && t.Activo, ct);

    public async Task<ResultadoDocumento> AgregarAsync(long institucionId, long? usuarioId, Documento documento, CancellationToken ct = default)
    {
        if (!await db.Personas.AnyAsync(p => p.Id == documento.PersonaId && p.InstitucionId == institucionId, ct)) return ResultadoDocumento.PersonaInexistente;
        if (!await TipoDocumentalValidoAsync(institucionId, documento.TipoDocumentalId, ct)) return ResultadoDocumento.TipoDocumentalInvalido;
        documento.InstitucionId = institucionId;
        documento.CreadoPor = usuarioId;
        documento.Fecha = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Documentos.Add(documento);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "documento_carga",
            Entidad = "documento",
            EntidadId = documento.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = $"{{\"personaId\":{documento.PersonaId},\"tipoDocumentalId\":{documento.TipoDocumentalId},\"huellaSha256\":\"{documento.HuellaSha256}\",\"tamanoBytes\":{documento.TamanoBytes}}}",
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoDocumento.Creado;
    }

    public async Task<IReadOnlyList<Documento>> ListarAsync(long institucionId, long personaId, string? entidadTipo = null, long? entidadId = null, CancellationToken ct = default)
    {
        var q = db.Documentos.AsNoTracking().Where(d => d.InstitucionId == institucionId && d.PersonaId == personaId);
        if (entidadTipo is not null && entidadId is not null)
            q = q.Where(d => d.EntidadTipo == entidadTipo && d.EntidadId == entidadId);
        return await q.OrderBy(d => d.Id).ToListAsync(ct);
    }

    public Task<Documento?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
        db.Documentos.AsNoTracking().FirstOrDefaultAsync(d => d.InstitucionId == institucionId && d.Id == id, ct);
}
