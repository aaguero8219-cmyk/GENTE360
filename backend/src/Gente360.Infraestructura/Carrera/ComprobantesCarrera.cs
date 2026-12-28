using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Comprobantes de pago de cursos: documentos del expediente de la persona, de ese tipo documental y amarrados a la capacitacion.</summary>
public static class ComprobantesCarrera
{
    public static async Task<HashSet<long>> CursosConComprobanteAsync(Gente360DbContext db, long inst, long personaId, IReadOnlyCollection<long> cursoIds, CancellationToken ct)
    {
        if (cursoIds.Count == 0) return [];
        var ids = cursoIds.ToArray();
        return (await (from d in db.Documentos.AsNoTracking()
                       join t in db.TiposDocumentales.AsNoTracking() on d.TipoDocumentalId equals t.Id
                       where d.InstitucionId == inst && t.InstitucionId == inst && d.PersonaId == personaId && t.Codigo == TiposDocumentalesCarrera.ComprobantePago
                             && d.EntidadTipo == "capacitaciones" && d.EntidadId != null && ids.Contains(d.EntidadId.Value)
                       select d.EntidadId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }
}
