using System.Text.Json;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Organigrama;

public sealed class SnapshotCadenaRepositorio(Gente360DbContext db) : ISnapshotCadenaRepositorio
{
    public async Task GuardarAsync(long inst, long usuarioId, string entidadTipo, long entidadId, CadenaAprobacionResuelta cadena, DateOnly fecha, CancellationToken ct)
    {
        db.SnapshotsCadenaAprobacion.Add(new SnapshotCadenaAprobacion
        {
            InstitucionId = inst, EntidadTipo = entidadTipo, EntidadId = entidadId, FechaResolucion = fecha,
            CadenaJson = JsonSerializer.Serialize(cadena), RegistradoPor = usuarioId, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SnapshotCadenaAprobacion>> ListarAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct) =>
        await db.SnapshotsCadenaAprobacion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.EntidadTipo == entidadTipo && x.EntidadId == entidadId)
            .OrderBy(x => x.Id).ToListAsync(ct);
}
