using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Lectura paginada de la bitacora: filtra por institucion de forma explicita (ademas de RLS).</summary>
public sealed class BitacoraConsulta(Gente360DbContext db) : IBitacoraConsulta
{
    public async Task<BitacoraPagina> Listar(long? institucionId, BitacoraFiltro f, CancellationToken ct = default)
    {
        var q = db.Bitacora.AsNoTracking().Where(b => b.InstitucionId == institucionId);
        if (f.Desde is { } desde) q = q.Where(b => b.Fecha >= desde);
        if (f.Hasta is { } hasta) q = q.Where(b => b.Fecha <= hasta);
        if (!string.IsNullOrWhiteSpace(f.Entidad)) { var e = f.Entidad.Trim(); q = q.Where(b => b.Entidad == e); }

        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(b => b.Fecha).ThenByDescending(b => b.Id)
            .Skip((f.Pagina - 1) * f.Tamano).Take(f.Tamano)
            .Select(b => new BitacoraItem(b.UsuarioId, b.Accion, b.Entidad, b.EntidadId, b.ValorAnterior, b.ValorNuevo, b.Fecha))
            .ToListAsync(ct);
        return new BitacoraPagina(items, total);
    }
}
