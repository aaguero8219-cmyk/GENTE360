using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Constancias;

public sealed class SolicitudConstanciaOficialRepositorio(Gente360DbContext db) : ISolicitudConstanciaOficialRepositorio
{
    public async Task CrearSolicitadaAsync(SolicitudConstanciaOficial s, long actorId, CancellationToken ct = default)
    {
        s.Estado = EstadoConstanciaOficial.Solicitada;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.SolicitudesConstanciaOficial.Add(s);
            await db.SaveChangesAsync(ct);
            Registrar(s, "constancia_oficial_solicitada", actorId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Indice unico parcial ux_constancia_oficial_pendiente: una pendiente por (persona, tipo).
            db.Entry(s).State = EntityState.Detached;
            throw new ConstanciaOficialDuplicadaException(s.PersonaId, s.Tipo);
        }
    }

    public async Task<IReadOnlyList<ItemBandejaConstanciaOficial>> BandejaAsync(long inst, CancellationToken ct = default)
    {
        var consulta =
            from s in db.SolicitudesConstanciaOficial.AsNoTracking()
            join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
            where s.InstitucionId == inst && p.InstitucionId == inst && s.Estado == EstadoConstanciaOficial.Solicitada
            orderby s.FechaSolicitud, s.Id
            select new { Solicitud = s, p.Nombre, p.PrimerApellido, p.SegundoApellido };
        var filas = await consulta.ToListAsync(ct);
        return filas.Select(f => new ItemBandejaConstanciaOficial(f.Solicitud,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))))).ToList();
    }

    public async Task<IReadOnlyList<SolicitudConstanciaOficial>> MisAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesConstanciaOficial.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaSolicitud).ThenByDescending(x => x.Id).ToListAsync(ct);

    public Task<SolicitudConstanciaOficial?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesConstanciaOficial.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public Task<bool> MarcarEnFirmaAsync(long inst, long id, long solicitudFirmaId, long emitidaPor, CancellationToken ct = default) =>
        Transicionar(inst, id, [EstadoConstanciaOficial.Solicitada], EstadoConstanciaOficial.EnFirma,
            "constancia_oficial_en_firma", emitidaPor, s =>
            {
                s.SolicitudFirmaId = solicitudFirmaId;
                s.EmitidaPor = emitidaPor;
            }, ct);

    public Task<bool> MarcarFirmadaAsync(long inst, long id, long documentoFirmadoId, DateTimeOffset fechaFirma, CancellationToken ct = default) =>
        Transicionar(inst, id, [EstadoConstanciaOficial.EnFirma], EstadoConstanciaOficial.Firmada,
            "constancia_oficial_firmada", null, s =>
            {
                s.DocumentoFirmadoId = documentoFirmadoId;
                s.FechaFirma = fechaFirma;
            }, ct);

    public Task<bool> RechazarAsync(long inst, long id, long actorId, string motivo, CancellationToken ct = default) =>
        Transicionar(inst, id, [EstadoConstanciaOficial.Solicitada, EstadoConstanciaOficial.EnFirma],
            EstadoConstanciaOficial.Rechazada, "constancia_oficial_rechazada", actorId, s => s.MotivoRechazo = motivo, ct);

    public async Task<bool> RegistrarFirmaNoCompletadaAsync(long inst, long id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await db.SolicitudesConstanciaOficial.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return false;
        if (s.Estado == EstadoConstanciaOficial.EnFirma)
        {
            // "Queda pendiente": vuelve a Solicitada para que RH re-emita, salvo que ya exista otra pendiente del mismo
            // (persona, tipo) -> el indice unico parcial lo prohibe; en ese caso se deja el rastro sin cambiar el estado.
            var hayPendiente = await db.SolicitudesConstanciaOficial.AnyAsync(
                x => x.InstitucionId == inst && x.PersonaId == s.PersonaId && x.Tipo == s.Tipo
                    && x.Estado == EstadoConstanciaOficial.Solicitada && x.Id != s.Id, ct);
            if (!hayPendiente)
            {
                s.Estado = EstadoConstanciaOficial.Solicitada;
                s.SolicitudFirmaId = null;
                s.EmitidaPor = null;
            }
        }
        // Actor = sistema (UsuarioId nulo): lo invoca el callback de RUBRICA, que no trae JWT.
        Registrar(s, "constancia_oficial_firma_no_completada", null);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Guard de estado dentro de la transaccion: solo se transiciona desde los estados permitidos.</summary>
    private async Task<bool> Transicionar(long inst, long id, EstadoConstanciaOficial[] desde, EstadoConstanciaOficial hacia,
        string accion, long? actorId, Action<SolicitudConstanciaOficial> aplicar, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await db.SolicitudesConstanciaOficial.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null || !desde.Contains(s.Estado)) return false;
        s.Estado = hacia;
        aplicar(s);
        Registrar(s, accion, actorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private void Registrar(SolicitudConstanciaOficial s, string accion, long? actorId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = s.InstitucionId,
        UsuarioId = actorId,
        Accion = accion,
        Entidad = nameof(SolicitudConstanciaOficial).ToLowerInvariant(),
        EntidadId = s.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            personaId = s.PersonaId, tipo = s.Tipo.ToString(), estado = s.Estado.ToString(),
            solicitudFirmaId = s.SolicitudFirmaId, documentoId = s.DocumentoFirmadoId, motivo = s.MotivoRechazo,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
