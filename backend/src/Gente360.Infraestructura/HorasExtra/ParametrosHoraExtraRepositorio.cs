using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.HorasExtra;

public sealed class ParametrosHoraExtraRepositorio(Gente360DbContext db) : IParametrosHoraExtraRepositorio
{
    public async Task<ParametrosHoraExtra> ObtenerOEfimeroAsync(long inst, CancellationToken ct = default) =>
        await db.ParametrosHoraExtra.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct)
        ?? new ParametrosHoraExtra { InstitucionId = inst };

    public async Task GuardarAsync(long inst, ParametrosHoraExtra parametros, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var fila = await db.ParametrosHoraExtra.FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (fila is null)
        {
            fila = new ParametrosHoraExtra { InstitucionId = inst };
            db.ParametrosHoraExtra.Add(fila);
        }
        fila.DivisorHoras = parametros.DivisorHoras;
        fila.FactorOrdinaria = parametros.FactorOrdinaria;
        fila.FactorFeriadoDescanso = parametros.FactorFeriadoDescanso;
        fila.TopeHorasDia = parametros.TopeHorasDia;
        fila.TipoAprobacionId = parametros.TipoAprobacionId;
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst,
            UsuarioId = usuarioId,
            Accion = "parametros_hora_extra_guardado",
            Entidad = nameof(ParametrosHoraExtra).ToLowerInvariant(),
            EntidadId = fila.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new
            {
                divisorHoras = fila.DivisorHoras, factorOrdinaria = fila.FactorOrdinaria,
                factorFeriadoDescanso = fila.FactorFeriadoDescanso, topeHorasDia = fila.TopeHorasDia,
                tipoAprobacionId = fila.TipoAprobacionId,
            }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
