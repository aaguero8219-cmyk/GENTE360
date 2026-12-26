using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Seguridad;

/// <summary>
/// Autorizacion basada en BD: resuelve al usuario del token (con roles y permisos, dentro de su institucion
/// por RLS) y aplica IAutorizacion. Los claims solo identifican; los permisos se leen siempre de la BD.
/// </summary>
public static class ActorHelper
{
    public static async Task<Usuario?> CargarAsync(HttpContext http, CancellationToken ct = default)
    {
        var uid = http.RequestServices.GetRequiredService<IContextoUsuario>().UsuarioId;
        if (uid is null) return null;
        var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
        return await db.Usuarios.AsNoTracking()
            .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
                .Include(u => u.AccesosReservados)
            .FirstOrDefaultAsync(u => u.Id == uid, ct);
    }

    /// <summary>Usuario de una institucion (nunca plataforma) con bypass de admin de SU institucion.</summary>
    public static bool EsAdminInstitucion(Usuario u) =>
        u is { Activo: true, InstitucionId: not null }
        && u.Roles.Any(r => r.Rol.EsAdmin && r.Rol.Activo && r.Rol.InstitucionId == u.InstitucionId);

    /// <summary>
    /// Filtro de endpoint: exige permiso recurso.accion para los metodos de escritura (y solo autenticacion para lectura),
    /// siempre dentro de una institucion (los catalogos por institucion requieren contexto de tenant).
    /// </summary>
    public static RouteGroupBuilder RequierePermisoEscritura(this RouteGroupBuilder g, string recurso, string accion) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
                return await next(ctx);
            var actor = await CargarAsync(http, http.RequestAborted);
            var puede = actor is { InstitucionId: not null }
                && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion);
            return puede ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
        });

    /// <summary>Filtro de endpoint: exige permiso recurso.accion en TODOS los metodos (lectura incluida), dentro de una institucion.</summary>
    public static RouteGroupBuilder RequierePermiso(this RouteGroupBuilder g, string recurso, string accion) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var actor = await CargarAsync(http, http.RequestAborted);
            var puede = actor is { InstitucionId: not null }
                && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion);
            return puede ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
        });

    /// <summary>Filtro de endpoint: solo administradores de institucion (lectura y escritura).</summary>
    public static RouteGroupBuilder RequiereAdminInstitucion(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var actor = await CargarAsync(ctx.HttpContext, ctx.HttpContext.RequestAborted);
            return actor is not null && EsAdminInstitucion(actor) ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
        });
}
