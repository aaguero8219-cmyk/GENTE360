using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Consultas de reglas de puntaje y valor del punto vigentes (Inc 27). Las usa el motor de puntos.</summary>
public interface IReglasCarrera
{
    Task<ReglaCarrera?> VigenteParaAsync(string tipoAtestado, DateOnly fecha, CancellationToken ct);
    Task<ValorPuntoCarrera?> ValorPuntoVigenteAsync(DateOnly fecha, CancellationToken ct);
}

public sealed class ReglasCarreraRepositorio(Gente360DbContext db) : IReglasCarrera
{
    /// <summary>
    /// Filtra ademas por el regimen de la institucion (ParametrosCarrera.Regimen) en la MISMA consulta (sin viaje extra a la BD): la restriccion EXCLUDE
    /// incluye el regimen, asi que dos regimenes pueden tener reglas solapadas del mismo tipo. Si la institucion aun no define regimen, no se filtra.
    /// </summary>
    public Task<ReglaCarrera?> VigenteParaAsync(string tipoAtestado, DateOnly fecha, CancellationToken ct) =>
        db.ReglasCarrera.AsNoTracking()
            .Where(r => r.TipoAtestado == tipoAtestado && r.VigenteDesde <= fecha && (r.VigenteHasta == null || r.VigenteHasta >= fecha))
            .Where(r => !db.ParametrosCarrera.Any(p => p.InstitucionId == r.InstitucionId && p.Regimen != null)
                        || db.ParametrosCarrera.Any(p => p.InstitucionId == r.InstitucionId && p.Regimen == r.Regimen))
            .OrderByDescending(r => r.VigenteDesde)
            .FirstOrDefaultAsync(ct);

    public Task<ValorPuntoCarrera?> ValorPuntoVigenteAsync(DateOnly fecha, CancellationToken ct) =>
        db.ValoresPuntoCarrera.AsNoTracking()
            .Where(v => v.VigenteDesde <= fecha && (v.VigenteHasta == null || v.VigenteHasta >= fecha))
            .OrderByDescending(v => v.VigenteDesde)
            .FirstOrDefaultAsync(ct);
}
