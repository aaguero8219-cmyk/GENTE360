using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Instituciones;

public sealed class InstitucionRepositorio(Gente360DbContext db) : IInstitucionRepositorio
{
    public async Task<Institucion> CrearAsync(Institucion institucion, CancellationToken ct = default)
    {
        db.Instituciones.Add(institucion);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(institucion).State = EntityState.Detached;
            throw new CodigoInstitucionDuplicadoException(institucion.Codigo ?? "");
        }
        return institucion;
    }

    public async Task<IReadOnlyList<Institucion>> ListarAsync(CancellationToken ct = default) =>
        await db.Instituciones.AsNoTracking().OrderBy(i => i.Id).ToListAsync(ct);

    public Task<bool> ExisteCodigoAsync(string codigo, CancellationToken ct = default) =>
        db.Instituciones.AnyAsync(i => i.Codigo == codigo, ct);
}
