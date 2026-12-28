using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Roles de la institucion y catalogo de permisos: lectura (roles.ver) y edicion (roles.editar).</summary>
public static class RolesEndpoints
{
    public const string Recurso = "roles";

    public sealed record RolLista(long Id, string Nombre, bool EsAdmin, bool Activo, string[] Permisos);
    public sealed record PermisoCatalogo(string Recurso, string Accion, string Clave);
    public sealed record CrearRol(string Nombre, bool EsAdmin, string[] Permisos);
    public sealed record EditarRol(string Nombre, bool EsAdmin, bool Activo, string[] Permisos);

    private const string ErrSinAdmin = "La instituci\u00f3n no puede quedar sin un administrador activo.";

    public static void MapRoles(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/roles").RequireAuthorization();

        g.MapGet("/", async (HttpContext http, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await Actor(http, "ver", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var roles = await db.Roles.AsNoTracking()
                .Where(r => r.InstitucionId == inst)
                .OrderBy(r => r.Nombre).ThenBy(r => r.Id)
                .Select(r => new
                {
                    r.Id, r.Nombre, r.EsAdmin, r.Activo,
                    Permisos = r.Permisos.Select(p => p.Permiso.Recurso + "." + p.Permiso.Accion).ToList(),
                })
                .ToListAsync(ct);

            return Results.Ok(roles.Select(r => new RolLista(r.Id, r.Nombre, r.EsAdmin, r.Activo,
                r.Permisos.Order().ToArray())));
        });

        app.MapGet("/permisos", async (HttpContext http, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await Actor(http, "ver", ct) is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var lista = await db.Permisos.AsNoTracking()
                .OrderBy(p => p.Recurso).ThenBy(p => p.Accion)
                .Select(p => new { p.Recurso, p.Accion })
                .ToListAsync(ct);
            return Results.Ok(lista.Select(p => new PermisoCatalogo(p.Recurso, p.Accion, p.Recurso + "." + p.Accion)));
        }).RequireAuthorization();

        g.MapPost("/", async (CrearRol cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var nombre = (cuerpo.Nombre ?? "").Trim();
            if (nombre.Length == 0)
                return Results.BadRequest(new { error = "El nombre es obligatorio." });

            var permisoIds = await ResolverPermisosAsync(db, cuerpo.Permisos, ct);
            if (permisoIds is null)
                return Results.BadRequest(new { error = "Alg\u00fan permiso no existe en el cat\u00e1logo." });

            if (await db.Roles.AnyAsync(r => r.InstitucionId == inst && r.Nombre == nombre, ct))
                return Results.Conflict(new { error = "Ya existe un rol con ese nombre." });

            var rol = new Rol { InstitucionId = inst, Nombre = nombre, EsAdmin = cuerpo.EsAdmin, Activo = true };
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.Roles.Add(rol);
                await db.SaveChangesAsync(ct);
                foreach (var pid in permisoIds)
                    db.RolPermisos.Add(new RolPermiso { RolId = rol.Id, PermisoId = pid, InstitucionId = inst });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Carrera contra un indice unico de nombre: mismo resultado que la pre-validacion.
                return Results.Conflict(new { error = "Ya existe un rol con ese nombre." });
            }

            await bitacora.Registrar("rol_creado", "rol", rol.Id.ToString(), null, ct);
            return Results.Created($"/roles/{rol.Id}", new { id = rol.Id });
        });

        g.MapPut("/{id:long}", async (long id, EditarRol cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var rol = await db.Roles.Include(r => r.Permisos)
                .FirstOrDefaultAsync(r => r.Id == id && r.InstitucionId == inst, ct);
            if (rol is null) return Results.NotFound();

            var nombre = (cuerpo.Nombre ?? "").Trim();
            if (nombre.Length == 0)
                return Results.BadRequest(new { error = "El nombre es obligatorio." });

            var permisoIds = await ResolverPermisosAsync(db, cuerpo.Permisos, ct);
            if (permisoIds is null)
                return Results.BadRequest(new { error = "Alg\u00fan permiso no existe en el cat\u00e1logo." });

            if (await db.Roles.AnyAsync(r => r.InstitucionId == inst && r.Nombre == nombre && r.Id != id, ct))
                return Results.Conflict(new { error = "Ya existe un rol con ese nombre." });

            if (await QuedariaSinAdminAsync(db, inst, rol, cuerpo.EsAdmin, cuerpo.Activo, ct))
                return Results.Conflict(new { error = ErrSinAdmin });

            // Si una custodia vigente tiene el rol, la edicion no puede hacerla inapta: pasar a administracion o AGREGAR
            // roles.editar, usuarios.editar o un permiso de recurso reservado.
            var agregados = permisoIds.Except(rol.Permisos.Select(p => p.PermisoId)).ToArray();
            if (await custodia.ConflictoEdicionRolAsync(inst, id, cuerpo.EsAdmin && !rol.EsAdmin, agregados, ct) is { } conflicto)
                return Results.Conflict(new { error = conflicto });

            // ANTES de otorgar: una confirmacion huerfana (sin rol que la respalde) no debe revivir con el rol nuevo.
            await custodia.RevocarSinRespaldoAsync(inst, ct);

            var anterior = $"{{\"nombre\":\"{Escapar(rol.Nombre)}\",\"esAdmin\":{Bool(rol.EsAdmin)},\"activo\":{Bool(rol.Activo)},"
                + "\"permisos\":[" + string.Join(",", rol.Permisos.Select(p => p.PermisoId).Order()) + "]}";

            rol.Nombre = nombre;
            rol.EsAdmin = cuerpo.EsAdmin;
            rol.Activo = cuerpo.Activo;
            db.RolPermisos.RemoveRange(rol.Permisos);
            foreach (var pid in permisoIds)
                db.RolPermisos.Add(new RolPermiso { RolId = id, PermisoId = pid, InstitucionId = inst });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(new { error = "Ya existe un rol con ese nombre." });
            }

            await bitacora.Registrar("rol_editado", "rol", id.ToString(), anterior, ct);
            // Despues del commit: las confirmaciones reservadas que ya no respalda ningun rol activo se borran.
            await custodia.RevocarSinRespaldoAsync(inst, ct);
            return Results.NoContent();
        });

