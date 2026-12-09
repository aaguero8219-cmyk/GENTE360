using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.HorasExtra;

public sealed class CadenaHorasExtraRepositorio(Gente360DbContext db) : ICadenaHorasExtraRepositorio
{
    public async Task<IReadOnlyList<TipoAprobacionHorasExtra>> ListarAsync(long inst, bool soloActivas, CancellationToken ct = default) =>
        await db.TiposAprobacionHorasExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (!soloActivas || x.Activo))
            .OrderBy(x => x.Nombre).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task<(TipoAprobacionHorasExtra Tipo, IReadOnlyList<PasoAprobacionHorasExtra> Pasos)?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var tipo = await db.TiposAprobacionHorasExtra.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (tipo is null) return null;
        var pasos = await db.PasosAprobacionHorasExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.TipoAprobacionId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        return (tipo, pasos);
    }

    public async Task<long> CrearAsync(TipoAprobacionHorasExtra tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.TiposAprobacionHorasExtra.Add(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo.InstitucionId, tipo.Id, "cadena_horas_extra_alta", usuarioId,
            new { nombre = tipo.Nombre, codigo = tipo.Codigo, activo = tipo.Activo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return tipo.Id;
    }

    public async Task ActualizarAsync(TipoAprobacionHorasExtra tipo, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(tipo).State == EntityState.Detached) db.TiposAprobacionHorasExtra.Update(tipo);
        await db.SaveChangesAsync(ct);
        Registrar(tipo.InstitucionId, tipo.Id, "cadena_horas_extra_modificacion", usuarioId,
            new { nombre = tipo.Nombre, codigo = tipo.Codigo, activo = tipo.Activo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ReemplazarPasosAsync(long inst, long tipoId, IReadOnlyList<(int Orden, long PersonaId)> pasos, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.PasosAprobacionHorasExtra.Where(x => x.InstitucionId == inst && x.TipoAprobacionId == tipoId).ExecuteDeleteAsync(ct);
        db.PasosAprobacionHorasExtra.AddRange(pasos.Select(p => new PasoAprobacionHorasExtra
        {
            InstitucionId = inst, TipoAprobacionId = tipoId, Orden = p.Orden, AprobadorPersonaId = p.PersonaId,
        }));
        Registrar(inst, tipoId, "cadena_horas_extra_pasos", usuarioId,
            new { pasos = pasos.OrderBy(p => p.Orden).ThenBy(p => p.PersonaId).Select(p => new { orden = p.Orden, personaId = p.PersonaId }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(long inst, long id, string accion, long usuarioId, object valor) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(TipoAprobacionHorasExtra).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
