using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

public sealed class ParametrosStepUpRepositorio(Gente360DbContext db) : IParametrosStepUpRepositorio
{
    public async Task<ParametrosStepUp> ObtenerOEfimeroAsync(long inst, CancellationToken ct = default) =>
        await db.ParametrosStepUp.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct)
        ?? new ParametrosStepUp { InstitucionId = inst, Modo = ModoStepUp.Clave };

    public async Task GuardarAsync(long inst, ParametrosStepUp p, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var fila = await db.ParametrosStepUp.FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (fila is null)
        {
            fila = new ParametrosStepUp { InstitucionId = inst };
            db.ParametrosStepUp.Add(fila);
        }
        fila.Modo = p.Modo;
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst,
            UsuarioId = usuarioId,
            Accion = "parametros_step_up_guardado",
            Entidad = "institucion",
            EntidadId = inst.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new { modo = fila.Modo.ToString() }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
