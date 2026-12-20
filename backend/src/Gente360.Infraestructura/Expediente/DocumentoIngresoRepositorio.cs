using System.Globalization;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class DocumentoIngresoRepositorio(Gente360DbContext db) : IDocumentoIngresoRepositorio
{
    public async Task<IReadOnlyList<DocumentoIngreso>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.DocumentosIngreso.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId)
            .OrderBy(x => x.Tipo).ThenByDescending(x => x.FechaRegistro)
            .ToListAsync(ct);

    public Task<DocumentoIngreso?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
        db.DocumentosIngreso.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct);

    public async Task RegistrarAsync(long institucionId, DocumentoIngreso registro, Documento? adjunto, long actorId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (adjunto is not null)
        {
            adjunto.InstitucionId = institucionId;
            db.Documentos.Add(adjunto);
            await db.SaveChangesAsync(ct);
            registro.DocumentoId = adjunto.Id;
        }
        registro.InstitucionId = institucionId;
        registro.Estado = EstadoDocumentoIngreso.Registrado;
        registro.RegistradoPor = actorId;
        registro.FechaRegistro = DateTimeOffset.UtcNow;
        db.DocumentosIngreso.Add(registro);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(Bitacora(institucionId, actorId, "documento_ingreso_alta", registro.Id));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<ResultadoAnulacionIngreso> AnularAsync(long institucionId, long id, string motivo, long actorId, CancellationToken ct = default)
    {
        var fila = await db.DocumentosIngreso.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct);
        if (fila is null) return ResultadoAnulacionIngreso.NoExiste;
        if (fila.Estado == EstadoDocumentoIngreso.Anulado) return ResultadoAnulacionIngreso.YaAnulado;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        fila.Estado = EstadoDocumentoIngreso.Anulado;
        fila.MotivoAnulacion = motivo;
        fila.AnuladoPor = actorId;
        fila.FechaAnulacion = DateTimeOffset.UtcNow;
        db.Bitacora.Add(Bitacora(institucionId, actorId, "documento_ingreso_anulado", fila.Id));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoAnulacionIngreso.Anulado;
    }

    private static Bitacora Bitacora(long institucionId, long actorId, string accion, long id) => new()
    {
        InstitucionId = institucionId,
        UsuarioId = actorId,
        Accion = accion,
        Entidad = "documento_ingreso",
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        Fecha = DateTimeOffset.UtcNow,
    };
}
