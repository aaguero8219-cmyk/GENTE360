using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Seguridad;

/// <summary>
/// Comprobacion compartida del alcance por poblacion (RF-SEG-02) para endpoints por persona. Va DESPUES de la
/// autorizacion por permiso e institucion; fuera de alcance el endpoint responde 404 (no revela existencia).
/// </summary>
public static class AlcanceHelper
{
    /// <summary>La persona (por id) esta dentro de la poblacion visible del actor? Total = true sin consultar la persona.</summary>
    public static async Task<bool> EnAlcanceAsync(Usuario actor, long institucionId, long personaId,
        IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct)
    {
        var visible = await alcance.ResolverAsync(actor, institucionId, ct);
        if (visible.EsTotal) return true; // la existencia la resuelve el endpoint (404 si no existe)
        return await personas.ObtenerAsync(institucionId, personaId, ct) is { } p && visible.Permite(p.UnidadId);
    }

    /// <summary>Variante para endpoints que ya cargaron la persona: carga al actor y evalua su alcance.</summary>
    public static async Task<bool> PersonaVisibleAsync(HttpContext http, long institucionId, Persona persona, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is null) return false;
        var visible = await http.RequestServices.GetRequiredService<IAlcancePoblacion>().ResolverAsync(actor, institucionId, ct);
        return visible.Permite(persona.UnidadId);
    }
}
