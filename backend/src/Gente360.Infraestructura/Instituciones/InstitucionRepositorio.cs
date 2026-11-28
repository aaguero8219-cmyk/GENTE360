using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Instituciones;

public sealed class InstitucionRepositorio(Gente360DbContext db) : IInstitucionRepositorio
{
    public async Task<Institucion> CrearAsync(Institucion institucion, CancellationToken ct = default)
    {
        db.Instituciones.Add(institucion);
        await db.SaveChangesAsync(ct);
        return institucion;
    }

    public async Task<IReadOnlyList<Institucion>> ListarAsync(CancellationToken ct = default) =>
        await db.Instituciones.AsNoTracking().OrderBy(i => i.Id).ToListAsync(ct);
}
