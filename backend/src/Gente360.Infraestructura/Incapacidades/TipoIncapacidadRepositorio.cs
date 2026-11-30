using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Incapacidades;

public sealed class TipoIncapacidadRepositorio(Gente360DbContext db) : ITipoIncapacidadRepositorio
{
    public async Task<IReadOnlyList<TipoIncapacidad>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) =>
        await db.TiposIncapacidad.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivos || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public Task<TipoIncapacidad?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.TiposIncapacidad.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<long> CrearAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposIncapacidad.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_incapacidad_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposIncapacidad.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo, "tipo_incapacidad_modificacion", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(TipoIncapacidad t, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = t.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoIncapacidad).ToLowerInvariant(),
        EntidadId = t.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            codigo = t.Codigo, nombre = t.Nombre, emisora = t.Emisora.ToString(), porcentajeSubsidio = t.PorcentajeSubsidio,
            diasComplemento = t.DiasComplemento, cuentaAntiguedad = t.CuentaAntiguedad, activo = t.Activo,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
