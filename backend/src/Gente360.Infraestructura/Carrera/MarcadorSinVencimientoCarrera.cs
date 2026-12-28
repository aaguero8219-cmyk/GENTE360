using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

public enum ResultadoMarcaSinVencimiento { Marcado, EnRevision, NoEncontrado, NoVigente, FaltaResolucion, FaltaContinuidad, PosteriorAlCorte }

public sealed record RespuestaMarcaSinVencimiento(ResultadoMarcaSinVencimiento Resultado, DateOnly? FechaCorte = null);

/// <summary>
/// Marca "sin vencimiento" (Inc 27, HU-CAR-20): solo para reconocimientos con Rige anterior al corte de la Ley 9635 y con
/// resolucion (NormaSustento) + documento de continuidad. La continuidad entre instituciones publicas no es observable aqui:
/// es una marca manual con documento. Lo que si se detecta es un hueco LOCAL (nombramientos/ceses) posterior al Rige: en ese
/// caso la marca no se aplica, queda "en revision" (SinVencimientoEnRevision) con el sustento guardado.
/// </summary>
public sealed class MarcadorSinVencimientoCarrera(Gente360DbContext db)
{
    private static readonly DateOnly CortePorDefecto = new(2018, 12, 4);

    public async Task<RespuestaMarcaSinVencimiento> MarcarAsync(long institucionId, long reconocimientoId, string? norma, long? documentoId, DateOnly hoy, CancellationToken ct)
    {
        var r = await db.Reconocimientos.FirstOrDefaultAsync(x => x.Id == reconocimientoId && x.InstitucionId == institucionId, ct);
        if (r is null) return new(ResultadoMarcaSinVencimiento.NoEncontrado);
        if (r.Estado != EstadoReconocimiento.Vigente) return new(ResultadoMarcaSinVencimiento.NoVigente);
        // Idempotente: una marca ya aplicada es permanente; no se re-evalua ni se toca (evita revocarla o mandarla a revision).
        if (r.SinVencimiento) return new(ResultadoMarcaSinVencimiento.Marcado);
        if (string.IsNullOrWhiteSpace(norma)) return new(ResultadoMarcaSinVencimiento.FaltaResolucion);
        if (documentoId is null or <= 0) return new(ResultadoMarcaSinVencimiento.FaltaContinuidad);

        var corte = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == institucionId)
            .Select(p => (DateOnly?)p.FechaCorteLey9635).FirstOrDefaultAsync(ct) ?? CortePorDefecto;
        if (r.Rige >= corte) return new(ResultadoMarcaSinVencimiento.PosteriorAlCorte, corte);

        r.NormaSustento = norma.Trim();
        r.DocumentoSustentoId = documentoId;
        if (await HayInterrupcionLocalAsync(r.PersonaId, r.Rige, hoy, ct))
        {
            r.SinVencimiento = false;
            r.SinVencimientoEnRevision = true;
            await db.SaveChangesAsync(ct);
            return new(ResultadoMarcaSinVencimiento.EnRevision);
        }
        r.SinVencimiento = true;
        r.SinVencimientoEnRevision = false;
        await db.SaveChangesAsync(ct);
        return new(ResultadoMarcaSinVencimiento.Marcado);
    }

    /// <summary>
    /// Hueco local en la relacion de empleo desde <paramref name="desde"/> hasta hoy: entre dos nombramientos consecutivos
    /// (rango [desde, hasta): hay hueco si el siguiente empieza despues del fin del anterior), un nombramiento final ya cerrado
    /// antes de hoy, o un cese posterior sin nombramiento que lo continue.
    /// </summary>
    internal async Task<bool> HayInterrupcionLocalAsync(long personaId, DateOnly desde, DateOnly hoy, CancellationToken ct)
    {
        var nombs = await db.Nombramientos.AsNoTracking().Where(n => n.PersonaId == personaId)
            .Select(n => new { n.VigenciaDesde, n.VigenciaHasta }).ToListAsync(ct);
        var relevantes = nombs.Where(n => n.VigenciaHasta is null || n.VigenciaHasta > desde).OrderBy(n => n.VigenciaDesde).ToList();
        if (relevantes.Count == 0) return false; // sin datos locales no hay hueco observable

        var cubiertoHasta = relevantes[0].VigenciaHasta;
        foreach (var n in relevantes.Skip(1))
        {
            if (cubiertoHasta is null) return false; // ya hay uno abierto: cubre todo lo posterior
            if (n.VigenciaDesde > cubiertoHasta) return true;
            if (n.VigenciaHasta is null) cubiertoHasta = null;
            else if (n.VigenciaHasta > cubiertoHasta) cubiertoHasta = n.VigenciaHasta;
        }
        if (cubiertoHasta is { } fin && fin <= hoy) return true; // la relacion termino y no se retomo

        var ceses = await db.Ceses.AsNoTracking().Where(c => c.PersonaId == personaId && c.Fecha >= desde).Select(c => c.Fecha).ToListAsync(ct);
        return ceses.Any(f => !relevantes.Any(n => n.VigenciaDesde >= f));
    }
}
