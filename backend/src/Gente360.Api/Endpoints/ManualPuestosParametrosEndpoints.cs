using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Parametros del Manual de Puestos por institucion (RQ 08-01). Lectura: autenticado. Escritura: manual-puestos.gestionar.</summary>
public static class ManualPuestosParametrosEndpoints
{
    public const string Recurso = "manual-puestos";

    public sealed record ParametrosAlta(long? PersonaAprobadoraId);
    public sealed record ParametrosDto(long? PersonaAprobadoraId);

    public static void MapManualPuestosParametros(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/manual-puestos/parametros").RequireAuthorization().RequierePermisoEscritura(Recurso, "gestionar");

        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(new ParametrosDto((await db.ParametrosManualPuestos.AsNoTracking().FirstOrDefaultAsync(ct))?.PersonaAprobadoraId)));

        g.MapPut("/", async (ParametrosAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (a.PersonaAprobadoraId is not { } personaId || personaId <= 0)
                return CatalogosEndpoints.Invalido("personaAprobadoraId", "La persona aprobadora es obligatoria.");
            var activa = await db.Personas.AsNoTracking().AnyAsync(p => p.Id == personaId && p.Estado == EstadoPersona.Activo, ct);
            if (!activa)
                return CatalogosEndpoints.Invalido("personaAprobadoraId", "La persona aprobadora no existe o no est\u00e1 activa en la instituci\u00f3n.");
            var x = await db.ParametrosManualPuestos.FirstOrDefaultAsync(ct);
            string? anterior = null;
            if (x is null)
                db.ParametrosManualPuestos.Add(x = new ParametrosManualPuestos { InstitucionId = ctx.InstitucionId!.Value, PersonaAprobadoraId = personaId });
            else { anterior = x.PersonaAprobadoraId.ToString(); x.PersonaAprobadoraId = personaId; }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = "Los par\u00e1metros ya fueron creados por otra petici\u00f3n; reintente." });
            }
            await bitacora.Registrar("manual_puestos_parametros_guardados", "parametros_manual_puestos", x.Id.ToString(), anterior, ct);
            return Results.Ok(new ParametrosDto(x.PersonaAprobadoraId));
        });
    }
}
