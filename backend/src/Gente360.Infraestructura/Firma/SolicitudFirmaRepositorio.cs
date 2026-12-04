using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Firma;

public sealed class SolicitudFirmaRepositorio(Gente360DbContext db) : ISolicitudFirmaRepositorio
{
    public async Task CrearEnviadaAsync(SolicitudFirma s, long actorId, CancellationToken ct = default)
    {
        s.Estado = EstadoFirma.Enviada;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesFirma.Add(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, "firma_enviada", actorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<SolicitudFirma?> PorReferenciaAsync(long inst, string referencia, CancellationToken ct = default) =>
        db.SolicitudesFirma.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.ReferenciaExterna == referencia, ct);

    public Task<SolicitudFirma?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesFirma.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public Task<bool> MarcarFirmadaAsync(long inst, long id, long documentoId, Guid eventoId, CancellationToken ct = default) =>
        Cerrar(inst, id, EstadoFirma.Firmada, "firma_completada", null, documentoId, eventoId, ct);

    public Task<bool> MarcarNoCompletadaAsync(long inst, long id, Guid eventoId, CancellationToken ct = default) =>
        Cerrar(inst, id, EstadoFirma.NoCompletada, "firma_no_completada", null, null, eventoId, ct);

    public Task<bool> MarcarCanceladaAsync(long inst, long id, long actorId, CancellationToken ct = default) =>
        Cerrar(inst, id, EstadoFirma.Cancelada, "firma_cancelada", actorId, null, null, ct);

    private async Task<bool> Cerrar(long inst, long id, EstadoFirma estado, string accion, long? actorId,
        long? documentoId, Guid? eventoId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await db.SolicitudesFirma.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return false;
        s.Estado = estado;
        s.FechaCierre = DateTimeOffset.UtcNow;
        if (documentoId is not null) s.DocumentoFirmadoId = documentoId;
        if (eventoId is not null) s.EventoId = eventoId;
        Registrar(s, accion, actorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private void Registrar(SolicitudFirma s, string accion, long? actorId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = s.InstitucionId,
        UsuarioId = actorId,
        Accion = accion,
        Entidad = nameof(SolicitudFirma).ToLowerInvariant(),
        EntidadId = s.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            estado = s.Estado.ToString(), tipo = s.Tipo.ToString(), referencia = s.ReferenciaExterna,
            entidadTipo = s.EntidadTipo, entidadId = s.EntidadId, documentoId = s.DocumentoFirmadoId,
            eventoId = s.EventoId,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
