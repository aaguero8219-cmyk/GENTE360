using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Resultado de un pase de cierre: cuantos reconocimientos se cerraron y cuantas novedades se generaron.</summary>
public sealed record ResumenCierre(int Cerrados, int NovedadesGeneradas);

/// <summary>Cierre diario de reconocimientos vencidos (Inc 27, spec secciones 5, 9 y 10).</summary>
public interface ICierreVencimientosCarrera
{
    /// <summary>Cierra por Vencimiento los Vigentes con UltimoDiaPago anterior a <paramref name="hoy"/> y genera la novedad Baja. Idempotente.</summary>
    Task<ResumenCierre> EjecutarAsync(long institucionId, DateOnly hoy, CancellationToken ct);
}

/// <summary>
/// Implementacion: el contexto ya corre con el tenant de la institucion (RLS), pero ademas se filtra por institucion
/// explicitamente. Cada reconocimiento se cierra y su novedad se crea en una transaccion; un dia sin correr se recupera
/// al siguiente (la fecha efectiva sale del ultimo dia de pago, no de "hoy") y un indice unico evita duplicar la Baja.
/// </summary>
public sealed class CierreVencimientosCarrera(Gente360DbContext db, IReconocimientoRepositorio repo) : ICierreVencimientosCarrera
{
    public async Task<ResumenCierre> EjecutarAsync(long institucionId, DateOnly hoy, CancellationToken ct)
    {
        var vencidos = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == institucionId && r.Estado == EstadoReconocimiento.Vigente
                        && !r.SinVencimiento && r.UltimoDiaPago != null && r.UltimoDiaPago < hoy)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        int cerrados = 0, novedades = 0;
        foreach (var r in vencidos)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await repo.CerrarAsync(r.Id, CausaCierre.Vencimiento, r.UltimoDiaPago, ct))
            {
                await tx.RollbackAsync(ct);
                continue; // otro pase ya lo cerro
            }
            var existe = await db.Novedades.AnyAsync(n => n.ReconocimientoId == r.Id && n.Tipo == TipoNovedad.Baja, ct);
            if (!existe)
            {
                // La baja lleva la misma proporcion que planilla venia pagando (ultima Alta o Cambio); sin novedades previas (migrados), completa.
                var proporcion = await db.Novedades.AsNoTracking()
                    .Where(n => n.InstitucionId == r.InstitucionId && n.ReconocimientoId == r.Id && (n.Tipo == TipoNovedad.Alta || n.Tipo == TipoNovedad.Cambio))
                    .OrderByDescending(n => n.FechaEfectiva).ThenByDescending(n => n.Id).Select(n => (decimal?)n.Proporcion).FirstOrDefaultAsync(ct) ?? 1m;
                db.Novedades.Add(new NovedadCarrera
                {
                    InstitucionId = r.InstitucionId, PersonaId = r.PersonaId, ReconocimientoId = r.Id, Tipo = TipoNovedad.Baja,
                    Puntos = r.Puntos, Valor = r.Puntos * r.ValorPuntoSnapshot, Proporcion = proporcion,
                    FechaEfectiva = r.UltimoDiaPago!.Value.AddDays(1), EstadoEntrega = EstadoEntrega.Pendiente,
                });
                await db.SaveChangesAsync(ct);
                novedades++;
            }
            await tx.CommitAsync(ct);
            cerrados++;
        }
        return new ResumenCierre(cerrados, novedades);
    }
}
