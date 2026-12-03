using Gente360.Dominio.Constancias;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Lectura publica de verificacion por codigo. Se invoca desde una peticion SIN institucion fijada; funciona porque
/// <c>verificacion_constancia</c> NO tiene RLS (diseno 5.1.3). El codigo es globalmente unico, asi que no se filtra
/// por institucion.
/// </summary>
public sealed class VerificacionConstanciaRepositorio(Gente360DbContext db) : IVerificacionConstanciaRepositorio
{
    public Task<VerificacionConstancia?> ObtenerPorCodigoAsync(string codigo, CancellationToken ct = default) =>
        db.VerificacionesConstancia.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == codigo, ct);
}
