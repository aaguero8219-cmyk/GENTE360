using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.AccionesPersonal;

public sealed class TipoAprobacionRepositorio(Gente360DbContext db) : ITipoAprobacionRepositorio
{
    public async Task<IReadOnlyList<TipoAprobacion>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default) =>
        await db.TiposAprobacion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivos || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task<(TipoAprobacion Tipo, IReadOnlyList<PasoAprobacionTipo> Pasos)?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var tipo = await db.TiposAprobacion.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (tipo is null) return null;
        var pasos = await db.PasosAprobacionTipo.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.TipoAprobacionId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        return (tipo, pasos);
    }

    public async Task<long> CrearAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposAprobacion.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo.InstitucionId, tipo.Id, "tipo_aprobacion_alta", usuarioId, new { nombre = tipo.Nombre, activo = tipo.Activo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposAprobacion.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo.InstitucionId, tipo.Id, "tipo_aprobacion_modificacion", usuarioId, new { nombre = tipo.Nombre, activo = tipo.Activo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReemplazarPasosAsync(long inst, long tipoId, IReadOnlyList<(int Orden, long PersonaId)> pasos, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.PasosAprobacionTipo.Where(x => x.InstitucionId == inst && x.TipoAprobacionId == tipoId).ExecuteDeleteAsync(ct);
        db.PasosAprobacionTipo.AddRange(pasos.Select(p => new PasoAprobacionTipo
        {
            InstitucionId = inst, TipoAprobacionId = tipoId, Orden = p.Orden, AprobadorPersonaId = p.PersonaId,
        }));
        Registrar(inst, tipoId, "tipo_aprobacion_pasos", usuarioId,
            new { pasos = pasos.OrderBy(p => p.Orden).ThenBy(p => p.PersonaId).Select(p => new { orden = p.Orden, personaId = p.PersonaId }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(long inst, long id, string accion, long usuarioId, object valor) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoAprobacion).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
