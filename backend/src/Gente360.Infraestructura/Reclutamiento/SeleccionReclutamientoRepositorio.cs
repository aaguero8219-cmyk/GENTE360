using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Reclutamiento;

public sealed class SeleccionReclutamientoRepositorio(Gente360DbContext db) : ISeleccionReclutamientoRepositorio
{
    // Filtro explicito por institucion (ademas de RLS).
    public Task<SeleccionReclutamiento?> ObtenerAsync(long inst, string concurso, CancellationToken ct) =>
        db.SeleccionesReclutamiento.AsNoTracking()
            .FirstOrDefaultAsync(s => s.InstitucionId == inst && s.Concurso == concurso, ct);

    public async Task<IReadOnlyList<SeleccionReclutamiento>> ListarAsync(long inst, EstadoLocalSeleccion? estado, CancellationToken ct) =>
        await db.SeleccionesReclutamiento.AsNoTracking()
            .Where(s => s.InstitucionId == inst && (estado == null || s.EstadoLocal == estado))
            .OrderByDescending(s => s.FechaCierre).ThenBy(s => s.Concurso).ToListAsync(ct);

    public async Task AgregarAsync(SeleccionReclutamiento s, CancellationToken ct)
    {
        db.SeleccionesReclutamiento.Add(s);
        await db.SaveChangesAsync(ct);
    }

    public async Task ActualizarAsync(SeleccionReclutamiento s, CancellationToken ct)
    {
        db.SeleccionesReclutamiento.Update(s);
        await db.SaveChangesAsync(ct);
    }
}
