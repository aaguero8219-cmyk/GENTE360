using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

/// <inheritdoc />
public sealed class CierreAprobacionManual(Gente360DbContext db, IBitacoraServicio bitacora) : ICierreAprobacionManual
{
    public async Task<CierreManualResultado> AprobarAsync(long inst, long id, EstadoDescripcionPuesto desde, long? actorUsuarioId, CancellationToken ct = default)
    {
        var d = await db.DescripcionesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (d is null) return new(ResultadoCierreManual.NoExiste, null);
        var actor = actorUsuarioId ?? d.AprobadoPor ?? d.CreadoPor;
        var ahora = DateTimeOffset.UtcNow;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Reclamo atomico: solo una peticion concurrente pasa del estado de origen a Aprobado.
            var reclamada = await db.DescripcionesPuesto.Where(x => x.Id == id && x.Estado == desde)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Aprobado), ct);
            if (reclamada != 1)
                return new(ResultadoCierreManual.EstadoInvalido,
                    await db.DescripcionesPuesto.Where(x => x.Id == id).Select(x => x.Estado).FirstAsync(ct));

            var anterior = await db.DescripcionesPuesto.AsNoTracking()
                .FirstOrDefaultAsync(x => x.ClasePuestoId == d.ClasePuestoId && x.Estado == EstadoDescripcionPuesto.Vigente, ct);
            var itemsAnt = anterior is null ? [] : await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == anterior.Id).ToListAsync(ct);
            var itemsNue = await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == id).ToListAsync(ct);
            var cambios = CalculadorDiffManual.Calcular(anterior, itemsAnt, d, itemsNue);

            if (anterior is not null)
                await db.DescripcionesPuesto.Where(x => x.Id == anterior.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Inhabilitada), ct);
            await db.DescripcionesPuesto.Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Vigente)
                    .SetProperty(x => x.AprobadoPor, actor).SetProperty(x => x.FechaAprobacion, ahora), ct);

            db.HistorialesManualPuesto.Add(new HistorialManualPuesto
            {
                InstitucionId = inst, ClasePuestoId = d.ClasePuestoId, Numero = d.Version, DescripcionPuestoId = id, Fecha = ahora,
                UsuarioId = actor, Accion = "Aprobada",
                Cambios = cambios.Select(c => new CambioHistorialManualPuesto
                    { InstitucionId = inst, Campo = c.Campo, ValorAnterior = c.ValorAnterior, ValorNuevo = c.ValorNuevo }).ToList(),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return new(ResultadoCierreManual.Concurrencia, null);
        }
        await bitacora.Registrar("manual_puesto_aprobado", "descripcion_puesto", id.ToString(), $"clase={d.CodigoClase}|v{d.Version}|Vigente", ct);
        return new(ResultadoCierreManual.Cerrada, EstadoDescripcionPuesto.Vigente);
    }
}
