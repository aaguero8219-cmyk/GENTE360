using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class AprobadorVacacionesRepositorio(Gente360DbContext db) : IAprobadorVacacionesRepositorio
{
    public async Task<IReadOnlyList<AprobadorVacaciones>> ListarPorUnidadAsync(long inst, long unidadId, CancellationToken ct = default) =>
        await db.AprobadoresVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.UnidadId == unidadId).OrderBy(x => x.Id).ToListAsync(ct);

    public async Task<long> AgregarAsync(AprobadorVacaciones a, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.AprobadoresVacaciones.Add(a);
        await db.SaveChangesAsync(ct);
        Registrar(a, "aprobador_vacaciones_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return a.Id;
    }

    public async Task EliminarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await db.AprobadoresVacaciones.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct)
            ?? throw new InvalidOperationException("Aprobador de vacaciones inexistente.");
        db.AprobadoresVacaciones.Remove(a);
        await db.SaveChangesAsync(ct);
        Registrar(a, "aprobador_vacaciones_baja", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlySet<long>> UnidadesDePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        (await db.AprobadoresVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId).Select(x => x.UnidadId).ToListAsync(ct)).ToHashSet();

    private void Registrar(AprobadorVacaciones a, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = a.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(AprobadorVacaciones).ToLowerInvariant(),
        EntidadId = a.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { unidadId = a.UnidadId, personaId = a.PersonaId }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
