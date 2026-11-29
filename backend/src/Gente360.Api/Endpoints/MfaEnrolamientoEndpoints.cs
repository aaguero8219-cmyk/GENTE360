using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Enrolamiento MFA (TOTP) del usuario autenticado sobre SI MISMO. El secreto se guarda CIFRADO desde
/// <c>iniciar</c> (con MfaHabilitado=false); el base32 en claro solo viaja una vez, en la respuesta de iniciar.
/// </summary>
public static class MfaEnrolamientoEndpoints
{
    public sealed record IniciarMfaRespuesta(string SecretoBase32, string UriProvisionamiento);
    public sealed record ConfirmarMfa(string? Codigo);

    public static void MapMfaEnrolamiento(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/mfa").RequireAuthorization();

        g.MapPost("/iniciar", async (Gente360DbContext db, IContextoUsuario actor, IProtectorSecretos protector,
            CancellationToken ct) =>
        {
            var usuario = await CargarAsync(db, actor, ct);
            if (usuario is null) return Results.Unauthorized();
            if (usuario.MfaHabilitado)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "La autenticaci\u00f3n de dos factores ya est\u00e1 habilitada; desact\u00edvela primero.");

            var secreto = TotpServicio.NuevoSecreto();
            usuario.TotpSecret = protector.Cifrar(secreto);
            usuario.MfaHabilitado = false;
            usuario.TotpUltimoStep = null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new IniciarMfaRespuesta(secreto, TotpServicio.UriProvisionamiento(secreto, usuario.Correo)));
        });

        g.MapPost("/confirmar", async (ConfirmarMfa p, Gente360DbContext db, IContextoUsuario actor,
            IProtectorSecretos protector, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var usuario = await CargarAsync(db, actor, ct);
            if (usuario is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(usuario.TotpSecret) || usuario.MfaHabilitado)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "No hay un enrolamiento de dos factores pendiente de confirmar.");

            if (!TotpServicio.Verificar(protector.Descifrar(usuario.TotpSecret), p.Codigo, usuario.TotpUltimoStep, out var step))
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "C\u00f3digo inv\u00e1lido.");

            usuario.MfaHabilitado = true;
            usuario.TotpUltimoStep = step;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("mfa_habilitado", "usuario", usuario.Id.ToString(), ct: ct);
            return Results.NoContent();
        });

        g.MapPost("/desactivar", async (Gente360DbContext db, IContextoUsuario actor, IBitacoraServicio bitacora,
            CancellationToken ct) =>
        {
            var usuario = await CargarAsync(db, actor, ct);
            if (usuario is null) return Results.Unauthorized();

            usuario.MfaHabilitado = false;
            usuario.TotpSecret = null;
            usuario.TotpUltimoStep = null;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("mfa_desactivado", "usuario", usuario.Id.ToString(), ct: ct);
            return Results.NoContent();
        });
    }

    // Tracking: la institucion (RLS) ya la fijo el middleware; se acota ademas por el id del token.
    private static async Task<Usuario?> CargarAsync(
        Gente360DbContext db, IContextoUsuario actor, CancellationToken ct) =>
        actor.UsuarioId is { } uid
            ? await db.Usuarios.FirstOrDefaultAsync(u => u.Id == uid && u.Activo, ct)
            : null;
}
