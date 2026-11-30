using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Permisos;

public sealed class TipoPermisoRepositorio(Gente360DbContext db) : ITipoPermisoRepositorio
{
    public async Task<IReadOnlyList<TipoPermiso>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) =>
        await db.TiposPermiso.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivos || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public Task<TipoPermiso?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.TiposPermiso.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<long> CrearAsync(TipoPermiso tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposPermiso.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_permiso_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoPermiso tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposPermiso.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_permiso_modificacion", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(TipoPermiso t, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = t.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoPermiso).ToLowerInvariant(),
        EntidadId = t.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            codigo = t.Codigo, nombre = t.Nombre, unidad = t.UnidadMedida.ToString(), conGoce = t.ConGoce,
            afectaAntiguedad = t.AfectaAntiguedad, topeAnual = t.TopeAnual, activo = t.Activo,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
