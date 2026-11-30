using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class FeriadoRepositorio(Gente360DbContext db) : IFeriadoRepositorio
{
    public async Task<long> CrearAsync(Feriado f, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Feriados.Add(f);
        await db.SaveChangesAsync(ct);
        Registrar(f, "feriado_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return f.Id;
    }

    public Task<Feriado?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.Feriados.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<Feriado>> ListarAsync(long inst, int? anio, CancellationToken ct = default)
    {
        var q = db.Feriados.AsNoTracking().Where(x => x.InstitucionId == inst);
        if (anio is { } a)
        {
            var desde = new DateOnly(a, 1, 1);
            var hasta = new DateOnly(a, 12, 31);
            q = q.Where(x => x.Fecha >= desde && x.Fecha <= hasta);
        }
        return await q.OrderBy(x => x.Fecha).ToListAsync(ct);
    }

    public async Task ActualizarAsync(Feriado f, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var actual = await db.Feriados.FirstOrDefaultAsync(x => x.InstitucionId == f.InstitucionId && x.Id == f.Id, ct)
            ?? throw new InvalidOperationException("Feriado inexistente.");
        actual.Fecha = f.Fecha;
        actual.Nombre = f.Nombre;
        actual.Activo = f.Activo;
        await db.SaveChangesAsync(ct);
        Registrar(actual, "feriado_cambio", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DesactivarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var f = await db.Feriados.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct)
            ?? throw new InvalidOperationException("Feriado inexistente.");
        f.Activo = false;
        await db.SaveChangesAsync(ct);
        Registrar(f, "feriado_baja", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlySet<DateOnly>> FechasActivasAsync(long inst, int anioDesde, int anioHasta, CancellationToken ct = default)
    {
        var desde = new DateOnly(anioDesde, 1, 1);
        var hasta = new DateOnly(anioHasta, 12, 31);
        var fechas = await db.Feriados.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Activo && x.Fecha >= desde && x.Fecha <= hasta)
            .Select(x => x.Fecha).ToListAsync(ct);
        return fechas.ToHashSet();
    }

    private void Registrar(Feriado f, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = f.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(Feriado).ToLowerInvariant(),
        EntidadId = f.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { fecha = f.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), nombre = f.Nombre, activo = f.Activo }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
