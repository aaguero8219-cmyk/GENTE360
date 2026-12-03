using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Constancias emitidas (tabla del tenant con RLS) y su fila publica de verificacion. REGLA: toda consulta filtra
/// explicitamente por <c>InstitucionId == inst</c> ademas de la RLS (doble barrera multi-institucion). La numeracion
/// oficial CONST-AAAA-NNNNNN es secuencial por (institucion, anio) y se calcula dentro de la misma transaccion del alta.
/// </summary>
public sealed class ConstanciaRepositorio(Gente360DbContext db) : IConstanciaRepositorio
{
    public async Task<ConstanciaEmitida> CrearAsync(ConstanciaEmitida c, VerificacionConstancia v, long actorId, CancellationToken ct = default)
    {
        try
        {
            return await IntentarCrearAsync(c, v, actorId, ct);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Colision del numero (carrera en ux_constancia_institucion_numero): recomputar e intentar UNA sola vez mas.
            Soltar(c, v);
            return await IntentarCrearAsync(c, v, actorId, ct);
        }
    }

    private async Task<ConstanciaEmitida> IntentarCrearAsync(ConstanciaEmitida c, VerificacionConstancia v, long actorId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var anio = c.FechaEmision.Year;
        var prefijo = "CONST-" + anio.ToString(CultureInfo.InvariantCulture) + "-";
        var numeros = await db.ConstanciasEmitidas.AsNoTracking()
            .Where(x => x.InstitucionId == c.InstitucionId && x.Numero.StartsWith(prefijo))
            .Select(x => x.Numero)
            .ToListAsync(ct);
        var max = numeros
            .Select(n => int.TryParse(n.AsSpan(prefijo.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var val) ? val : 0)
            .DefaultIfEmpty(0)
            .Max();
        c.Numero = prefijo + (max + 1).ToString("D6", CultureInfo.InvariantCulture);

        db.ConstanciasEmitidas.Add(c);
        db.VerificacionesConstancia.Add(v);
        await db.SaveChangesAsync(ct); // ux_constancia_institucion_numero rechaza la carrera aqui (23505)

        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = c.InstitucionId,
            UsuarioId = actorId,
            Accion = "constancia_emitida",
            Entidad = nameof(ConstanciaEmitida).ToLowerInvariant(),
            EntidadId = c.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new { numero = c.Numero, codigo = c.Codigo, tipo = c.Tipo.ToString(), personaId = c.PersonaId }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return c;
    }

    public async Task<IReadOnlyList<ConstanciaEmitida>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.ConstanciasEmitidas.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaEmision).ThenByDescending(x => x.Id)
            .ToListAsync(ct);

    public Task<ConstanciaEmitida?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
        db.ConstanciasEmitidas.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct);

    public async Task AnularAsync(ConstanciaEmitida c, long actorId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var estadoAnterior = c.Estado;
        c.Estado = EstadoConstancia.Anulada;
        c.AnuladoPor = actorId;
        c.FechaAnulacion = DateTimeOffset.UtcNow;
        c.MotivoAnulacion = motivo;
        if (db.Entry(c).State == EntityState.Detached) db.ConstanciasEmitidas.Update(c);
        await db.SaveChangesAsync(ct);

        // La fila publica de verificacion no tiene RLS; se busca por el codigo (globalmente unico) y se marca no vigente.
        await db.VerificacionesConstancia
            .Where(x => x.Codigo == c.Codigo)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Vigente, false), ct);

        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = c.InstitucionId,
            UsuarioId = actorId,
            Accion = "constancia_anulada",
            Entidad = nameof(ConstanciaEmitida).ToLowerInvariant(),
            EntidadId = c.Id.ToString(CultureInfo.InvariantCulture),
            ValorAnterior = JsonSerializer.Serialize(new { estado = estadoAnterior.ToString() }),
            ValorNuevo = JsonSerializer.Serialize(new { estado = c.Estado.ToString(), motivo, anuladoPor = actorId }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Soltar(ConstanciaEmitida c, VerificacionConstancia v)
    {
        db.Entry(c).State = EntityState.Detached;
        db.Entry(v).State = EntityState.Detached;
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
