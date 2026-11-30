using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class ProgramaVacacionesRepositorio(Gente360DbContext db) : IProgramaVacacionesRepositorio
{
    public async Task<long> CrearAsync(ProgramaVacaciones p, long usuarioId, CancellationToken ct = default)
    {
        foreach (var t in p.Tramos) t.InstitucionId = p.InstitucionId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ProgramasVacaciones.Add(p);
        await db.SaveChangesAsync(ct);
        Registrar(p, "programa_vacaciones_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return p.Id;
    }

    public Task<ProgramaVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.ProgramasVacaciones.AsNoTracking().Include(x => x.Tramos.OrderBy(t => t.DesdeMeses))
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<ProgramaVacaciones>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.ProgramasVacaciones.AsNoTracking().Include(x => x.Tramos.OrderBy(t => t.DesdeMeses))
            .Where(x => x.InstitucionId == inst).OrderBy(x => x.Nombre).ToListAsync(ct);

    public async Task ActualizarAsync(ProgramaVacaciones p, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var actual = await db.ProgramasVacaciones.Include(x => x.Tramos)
            .FirstOrDefaultAsync(x => x.InstitucionId == p.InstitucionId && x.Id == p.Id, ct)
            ?? throw new InvalidOperationException("Programa de vacaciones inexistente.");
        actual.Nombre = p.Nombre;
        actual.Activo = p.Activo;
        // Se eliminan primero los tramos viejos (evita chocar con el indice unico programa+desde_meses).
        db.TramosVacaciones.RemoveRange(actual.Tramos);
        await db.SaveChangesAsync(ct);
        actual.Tramos.Clear();
        foreach (var t in p.Tramos)
            actual.Tramos.Add(new TramoVacaciones { InstitucionId = actual.InstitucionId, DesdeMeses = t.DesdeMeses, DiasHabilesPorAnio = t.DiasHabilesPorAnio });
        await db.SaveChangesAsync(ct);
        Registrar(actual, "programa_vacaciones_cambio", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DesactivarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await db.ProgramasVacaciones.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct)
            ?? throw new InvalidOperationException("Programa de vacaciones inexistente.");
        p.Activo = false;
        await db.SaveChangesAsync(ct);
        Registrar(p, "programa_vacaciones_baja", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(ProgramaVacaciones p, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = p.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(ProgramaVacaciones).ToLowerInvariant(),
        EntidadId = p.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { nombre = p.Nombre, activo = p.Activo, tramos = p.Tramos.Count }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
