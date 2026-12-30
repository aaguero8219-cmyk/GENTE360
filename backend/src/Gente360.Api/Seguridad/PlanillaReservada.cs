using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Seguridad;

/// <summary>
/// Evaluación de <c>planilla.*</c> FUERA de <c>/planillas</c> (Inc 38): actor con institución, <see cref="IAutorizacion.Puede"/>
/// sobre el recurso reservado <c>planilla</c> (sin bypass de administración: la autorización de BD exige designación y
/// confirmación) y el módulo planillas activo en la institución. Nunca <c>EsAdminInstitucion</c> para dar acceso a montos.
/// </summary>
public static class PlanillaReservada
{
    /// <summary>Actor con institución, IAutorizacion.Puede(actor, "planilla", accion) (sin bypass) y módulo planillas activo.</summary>
    public static async Task<bool> PuedeAsync(HttpContext http, string accion, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: { } inst }) return false;
        if (!http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, RecursosReservados.Planilla, accion)) return false;
        var json = await http.RequestServices.GetRequiredService<Gente360DbContext>().Instituciones.AsNoTracking()
            .Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
        return ModulosInstitucion.Activo(json ?? "[]", ModulosInstitucion.Planillas);
    }
}
