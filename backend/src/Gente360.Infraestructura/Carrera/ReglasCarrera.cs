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
    public Task<ReglaCarrera?> VigenteParaAsync(string tipoAtestado, DateOnly fecha, CancellationToken ct) =>
        db.ReglasCarrera.AsNoTracking()
            .Where(r => r.TipoAtestado == tipoAtestado && r.VigenteDesde <= fecha && (r.VigenteHasta == null || r.VigenteHasta >= fecha))
            .OrderByDescending(r => r.VigenteDesde)
            .FirstOrDefaultAsync(ct);

    public Task<ValorPuntoCarrera?> ValorPuntoVigenteAsync(DateOnly fecha, CancellationToken ct) =>
        db.ValoresPuntoCarrera.AsNoTracking()
            .Where(v => v.VigenteDesde <= fecha && (v.VigenteHasta == null || v.VigenteHasta >= fecha))
            .OrderByDescending(v => v.VigenteDesde)
            .FirstOrDefaultAsync(ct);
}
