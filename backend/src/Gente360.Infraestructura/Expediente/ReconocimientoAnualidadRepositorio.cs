using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class ReconocimientoAnualidadRepositorio(Gente360DbContext db) : IReconocimientoAnualidadRepositorio
{
    public async Task<IReadOnlyList<ReconocimientoAnualidad>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.ReconocimientosAnualidad.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId)
            .OrderBy(x => x.Rige).ThenBy(x => x.Id).ToListAsync(ct);

    public Task<ReconocimientoAnualidad?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
        db.ReconocimientosAnualidad.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct);

    public async Task<ResultadoAnualidad> AgregarAsync(ReconocimientoAnualidad r, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // El bloqueo de la persona serializa las altas concurrentes: el traslape se decide sobre lo ya confirmado.
        var existe = await db.Database.SqlQuery<long>(
            $"SELECT id AS \"Value\" FROM persona WHERE id = {r.PersonaId} AND institucion_id = {r.InstitucionId} FOR UPDATE").ToListAsync(ct);
        if (existe.Count == 0) return ResultadoAnualidad.PersonaInexistente;
        if (r.DocumentoId is { } doc && !await db.Documentos.AsNoTracking()
                .AnyAsync(d => d.InstitucionId == r.InstitucionId && d.PersonaId == r.PersonaId && d.Id == doc, ct))
            return ResultadoAnualidad.DocumentoInvalido;
        var activos = (await ListarAsync(r.InstitucionId, r.PersonaId, ct)).Where(x => x.Activo && x.Origen == r.Origen);
        var traslapa = r.Origen == OrigenAnualidad.Institucion
            ? activos.Any(x => x.PrimerAnio <= r.UltimoAnio && r.PrimerAnio <= x.UltimoAnio)
            : activos.Any(x => x.Desde <= r.Hasta && r.Desde <= x.Hasta);
        if (traslapa) return ResultadoAnualidad.Traslape;

        db.ReconocimientosAnualidad.Add(r);
        await db.SaveChangesAsync(ct);
        Registrar(r, "anualidad_registrada", r.RegistradoPor, null);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoAnualidad.Ok;
    }

    public async Task<ResultadoAnualidad> ResolverAsync(long institucionId, long id, EstadoAnualidad nuevo, long usuarioId, string? motivo,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await db.ReconocimientosAnualidad.FromSqlInterpolated(
                $"SELECT * FROM reconocimiento_anualidad WHERE id = {id} AND institucion_id = {institucionId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (r is null) return ResultadoAnualidad.PersonaInexistente;
        var anterior = r.Estado;
        var permitido = nuevo == EstadoAnualidad.Anulado ? r.Activo : anterior == EstadoAnualidad.Registrado;
        if (!permitido) return ResultadoAnualidad.EstadoInvalido;
        if (nuevo != EstadoAnualidad.Anulado && r.RegistradoPor == usuarioId) return ResultadoAnualidad.MismaPersona;
        r.Estado = nuevo;
        r.ResueltoPor = usuarioId;
        r.FechaResolucion = DateTimeOffset.UtcNow;
        r.MotivoResolucion = motivo;
        Registrar(r, "anualidad_" + nuevo.ToString().ToLowerInvariant(), usuarioId, anterior);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoAnualidad.Ok;
    }

    private void Registrar(ReconocimientoAnualidad r, string accion, long usuarioId, EstadoAnualidad? anterior) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = r.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = "reconocimiento_anualidad",
        EntidadId = r.Id.ToString(CultureInfo.InvariantCulture),
        ValorAnterior = anterior is null ? null : JsonSerializer.Serialize(new { estado = anterior.ToString() }),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            personaId = r.PersonaId, origen = r.Origen.ToString(), entidad = r.Entidad, primerAnio = r.PrimerAnio, desde = r.Desde,
            hasta = r.Hasta, cantidad = r.Cantidad, rige = r.Rige, resolucion = r.Resolucion, estado = r.Estado.ToString(), motivo = r.MotivoResolucion,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
