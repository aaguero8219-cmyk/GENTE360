using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Persistencia del reconocimiento de carrera (Inc 27). Solo se escribe el cierre; los hechos resueltos no se reescriben.</summary>
public interface IReconocimientoRepositorio
{
    Task<ReconocimientoCarrera> CrearAsync(ReconocimientoCarrera reconocimiento, CancellationToken ct);
    Task<IReadOnlyList<ReconocimientoCarrera>> PorPersonaAsync(long personaId, CancellationToken ct);
    /// <summary>Reconocimiento unico: true si ya existe uno de origen Local para ese atestado (en cualquier estado).</summary>
    Task<bool> ExisteReconocimientoLocalAsync(string atestadoTipo, long atestadoId, CancellationToken ct);
    /// <summary>Registra un reconocimiento Local respetando la regla de reconocimiento unico: si el atestado ya fue reconocido no crea nada y devuelve el id del original.</summary>
    Task<ResultadoRegistroReconocimiento> RegistrarLocalAsync(ReconocimientoCarrera reconocimiento, CancellationToken ct);
    /// <summary>Cierra un reconocimiento Vigente (Historico, o Anulado si la causa es Anulacion). No toca puntos, rige, regla ni valor. False si no estaba vigente.</summary>
    Task<bool> CerrarAsync(long id, CausaCierre causa, DateOnly? ultimoDiaPago, CancellationToken ct);
}

/// <summary>Creado=true trae el reconocimiento nuevo; Creado=false trae ReconocimientoOriginalId (el que ya reconocia ese atestado).</summary>
public sealed record ResultadoRegistroReconocimiento(bool Creado, ReconocimientoCarrera? Reconocimiento, long? ReconocimientoOriginalId);

public sealed class ReconocimientoRepositorio(Gente360DbContext db) : IReconocimientoRepositorio
{
    public async Task<ReconocimientoCarrera> CrearAsync(ReconocimientoCarrera reconocimiento, CancellationToken ct)
    {
        db.Reconocimientos.Add(reconocimiento);
        await db.SaveChangesAsync(ct);
        return reconocimiento;
    }

    public async Task<IReadOnlyList<ReconocimientoCarrera>> PorPersonaAsync(long personaId, CancellationToken ct) =>
        await db.Reconocimientos.AsNoTracking()
            .Where(r => r.PersonaId == personaId)
            .OrderByDescending(r => r.Rige).ThenByDescending(r => r.Id)
            .ToListAsync(ct);

    public Task<bool> ExisteReconocimientoLocalAsync(string atestadoTipo, long atestadoId, CancellationToken ct) =>
        db.Reconocimientos.AsNoTracking().AnyAsync(r =>
            r.Origen == OrigenReconocimiento.Local && r.AtestadoTipo == atestadoTipo && r.AtestadoId == atestadoId, ct);

    public async Task<ResultadoRegistroReconocimiento> RegistrarLocalAsync(ReconocimientoCarrera reconocimiento, CancellationToken ct)
    {
        if (reconocimiento.Origen != OrigenReconocimiento.Local || reconocimiento.AtestadoTipo is null || reconocimiento.AtestadoId is null)
            throw new ArgumentException("El reconocimiento \u00fanico aplica a reconocimientos locales con atestado.", nameof(reconocimiento));
        var original = await OriginalAsync(reconocimiento, ct);
        if (original is not null) return new(false, null, original);
        try
        {
            db.Reconocimientos.Add(reconocimiento);
            await db.SaveChangesAsync(ct);
            return new(true, reconocimiento, null);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Carrera: otro proceso lo reconocio entre la consulta y el insert; el indice parcial es la barrera final.
            db.Entry(reconocimiento).State = EntityState.Detached;
            var existente = await OriginalAsync(reconocimiento, ct);
            if (existente is null) throw; // otro indice unico (no el del atestado): no es un duplicado de atestado
            return new(false, null, existente);
        }
    }

    private Task<long?> OriginalAsync(ReconocimientoCarrera r, CancellationToken ct) =>
        db.Reconocimientos.AsNoTracking()
            .Where(x => x.InstitucionId == r.InstitucionId && x.Origen == OrigenReconocimiento.Local && x.AtestadoTipo == r.AtestadoTipo && x.AtestadoId == r.AtestadoId)
            .Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);

    public async Task<bool> CerrarAsync(long id, CausaCierre causa, DateOnly? ultimoDiaPago, CancellationToken ct)
    {
        var estado = causa == CausaCierre.Anulacion ? EstadoReconocimiento.Anulado : EstadoReconocimiento.Historico;
        var n = await db.Reconocimientos
            .Where(r => r.Id == id && r.Estado == EstadoReconocimiento.Vigente)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Estado, estado)
                .SetProperty(r => r.CausaCierre, (CausaCierre?)causa)
                .SetProperty(r => r.UltimoDiaPago, ultimoDiaPago), ct);
        return n > 0;
    }
}
