using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Resuelve la poblacion visible de un actor: unidad de su nombramiento vigente + descendientes (arbol de la institucion
/// cargado en una sola consulta). Opera DENTRO del filtro por institucion (y de RLS): nunca amplia el alcance entre instituciones.
/// </summary>
public sealed class AlcancePoblacion(Gente360DbContext db, IAutorizacion autorizacion, IReloj reloj) : IAlcancePoblacion
{
    public const string Recurso = "personas";
    public const string AccionVerTodas = "ver.todas";

    public async Task<AlcanceVisible> ResolverAsync(Usuario actor, long institucionId, CancellationToken ct = default)
    {
        // Bypass de admin (institucion/plataforma) y permiso explicito de alcance total (GH central).
        if (autorizacion.Puede(actor, Recurso, AccionVerTodas, institucionId)) return AlcanceVisible.Total;
        if (actor.InstitucionId != institucionId || actor.PersonaId is not { } personaId) return AlcanceVisible.Vacio;

        var hoy = reloj.HoyCR();
        var unidadId = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == institucionId && n.PersonaId == personaId
                && n.VigenciaDesde <= hoy && (n.VigenciaHasta == null || hoy < n.VigenciaHasta))
            // La restriccion EXCLUDE (btree_gist) del Inc 1 garantiza a lo sumo UN nombramiento vigente por persona y fecha;
            // el orden es defensa en profundidad (resultado estable) por si esa invariante se relajara.
            .OrderByDescending(n => n.VigenciaDesde).ThenByDescending(n => n.Id)
            .Select(n => n.UnidadId).FirstOrDefaultAsync(ct);
        if (unidadId is not { } raizId) return AlcanceVisible.Vacio;

        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == institucionId).ToListAsync(ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades)
        {
            u.Hijos.Clear();
        }
        foreach (var u in unidades)
        {
            if (u.PadreId is { } p && porId.TryGetValue(p, out var padre)) padre.Hijos.Add(u);
        }
        if (!porId.TryGetValue(raizId, out var raiz)) return AlcanceVisible.Vacio;

        var visibles = new HashSet<long> { raiz.Id };
        foreach (var d in raiz.Descendientes()) visibles.Add(d.Id);
        return new AlcanceVisible(visibles);
    }
}
