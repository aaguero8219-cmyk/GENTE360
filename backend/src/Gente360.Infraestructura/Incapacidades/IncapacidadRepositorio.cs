using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Incapacidades;

public sealed class IncapacidadRepositorio(Gente360DbContext db) : IIncapacidadRepositorio
{
    public async Task<ResultadoIncapacidad> AgregarAsync(Incapacidad inc, PeriodoNoComputable? periodoACrear, long usuarioId, CancellationToken ct = default)
    {
        if (!await db.Personas.AsNoTracking().AnyAsync(p => p.InstitucionId == inc.InstitucionId && p.Id == inc.PersonaId, ct))
            return ResultadoIncapacidad.PersonaInexistente;
        if (!await db.TiposIncapacidad.AsNoTracking().AnyAsync(t => t.InstitucionId == inc.InstitucionId && t.Id == inc.TipoIncapacidadId, ct))
            return ResultadoIncapacidad.TipoInvalido;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (periodoACrear is not null)
        {
            db.PeriodosNoComputables.Add(periodoACrear);
            await db.SaveChangesAsync(ct);
            inc.PeriodoNoComputableId = periodoACrear.Id;
        }
        db.Incapacidades.Add(inc);
        await db.SaveChangesAsync(ct);
        Registrar(inc, "incapacidad_alta", usuarioId, null);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoIncapacidad.Creado;
    }

    public Task<Incapacidad?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.Incapacidades.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<Incapacidad>> ListarDePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.Incapacidades.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaInicio).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task AnularAsync(Incapacidad inc, long usuarioId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (inc.PeriodoNoComputableId is { } pid)
        {
            var periodo = await db.PeriodosNoComputables.FirstOrDefaultAsync(p => p.InstitucionId == inc.InstitucionId && p.Id == pid, ct);
            if (periodo is not null) db.PeriodosNoComputables.Remove(periodo);
            inc.PeriodoNoComputableId = null;
        }
        inc.Estado = EstadoIncapacidad.Anulada;
        inc.AnuladaPor = usuarioId;
        inc.FechaAnulacion = DateTimeOffset.UtcNow;
        inc.MotivoAnulacion = motivo;
        if (db.Entry(inc).State == EntityState.Detached) db.Incapacidades.Update(inc);
        await db.SaveChangesAsync(ct);
        Registrar(inc, "incapacidad_anulacion", usuarioId, motivo);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(Incapacidad i, string accion, long usuarioId, string? motivo) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = i.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(Incapacidad).ToLowerInvariant(),
        EntidadId = i.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            personaId = i.PersonaId, tipoIncapacidadId = i.TipoIncapacidadId, boleta = i.Boleta, estado = i.Estado.ToString(),
            inicio = i.FechaInicio, fin = i.FechaFin, dias = i.Dias, origenId = i.IncapacidadOrigenId, motivo,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
