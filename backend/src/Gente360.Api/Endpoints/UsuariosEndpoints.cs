using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Usuarios de la institucion: lista (usuarios.ver) y enlace usuario-persona (usuarios.editar).</summary>
public static class UsuariosEndpoints
{
    public const string Recurso = "usuarios";

    public sealed record UsuarioLista(long Id, string Correo, string Nombre, bool Activo, bool MfaHabilitado,
        long? PersonaId, string? PersonaNombre, string[] Roles);

    public sealed record AsignarPersona(long? PersonaId);

    public static void MapUsuarios(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/usuarios").RequireAuthorization();

        g.MapGet("/", async (HttpContext http, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await Actor(http, "ver", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var usuarios = await db.Usuarios.AsNoTracking()
                .Where(u => u.InstitucionId == inst)
                .OrderBy(u => u.Nombre).ThenBy(u => u.Id)
                .Select(u => new
                {
                    u.Id, u.Correo, u.Nombre, u.Activo, u.MfaHabilitado, u.PersonaId,
                    Roles = u.Roles.Select(r => r.Rol.Nombre).ToList(),
                })
                .ToListAsync(ct);

            var ids = usuarios.Where(u => u.PersonaId != null).Select(u => u.PersonaId!.Value).Distinct().ToList();
            var nombres = await db.Personas.AsNoTracking()
                .Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
                .Select(p => new { p.Id, p.Nombre, p.PrimerApellido })
                .ToDictionaryAsync(p => p.Id, p => (p.Nombre + " " + p.PrimerApellido).Trim(), ct);

            return Results.Ok(usuarios.Select(u => new UsuarioLista(
                u.Id, u.Correo, u.Nombre, u.Activo, u.MfaHabilitado, u.PersonaId,
                u.PersonaId is { } pid && nombres.TryGetValue(pid, out var n) ? n : null,
                u.Roles.Order().ToArray())));
        });

        g.MapPut("/{id:long}/persona", async (long id, AsignarPersona cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id && u.InstitucionId == inst, ct);
            if (usuario is null) return Results.NotFound();

            if (cuerpo.PersonaId is { } personaId)
            {
                if (!await db.Personas.AnyAsync(p => p.Id == personaId && p.InstitucionId == inst, ct))
                    return Results.NotFound();
                if (await db.Usuarios.AnyAsync(u => u.InstitucionId == inst && u.PersonaId == personaId
                        && u.Id != id && u.Activo, ct))
                    return Results.Conflict(new { error = "La persona ya est\u00e1 ligada a otro usuario activo." });
            }

            var anterior = usuario.PersonaId;
            if (anterior == cuerpo.PersonaId) return Results.NoContent();

            usuario.PersonaId = cuerpo.PersonaId;
            await db.SaveChangesAsync(ct);

            var accion = cuerpo.PersonaId is null ? "usuario_persona_desligada" : "usuario_persona_asignada";
            await bitacora.Registrar(accion, "usuario", id.ToString(),
                $"{{\"personaId\":{(anterior?.ToString() ?? "null")}}}", ct);
            return Results.NoContent();
        });
    }

    /// <summary>Actor con permiso usuarios.{accion} dentro de una institucion (null = sin permiso).</summary>
    private static async Task<Usuario?> Actor(HttpContext http, string accion, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }
}
