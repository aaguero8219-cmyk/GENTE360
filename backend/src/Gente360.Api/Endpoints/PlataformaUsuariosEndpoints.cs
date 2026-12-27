using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Cuentas de la PLATAFORMA (usuario con institucion_id null y rol admin_plataforma), administradas SOLO por la
/// plataforma (<see cref="InstitucionesEndpoints.PoliticaAdminPlataforma"/>). Existen para la doble aprobacion de los
/// parametros nacionales: quien propone no aprueba (lo impiden el codigo y un CHECK), asi que hacen falta al menos DOS
/// cuentas. La RLS de usuario/usuario_rol, con la sesion sin institucion (app.institucion_id reseteado), solo deja ver
/// y escribir filas con institucion_id null; el indice unico (institucion_id, correo) es NULLS NOT DISTINCT, de modo que
/// la BD rechaza dos cuentas de plataforma con el mismo correo. La clave temporal se devuelve UNA sola vez y obliga a
/// cambiarla en el primer ingreso. La bitacora va DESPUES del commit y lleva solo ids y correo, nunca la clave.
/// </summary>
public static class PlataformaUsuariosEndpoints
{
    public sealed record CrearAdminPlataforma(string Correo, string Nombre);

    public static void MapPlataformaUsuarios(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/plataforma/usuarios")
            .RequireAuthorization(InstitucionesEndpoints.PoliticaAdminPlataforma);

        g.MapPost("/", CrearAsync);
    }

    private static async Task<IResult> CrearAsync(CrearAdminPlataforma cuerpo, Gente360DbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (usuario.UsuarioId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);

        var correo = (cuerpo.Correo ?? "").Trim().ToLowerInvariant();
        if (!CorreoValido(correo))
            return Results.BadRequest(new { error = "El correo no es v\u00e1lido." });
        var nombre = (cuerpo.Nombre ?? "").Trim();
        if (nombre.Length == 0)
            return Results.BadRequest(new { error = "El nombre es obligatorio." });

        // El rol admin_plataforma es global (institucion_id null) y lo deja la semilla; sin el no se puede crear la cuenta.
        var rolId = await db.Roles
            .Where(r => r.InstitucionId == null && r.Nombre == InstitucionesEndpoints.RolAdminPlataforma && r.Activo)
            .Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        if (rolId is null)
            return Results.Problem("No existe el rol de administrador de plataforma.",
                statusCode: StatusCodes.Status500InternalServerError);

        if (await db.Usuarios.AnyAsync(u => u.InstitucionId == null && u.Correo == correo, ct))
            return Results.Conflict(new { error = "Ya existe una cuenta de plataforma con ese correo." });

        var clave = GeneradorClaves.Nueva();
        var cuenta = new Usuario
        {
            InstitucionId = null, Correo = correo, Nombre = nombre,
            ContrasenaHash = HashContrasena.Hash(clave), DebeCambiarClave = true, Activo = true,
        };
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.Usuarios.Add(cuenta);
            await db.SaveChangesAsync(ct);
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = cuenta.Id, RolId = rolId.Value, InstitucionId = null });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Carrera contra el indice unico (institucion_id, correo) NULLS NOT DISTINCT: mismo resultado que el prechequeo.
            return Results.Conflict(new { error = "Ya existe una cuenta de plataforma con ese correo." });
        }

        await bitacora.Registrar("usuario_plataforma_creado", "usuario", cuenta.Id.ToString(), null, ct);
        return Results.Created($"/plataforma/usuarios/{cuenta.Id}", new { id = cuenta.Id, claveTemporal = clave });
    }

    private static bool CorreoValido(string correo)
    {
        if (correo.Length == 0 || correo.Length > 254) return false;
        try { return new System.Net.Mail.MailAddress(correo).Address == correo; }
        catch (FormatException) { return false; }
    }
}
