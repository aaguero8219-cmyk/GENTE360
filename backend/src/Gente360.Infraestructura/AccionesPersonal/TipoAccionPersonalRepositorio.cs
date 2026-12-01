using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.AccionesPersonal;

public sealed class TipoAccionPersonalRepositorio(Gente360DbContext db) : ITipoAccionPersonalRepositorio
{
    public async Task<IReadOnlyList<TipoAccionPersonal>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) =>
        await db.TiposAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivos || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public Task<TipoAccionPersonal?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.TiposAccionPersonal.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<long> CrearAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposAccionPersonal.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_accion_personal_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposAccionPersonal.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_accion_personal_modificacion", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(TipoAccionPersonal t, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = t.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoAccionPersonal).ToLowerInvariant(),
        EntidadId = t.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            codigo = t.Codigo, nombre = t.Nombre, clase = t.Clase.ToString(), tipoAprobacionId = t.TipoAprobacionId, activo = t.Activo,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
