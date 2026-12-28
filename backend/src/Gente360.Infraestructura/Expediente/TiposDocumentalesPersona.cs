using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Documentos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

/// <summary>
/// Tipo documental de la fotografia de la persona. Se ASEGURA en tiempo de ejecucion (idempotente, por institucion),
/// no se siembra en una migracion. La foto es un Documento de confidencialidad normal.
/// </summary>
public static class TiposDocumentalesPersona
{
    public const string FotoPersona = "foto-persona";
    public const string DocumentoIngreso = "documento-ingreso";

    /// <summary>Asegura (idempotente) el tipo documental de la foto en la institucion y devuelve su id.
    /// Requiere que el contexto de institucion ya este fijado (RLS). No escribe bitacora: es catalogo de sistema.</summary>
    public static async Task<long> AsegurarAsync(Gente360DbContext db, long inst, CancellationToken ct = default)
    {
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == FotoPersona, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = FotoPersona, Nombre = "Fotograf\u00eda de la persona", Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }

    /// <summary>Asegura (idempotente) el tipo documental de los adjuntos de documentos de ingreso y devuelve su id.</summary>
    public static async Task<long> AsegurarIngresoAsync(Gente360DbContext db, long inst, CancellationToken ct = default)
    {
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == DocumentoIngreso, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = DocumentoIngreso, Nombre = "Documento de ingreso", Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }

    public const string AdjuntoAsistencia = "adjunto-asistencia";

    /// <summary>Asegura (idempotente) el tipo documental de los adjuntos de solicitudes de asistencia y devuelve su id.</summary>
    public static async Task<long> AsegurarAdjuntoAsistenciaAsync(Gente360DbContext db, long inst, CancellationToken ct = default)
    {
        var existente = await db.TiposDocumentales
            .FirstOrDefaultAsync(t => t.InstitucionId == inst && t.Codigo == AdjuntoAsistencia, ct);
        if (existente is not null)
        {
            if (!existente.Activo) { existente.Activo = true; await db.SaveChangesAsync(ct); }
            return existente.Id;
        }
        var nuevo = new TipoDocumental { InstitucionId = inst, Codigo = AdjuntoAsistencia, Nombre = "Adjunto de solicitud de asistencia", Activo = true };
        db.TiposDocumentales.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return nuevo.Id;
    }

    /// <summary>Ultima foto de la persona (la de mayor fecha/id del tipo foto-persona), o null.</summary>
    public static Task<Documento?> UltimaFotoAsync(Gente360DbContext db, long inst, long personaId, CancellationToken ct = default) =>
        db.Documentos.AsNoTracking()
            .Where(d => d.InstitucionId == inst && d.PersonaId == personaId
                && db.TiposDocumentales.Any(t => t.Id == d.TipoDocumentalId && t.InstitucionId == inst && t.Codigo == FotoPersona && t.Activo)
                && d.Confidencialidad == NivelConfidencialidad.Normal)
            .OrderByDescending(d => d.Fecha).ThenByDescending(d => d.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>Ids (entre <paramref name="personaIds"/>) que tienen foto.</summary>
    public static async Task<HashSet<long>> ConFotoAsync(Gente360DbContext db, long inst, IReadOnlyCollection<long> personaIds, CancellationToken ct = default)
    {
        if (personaIds.Count == 0) return [];
        var ids = await db.Documentos.AsNoTracking()
            .Where(d => d.InstitucionId == inst && personaIds.Contains(d.PersonaId)
                && db.TiposDocumentales.Any(t => t.Id == d.TipoDocumentalId && t.InstitucionId == inst && t.Codigo == FotoPersona && t.Activo)
                && d.Confidencialidad == NivelConfidencialidad.Normal)
            .Select(d => d.PersonaId).Distinct().ToListAsync(ct);
        return [.. ids];
    }

    public static string Ruta(long personaId) => $"/personas/{personaId}/foto";
}
