using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Motor de aprobacion jerarquica compartido (extraido de VacacionesEndpoints), sin HttpContext.
/// Autoridad = via designado jerarquico (unidad de la persona o una ancestra, SIN gate de poblacion)
/// O respaldo central (permiso recursoCentral.aprobar Y la persona dentro del alcance de poblacion).
/// Las designaciones aprobador-unidad son compartidas (tabla aprobador_vacaciones).
/// </summary>
public sealed class ServicioAprobacionJerarquica(
    IAprobadorVacacionesRepositorio aprobadores,
    ICatalogoRepositorio catalogos,
    IAutorizacion autorizacion,
    IAlcancePoblacion alcance) : IServicioAprobacionJerarquica
{
    public async Task<bool> EsElegibleAsync(Usuario actor, long inst, Persona persona, string recursoCentral, CancellationToken ct)
    {
        if (persona.UnidadId is { } unidadId)
        {
            var designadas = await UnidadesDeActorAsync(actor, inst, ct);
            if (designadas.Count > 0)
            {
                var arbol = await ArbolUnidadesAsync(inst, ct);
                if (arbol.TryGetValue(unidadId, out var unidad)
                    && (designadas.Contains(unidadId) || unidad.Ancestros().Any(a => designadas.Contains(a.Id)))) return true;
            }
        }
        // Respaldo central: permiso del recurso indicado + la persona dentro del alcance de poblacion del actor.
        return autorizacion.Puede(actor, recursoCentral, "aprobar")
            && (await alcance.ResolverAsync(actor, inst, ct)).Permite(persona.UnidadId);
    }

    public async Task<IReadOnlyCollection<long>> UnidadesAprobablesAsync(Usuario actor, long inst, CancellationToken ct)
    {
        var designadas = await UnidadesDeActorAsync(actor, inst, ct);
        if (designadas.Count == 0) return [];
        var arbol = await ArbolUnidadesAsync(inst, ct);
        var resultado = new HashSet<long>();
        foreach (var w in designadas)
        {
            if (!arbol.TryGetValue(w, out var unidad)) continue;
            resultado.Add(w);
            foreach (var d in unidad.Descendientes()) resultado.Add(d.Id);
        }
        return resultado;
    }

    /// <summary>Unidades donde el actor es aprobador designado; sin persona ligada = conjunto vacio.</summary>
    private Task<IReadOnlySet<long>> UnidadesDeActorAsync(Usuario actor, long inst, CancellationToken ct) =>
        actor.PersonaId is { } personaId
            ? aprobadores.UnidadesDePersonaAsync(inst, personaId, ct)
            : Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());

    /// <summary>Arbol de unidades de la institucion en memoria, con Padre e Hijos enlazados (una sola consulta).</summary>
    private async Task<Dictionary<long, Unidad>> ArbolUnidadesAsync(long inst, CancellationToken ct)
    {
        var unidades = await catalogos.ListarAsync(inst, ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades) { u.Hijos.Clear(); u.Padre = null; }
        foreach (var u in unidades)
        {
            if (u.PadreId is { } p && porId.TryGetValue(p, out var padre)) { padre.Hijos.Add(u); u.Padre = padre; }
        }
        return porId;
    }
}
