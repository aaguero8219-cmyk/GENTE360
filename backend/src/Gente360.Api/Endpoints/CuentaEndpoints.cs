using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Operaciones del usuario autenticado sobre su propia cuenta (cambio de contrase\u00f1a).</summary>
public static class CuentaEndpoints
{
    public const int LargoMinimoClave = 10;

    public sealed record CambiarClave(string? ClaveActual, string? ClaveNueva);

    public static void MapCuenta(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me").RequireAuthorization()
            .RequireRateLimiting(MfaEnrolamientoEndpoints.PoliticaLimite);

        g.MapPost("/clave", async (CambiarClave p, Gente360DbContext db, IContextoUsuario actor, JwtEmisor jwt,
            IBitacoraServicio bitacora, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            var usuario = actor.UsuarioId is { } uid
                ? await db.Usuarios.IncluirAutorizacion()
                    .FirstOrDefaultAsync(u => u.Id == uid && u.Activo, ct)
                : null;
            if (usuario is null) return Results.Unauthorized();

            // 400 (no 401): el front cierra la sesion ante cualquier 401 fuera de /auth.
            if (string.IsNullOrEmpty(p.ClaveActual) || !HashContrasena.Verificar(p.ClaveActual, usuario.ContrasenaHash))
            {
                await bitacora.Registrar("clave_cambio_fallido", "usuario", usuario.Id.ToString(), ct: ct);
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "La contrase\u00f1a actual no es correcta.");
            }
            if (string.IsNullOrEmpty(p.ClaveNueva) || p.ClaveNueva.Length < LargoMinimoClave)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: $"La contrase\u00f1a nueva debe tener al menos {LargoMinimoClave} caracteres.");

            // Al dejar una clave temporal se suspende cualquier confirmacion hecha mientras existia (carrera con el
            // restablecimiento o dato anterior): quien administra la conocia. El acceso exige confirmar despues del cambio.
            if (usuario is { DebeCambiarClave: true, InstitucionId: { } inst })
                await custodia.SuspenderAsync(inst, usuario.Id, "Cambio de clave temporal", ct);

            usuario.ContrasenaHash = HashContrasena.Hash(p.ClaveNueva);
            usuario.DebeCambiarClave = false;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("clave_cambiada", "usuario", usuario.Id.ToString(), ct: ct);
            return Results.Ok(new AutenticacionEndpoints.TokenRespuesta(jwt.Emitir(usuario)));
        });
    }
}
