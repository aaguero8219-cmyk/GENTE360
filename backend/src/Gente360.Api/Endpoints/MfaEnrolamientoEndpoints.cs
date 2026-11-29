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
    public const string PoliticaLimite = "mfa";

    public sealed record IniciarMfaRespuesta(string SecretoBase32, string UriProvisionamiento);
    public sealed record EstadoMfaRespuesta(bool Habilitado);
    public sealed record ConfirmarMfa(string? Codigo);
    public sealed record DesactivarMfa(string? Codigo);

    public static void MapMfaEnrolamiento(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/mfa").RequireAuthorization().RequireRateLimiting(PoliticaLimite);

        g.MapGet("/", async (Gente360DbContext db, IContextoUsuario actor, CancellationToken ct) =>
        {
            var usuario = await CargarAsync(db, actor, ct);
            return usuario is null ? Results.Unauthorized() : Results.Ok(new EstadoMfaRespuesta(usuario.MfaHabilitado));
        });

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

            // 400 (no 401): el front cierra la sesion ante cualquier 401 fuera de /auth.
            if (!TotpServicio.Verificar(protector.Descifrar(usuario.TotpSecret), p.Codigo, usuario.TotpUltimoStep, out var step))
            {
                await bitacora.Registrar("mfa_enrolamiento_fallido", "usuario", usuario.Id.ToString(), ct: ct);
                return CodigoInvalido();
            }

            usuario.MfaHabilitado = true;
            usuario.TotpUltimoStep = step;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("mfa_habilitado", "usuario", usuario.Id.ToString(), ct: ct);
            return Results.NoContent();
        });

        g.MapPost("/desactivar", async (DesactivarMfa p, Gente360DbContext db, IContextoUsuario actor,
            IProtectorSecretos protector, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var usuario = await CargarAsync(db, actor, ct);
            if (usuario is null) return Results.Unauthorized();
            if (!usuario.MfaHabilitado)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "MFA no est\u00e1 habilitado.");

            if (!TotpServicio.Verificar(protector.Descifrar(usuario.TotpSecret), p.Codigo, usuario.TotpUltimoStep, out var step))
                return CodigoInvalido();

            usuario.MfaHabilitado = false;
            usuario.TotpSecret = null;
            usuario.TotpUltimoStep = null;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("mfa_desactivado", "usuario", usuario.Id.ToString(), ct: ct);
            return Results.NoContent();
        });
    }

    private static IResult CodigoInvalido() =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "El c\u00f3digo no es v\u00e1lido.");

    // Tracking: la institucion (RLS) ya la fijo el middleware; se acota ademas por el id del token.
    private static async Task<Usuario?> CargarAsync(
        Gente360DbContext db, IContextoUsuario actor, CancellationToken ct) =>
        actor.UsuarioId is { } uid
            ? await db.Usuarios.FirstOrDefaultAsync(u => u.Id == uid && u.Activo, ct)
            : null;
}
