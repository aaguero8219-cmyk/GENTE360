using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>Crear (con snapshot de la cadena), consultas y cancelar (T3); Bandeja, Aprobar y Rechazar (transaccionales) llegan en T4.</summary>
public sealed class SolicitudAccionPersonalRepositorio(Gente360DbContext db) : ISolicitudAccionPersonalRepositorio
{
    public async Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inst = solicitud.InstitucionId;

        // SNAPSHOT: copia (orden, aprobador) de la cadena vigente del tipo; despues la solicitud ya no depende de la configuracion.
        var pasos = await (
            from t in db.TiposAccionPersonal.AsNoTracking()
            join p in db.PasosAprobacionTipo.AsNoTracking() on new { Id = t.TipoAprobacionId, t.InstitucionId } equals new { Id = p.TipoAprobacionId, p.InstitucionId }
            where t.InstitucionId == inst && t.Id == solicitud.TipoAccionPersonalId
            orderby p.Orden, p.AprobadorPersonaId
            select new { p.Orden, p.AprobadorPersonaId }).ToListAsync(ct);
        if (pasos.Count == 0) throw new InvalidOperationException("El tipo de aprobaci\u00f3n no tiene pasos.");

        db.SolicitudesAccionPersonal.Add(solicitud);
        await db.SaveChangesAsync(ct);
        db.AprobacionesAccion.AddRange(pasos.Select(p => new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = solicitud.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacion.Pendiente,
        }));
        Registrar(inst, solicitud.Id, "accion_personal_propuesta", usuarioId, new
        {
            personaId = solicitud.PersonaId, tipoAccionPersonalId = solicitud.TipoAccionPersonalId,
            fechaEfectiva = solicitud.FechaEfectiva.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            pasos = pasos.Select(p => new { orden = p.Orden, aprobadorPersonaId = p.AprobadorPersonaId }),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return solicitud.Id;
    }

    public async Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var s = await db.SolicitudesAccionPersonal.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return null;
        var cadena = await db.AprobacionesAccion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        return new SolicitudAccionDetalle(s, cadena);
    }

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitadoPor == solicitadoPor)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public Task<IReadOnlyList<SolicitudAccionPersonal>> BandejaAsync(long inst, long personaAprobadoraId, int pagina, int tamano, CancellationToken ct = default) => throw new NotImplementedException("T4");
    public Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long personaAprobadoraId, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException("T4");
    public Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default) => throw new NotImplementedException("T4");

    /// <summary>Cancelacion condicional: solo prospera si la solicitud sigue EnAprobacion (la autorizacion del actor la resuelve el endpoint).</summary>
    public async Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.SolicitudesAccionPersonal.AnyAsync(x => x.InstitucionId == inst && x.Id == id, ct))
            return ResultadoResolucionAccion.NoEncontrada;
        var ahora = DateTimeOffset.UtcNow;
        var n = await db.SolicitudesAccionPersonal
            .Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoSolicitudAccion.EnAprobacion)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Estado, EstadoSolicitudAccion.Cancelada)
                .SetProperty(x => x.ResueltoPor, usuarioId)
                .SetProperty(x => x.FechaResolucion, ahora), ct);
        if (n == 0) return ResultadoResolucionAccion.EstadoInvalido;
        Registrar(inst, id, "accion_personal_cancelada", usuarioId, new { estado = EstadoSolicitudAccion.Cancelada.ToString() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    private void Registrar(long inst, long id, string accion, long usuarioId, object valor) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudAccionPersonal).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
