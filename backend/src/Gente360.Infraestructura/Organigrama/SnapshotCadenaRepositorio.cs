using System.Text.Json;
using System.Text.Json.Serialization;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Organigrama;

public sealed class SnapshotCadenaRepositorio(Gente360DbContext db) : ISnapshotCadenaRepositorio
{
    /// <summary>Opciones unicas del snapshot: camelCase y enums como texto, para que la foto sea legible y reconstruible.</summary>
    public static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task GuardarAsync(long inst, long usuarioId, string entidadTipo, long entidadId, CadenaAprobacionResuelta cadena, DateOnly fecha, CancellationToken ct)
    {
        var snapshot = new SnapshotCadenaAprobacion
        {
            InstitucionId = inst, EntidadTipo = entidadTipo, EntidadId = entidadId, FechaResolucion = fecha,
            CadenaJson = JsonSerializer.Serialize(cadena, Opciones), RegistradoPor = usuarioId, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SnapshotsCadenaAprobacion.Add(snapshot);
        try { await db.SaveChangesAsync(ct); }
        catch
        {
            // No dejar la entidad fallida en estado Added dentro del DbContext scoped compartido (reintentaria el INSERT).
            db.Entry(snapshot).State = EntityState.Detached;
            throw;
        }
    }

    public async Task<IReadOnlyList<SnapshotCadenaAprobacion>> ListarAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct) =>
        await db.SnapshotsCadenaAprobacion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.EntidadTipo == entidadTipo && x.EntidadId == entidadId)
            .OrderBy(x => x.Id).ToListAsync(ct);
}