        g.MapDelete("/{id:long}", async (long id, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var rol = await db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.InstitucionId == inst, ct);
            if (rol is null) return Results.NotFound();
            if (!rol.Activo) return Results.NoContent();

            if (await QuedariaSinAdminAsync(db, inst, rol, rol.EsAdmin, false, ct))
                return Results.Conflict(new { error = ErrSinAdmin });

            rol.Activo = false;
            await db.SaveChangesAsync(ct);

            await bitacora.Registrar("rol_desactivado", "rol", id.ToString(), null, ct);
            await custodia.RevocarSinRespaldoAsync(inst, ct);
            return Results.NoContent();
        });
    }

    private static string Bool(bool b) => b ? "true" : "false";

    private static string Escapar(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>Ids de permiso para las claves recurso.accion (sin duplicados); null si alguna no existe en el catalogo.</summary>
    private static async Task<long[]?> ResolverPermisosAsync(Gente360DbContext db, string[]? claves, CancellationToken ct)
    {
        var pedidas = (claves ?? []).Select(c => (c ?? "").Trim()).Distinct().ToArray();
        if (pedidas.Length == 0) return [];
        var catalogo = await db.Permisos.AsNoTracking().Select(p => new { p.Id, p.Recurso, p.Accion }).ToListAsync(ct);
        var porClave = catalogo.ToDictionary(p => p.Recurso + "." + p.Accion, p => p.Id);
        var ids = new List<long>();
        foreach (var c in pedidas)
        {
            if (!porClave.TryGetValue(c, out var id)) return null;
            ids.Add(id);
        }
        return [.. ids];
    }

    /// <summary>
    /// Invariante: la institucion conserva al menos un usuario activo con un rol administrador activo.
    /// Solo aplica si el rol hoy cuenta como administrador activo y dejaria de serlo; entonces exige que
    /// algun usuario activo conserve OTRO rol administrador activo. Misma limitacion de atomicidad que
    /// UsuariosEndpoints.QuedariaSinAdminAsync (aceptada como brecha de endurecimiento).
    /// </summary>
    private static async Task<bool> QuedariaSinAdminAsync(Gente360DbContext db, long inst, Rol rol,
        bool esAdminNuevo, bool activoNuevo, CancellationToken ct)
    {
        var calificaHoy = rol.EsAdmin && rol.Activo;
        var calificaDespues = esAdminNuevo && activoNuevo;
        if (!calificaHoy || calificaDespues) return false;

        // Si ningun usuario activo usa este rol, el conjunto de administradores no cambia.
        var tieneUsuarios = await db.Usuarios.AnyAsync(u => u.InstitucionId == inst && u.Activo
            && u.Roles.Any(ur => ur.RolId == rol.Id), ct);
        if (!tieneUsuarios) return false;

        var otroAdmin = await db.Usuarios.AnyAsync(u => u.InstitucionId == inst && u.Activo
            && u.Roles.Any(ur => ur.RolId != rol.Id && ur.Rol.EsAdmin && ur.Rol.Activo), ct);
        return !otroAdmin;
    }

    /// <summary>Actor con permiso roles.{accion} dentro de una institucion (null = sin permiso).</summary>
    private static async Task<Usuario?> Actor(HttpContext http, string accion, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }
}
