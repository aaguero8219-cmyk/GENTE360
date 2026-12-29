using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Usuarios de la institucion: lista (usuarios.ver) y enlace usuario-persona (usuarios.editar).</summary>
public static class UsuariosEndpoints
{
    public const string Recurso = "usuarios";

    public sealed record UsuarioLista(long Id, string Correo, string Nombre, bool Activo, bool MfaHabilitado,
        long? PersonaId, string? PersonaNombre, string[] Roles);

    public sealed record AsignarPersona(long? PersonaId);

    public sealed record CrearUsuario(string Correo, string Nombre, long[] RolIds);
    public sealed record EditarUsuario(string Nombre, bool Activo);
    public sealed record AsignarRoles(long[] RolIds);

    public static void MapUsuarios(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/usuarios").RequireAuthorization();
        RegistrarCrud(g);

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
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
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

            // ANTES de cambiar el vinculo (falla cerrada, como desactivar y restablecer la clave): quien cambia el vinculo
            // podria redirigir la planilla de otra persona, asi que los accesos de planilla se reconfirman. Si suspender falla,
            // el vinculo no cambia.
            await custodia.SuspenderAccesoAsync(inst, id, RecursosReservados.Planilla, null, "vinculo_persona_cambiado", ct);

            // Inc 33.2 (R11): el vinculo nuevo queda sin confirmar hasta que una custodia de planilla lo confirme (el trigger
            // usuario_vinculo_sin_confirmar lo garantiza tambien para cualquier otra via).
            usuario.PersonaId = cuerpo.PersonaId;
            usuario.PersonaConfirmadaId = null;
            await db.SaveChangesAsync(ct);

            var accion = cuerpo.PersonaId is null ? "usuario_persona_desligada" : "usuario_persona_asignada";
            await bitacora.Registrar(accion, "usuario", id.ToString(),
                $"{{\"personaId\":{(anterior?.ToString() ?? "null")}}}", ct);
            return Results.NoContent();
        });
    }

    private static void RegistrarCrud(RouteGroupBuilder g)
    {
        g.MapPost("/", async (CrearUsuario cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var correo = (cuerpo.Correo ?? "").Trim().ToLowerInvariant();
            if (!CorreoValido(correo))
                return Results.BadRequest(new { error = "El correo no es v\u00e1lido." });
            var nombre = (cuerpo.Nombre ?? "").Trim();
            if (nombre.Length == 0)
                return Results.BadRequest(new { error = "El nombre es obligatorio." });

            var rolIds = (cuerpo.RolIds ?? []).Distinct().ToArray();
            if (!await RolesValidosAsync(db, inst, rolIds, ct))
                return Results.BadRequest(new { error = "Alg\u00fan rol no existe o est\u00e1 inactivo." });

            if (await db.Usuarios.AnyAsync(u => u.InstitucionId == inst && u.Correo == correo, ct))
                return Results.Conflict(new { error = "Ya existe un usuario con ese correo." });

            var clave = GeneradorClaves.Nueva();
            var usuario = new Usuario
            {
                InstitucionId = inst, Correo = correo, Nombre = nombre,
                ContrasenaHash = HashContrasena.Hash(clave), DebeCambiarClave = true, Activo = true,
            };
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.Usuarios.Add(usuario);
                await db.SaveChangesAsync(ct);
                foreach (var rid in rolIds)
                    db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = usuario.Id, RolId = rid, InstitucionId = inst });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Carrera contra el indice unico (institucion_id, correo): mismo resultado que la pre-validacion.
                return Results.Conflict(new { error = "Ya existe un usuario con ese correo." });
            }

            await bitacora.Registrar("usuario_creado", "usuario", usuario.Id.ToString(), null, ct);
            return Results.Created($"/usuarios/{usuario.Id}", new { id = usuario.Id, claveTemporal = clave });
        });

        g.MapPut("/{id:long}", async (long id, EditarUsuario cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id && u.InstitucionId == inst, ct);
            if (usuario is null) return Results.NotFound();
            var nombre = (cuerpo.Nombre ?? "").Trim();
            if (nombre.Length == 0)
                return Results.BadRequest(new { error = "El nombre es obligatorio." });

            if (!cuerpo.Activo && usuario.Activo
                && await QuedariaSinAdminAsync(db, inst, id, activoNuevo: false, rolIdsNuevos: null, ct))
                return Results.Conflict(new { error = "La instituci\u00f3n no puede quedar sin un administrador activo." });

            // ANTES de desactivar: se suspenden sus accesos reservados y se retira su custodia (si falla, no se desactiva).
            // Reactivar no restaura nada: el acceso exige nueva confirmacion y la custodia una nueva designacion.
            if (!cuerpo.Activo && usuario.Activo)
                await custodia.SuspenderAsync(inst, id, "Desactivaci\u00f3n del usuario", ct);

            var anterior = $"{{\"nombre\":\"{Escapar(usuario.Nombre)}\",\"activo\":{(usuario.Activo ? "true" : "false")}}}";
            usuario.Nombre = nombre;
            // Inc 33.2 (R11): reactivar no restaura el vinculo usuario-persona; una custodia lo confirma otra vez.
            if (cuerpo.Activo && !usuario.Activo) usuario.PersonaConfirmadaId = null;
            usuario.Activo = cuerpo.Activo;
            await db.SaveChangesAsync(ct);

            await bitacora.Registrar("usuario_editado", "usuario", id.ToString(), anterior, ct);
            await custodia.RevocarSinRespaldoAsync(inst, ct);
            return Results.NoContent();
        });

        g.MapPut("/{id:long}/roles", async (long id, AsignarRoles cuerpo, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var usuario = await db.Usuarios.Include(u => u.Roles)
                .FirstOrDefaultAsync(u => u.Id == id && u.InstitucionId == inst, ct);
            if (usuario is null) return Results.NotFound();

            var rolIds = (cuerpo.RolIds ?? []).Distinct().ToArray();
            if (!await RolesValidosAsync(db, inst, rolIds, ct))
                return Results.BadRequest(new { error = "Alg\u00fan rol no existe o est\u00e1 inactivo." });

            if (await QuedariaSinAdminAsync(db, inst, id, activoNuevo: usuario.Activo, rolIdsNuevos: rolIds, ct))
                return Results.Conflict(new { error = "La instituci\u00f3n no puede quedar sin un administrador activo." });

            // Una custodia vigente nunca recibe un rol que la haga inapta (admin, roles/usuarios.editar o un recurso reservado):
            // dejaria de poder confirmar sin aviso.
            if (await custodia.ConflictoRolesDeCustodiaAsync(inst, id, rolIds, ct) is { } conflicto)
                return Results.Conflict(new { error = conflicto });

            // ANTES de otorgar: una confirmacion huerfana (sin rol que la respalde) no debe revivir con el rol nuevo.
            await custodia.RevocarSinRespaldoAsync(inst, ct);

            var anterior = "[" + string.Join(",", usuario.Roles.Select(r => r.RolId).Order()) + "]";
            db.UsuarioRoles.RemoveRange(usuario.Roles);
            foreach (var rid in rolIds)
                db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = id, RolId = rid, InstitucionId = inst });
            await db.SaveChangesAsync(ct);

            await bitacora.Registrar("usuario_roles", "usuario", id.ToString(), anterior, ct);
            // Despues del commit: quitar el rol borra la confirmacion; devolverlo exige confirmar otra vez.
            await custodia.RevocarSinRespaldoAsync(inst, ct);
            return Results.NoContent();
        });

        g.MapPost("/{id:long}/reset-clave", async (long id, HttpContext http, Gente360DbContext db,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (await Actor(http, "editar", ct) is not { InstitucionId: { } inst })
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id && u.InstitucionId == inst, ct);
            if (usuario is null) return Results.NotFound();

            // ANTES de cambiar la clave: quien la restablece conoce la temporal; se suspenden sus accesos reservados
            // y se retira su custodia (si falla, la clave no cambia).
            await custodia.SuspenderAsync(inst, id, "Restablecimiento de clave", ct);

            var clave = GeneradorClaves.Nueva();
            usuario.ContrasenaHash = HashContrasena.Hash(clave);
            usuario.DebeCambiarClave = true;
            // Inc 33.2 (R11): quien conoce la temporal podria entrar como la persona; el vinculo se confirma otra vez
            // (SuspenderAsync, arriba, ya suspendio los accesos de planilla).
            usuario.PersonaConfirmadaId = null;
            await db.SaveChangesAsync(ct);

            await bitacora.Registrar("usuario_clave_reseteada", "usuario", id.ToString(), null, ct);
            return Results.Ok(new { claveTemporal = clave });
        });
    }

    private static string Escapar(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static bool CorreoValido(string correo)
    {
        if (correo.Length == 0 || correo.Length > 254) return false;
        try { return new System.Net.Mail.MailAddress(correo).Address == correo; }
        catch (FormatException) { return false; }
    }

    /// <summary>Todos los roles existen en la institucion y estan activos.</summary>
    private static async Task<bool> RolesValidosAsync(Gente360DbContext db, long inst, long[] rolIds, CancellationToken ct)
    {
        if (rolIds.Length == 0) return true;
        var validos = await db.Roles.Where(r => r.InstitucionId == inst && r.Activo && rolIds.Contains(r.Id))
            .CountAsync(ct);
        return validos == rolIds.Length;
    }

    /// <summary>
    /// Invariante: la institucion conserva al menos un usuario activo con un rol administrador activo.
    /// Evalua el estado posterior al cambio del usuario <paramref name="usuarioId"/>
    /// (activoNuevo / rolIdsNuevos; null = sin cambio) y devuelve true si quedaria sin ninguno.
    /// Limitacion conocida: el chequeo y la escritura no son atomicos; dos degradaciones simultaneas de
    /// administradores podrian dejar la institucion sin admin (requeriria SELECT FOR UPDATE / serializable).
    /// Aceptado como brecha de endurecimiento para este incremento.
    /// </summary>
    private static async Task<bool> QuedariaSinAdminAsync(Gente360DbContext db, long inst, long usuarioId,
        bool activoNuevo, long[]? rolIdsNuevos, CancellationToken ct)
    {
        var otrosAdmins = await db.Usuarios.AnyAsync(u => u.InstitucionId == inst && u.Id != usuarioId && u.Activo
            && u.Roles.Any(ur => ur.Rol.EsAdmin && ur.Rol.Activo), ct);
        if (otrosAdmins) return false;
        if (!activoNuevo) return true;

        var esAdminPropio = rolIdsNuevos is null
            ? await db.UsuarioRoles.AnyAsync(ur => ur.UsuarioId == usuarioId && ur.Rol.EsAdmin && ur.Rol.Activo, ct)
            : await db.Roles.AnyAsync(r => r.InstitucionId == inst && rolIdsNuevos.Contains(r.Id)
                && r.EsAdmin && r.Activo, ct);
        return !esAdminPropio;
    }

    /// <summary>Actor con permiso usuarios.{accion} dentro de una institucion (null = sin permiso).</summary>
    private static async Task<Usuario?> Actor(HttpContext http, string accion, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }
}
