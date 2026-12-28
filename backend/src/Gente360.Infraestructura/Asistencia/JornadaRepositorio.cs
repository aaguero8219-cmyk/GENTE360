using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Asistencia;

public sealed class JornadaRepositorio(Gente360DbContext db) : IJornadaRepositorio
{
    // Un dia por jornada; un dia laborable necesita salida posterior a la entrada y un almuerzo coherente.
    private static bool DiasValidos(IReadOnlyList<JornadaDia> dias) =>
        dias.Select(d => d.DiaSemana).Distinct().Count() == dias.Count
        && !dias.Any(d => d.EsLaborable && (d.HoraSalida <= d.HoraEntrada
            || (d.InicioAlmuerzo is null) != (d.FinAlmuerzo is null)
            || (d.InicioAlmuerzo is { } i && d.FinAlmuerzo is { } f && (f <= i || i < d.HoraEntrada || f > d.HoraSalida))));

    public async Task<(ResultadoJornada, Jornada?)> CrearAsync(long inst, Jornada jornada, IReadOnlyList<JornadaDia> dias, CancellationToken ct = default)
    {
        if (!DiasValidos(dias)) return (ResultadoJornada.DiasInvalidos, null);

        jornada.InstitucionId = inst;
        foreach (var d in dias) d.InstitucionId = inst;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Jornadas.Add(jornada);
            await db.SaveChangesAsync(ct);
            foreach (var d in dias) { d.Id = 0; d.JornadaId = jornada.Id; }
            db.JornadaDias.AddRange(dias);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (ResultadoJornada.Ok, jornada);
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (ResultadoJornada.CodigoDuplicado, null);
        }
    }

    public async Task<ResultadoJornada> ActualizarAsync(long inst, long jornadaId, string nombre, int toleranciaEntradaMinutos,
        int toleranciaSalidaMinutos, bool activo, IReadOnlyList<JornadaDia> dias, CancellationToken ct = default, decimal? proporcion = null)
    {
        if (!DiasValidos(dias)) return ResultadoJornada.DiasInvalidos;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await db.Jornadas.FirstOrDefaultAsync(x => x.Id == jornadaId && x.InstitucionId == inst, ct);
        if (j is null) return ResultadoJornada.NoEncontrada;
        j.Nombre = nombre;
        j.ToleranciaEntradaMinutos = toleranciaEntradaMinutos;
        j.ToleranciaSalidaMinutos = toleranciaSalidaMinutos;
        j.Activo = activo;
        if (proporcion is not null) j.Proporcion = proporcion;
        await db.JornadaDias.Where(d => d.InstitucionId == inst && d.JornadaId == jornadaId).ExecuteDeleteAsync(ct);
        foreach (var d in dias) { d.Id = 0; d.InstitucionId = inst; d.JornadaId = jornadaId; }
        db.JornadaDias.AddRange(dias);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoJornada.Ok;
    }

    public Task<Jornada?> ObtenerAsync(long inst, long jornadaId, CancellationToken ct = default) =>
        db.Jornadas.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jornadaId && j.InstitucionId == inst, ct);

    public async Task<IReadOnlyList<Jornada>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.Jornadas.AsNoTracking().Where(j => j.InstitucionId == inst).OrderBy(j => j.Nombre).ToListAsync(ct);

    public async Task<IReadOnlyList<JornadaDia>> DiasAsync(long inst, long jornadaId, CancellationToken ct = default) =>
        await db.JornadaDias.AsNoTracking().Where(d => d.InstitucionId == inst && d.JornadaId == jornadaId)
            .OrderBy(d => d.DiaSemana).ToListAsync(ct);
}
