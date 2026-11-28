using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

public static class AutenticacionEndpoints
{
    public sealed record LoginPeticion(string? Correo, string? Contrasena, string? CodigoInstitucion);
    public sealed record MfaPeticion(string? Reto, string? Codigo);
    public sealed record LoginRespuesta(bool RequiereMfa, string? Reto, string? Token);
    public sealed record TokenRespuesta(string Token);

    // Hash de relleno: el usuario inexistente cuesta lo mismo que uno existente (evita enumerar cuentas por tiempo).
    private static readonly Lazy<string> HashRelleno = new(() => HashContrasena.Hash("relleno-" + Guid.NewGuid()));

    public static void MapAutenticacion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/auth").AllowAnonymous();

        g.MapPost("/login", async (LoginPeticion p, Gente360DbContext db, ContextoInstitucionPeticion contexto,
            JwtEmisor jwt, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(p.Correo) || string.IsNullOrEmpty(p.Contrasena))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["credenciales"] = ["Correo y contraseña son obligatorios."] });

            // 1) Resolver la institucion (tabla global, sin RLS) y fijar el contexto ANTES de buscar al usuario:
            //    con RLS, un usuario de institucion es invisible hasta que el contexto la fija.
            long? institucionId = null;
            var codigo = p.CodigoInstitucion?.Trim();
            if (!string.IsNullOrEmpty(codigo))
            {
                institucionId = await db.Instituciones.Where(i => i.Codigo == codigo)
                    .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
                if (institucionId is null)
                {
                    HashContrasena.Verificar(p.Contrasena, HashRelleno.Value);
                    return NoAutorizado();
                }
            }
            contexto.Establecer(institucionId);

            var correo = p.Correo.Trim();
            var usuario = await db.Usuarios.Include(u => u.Roles).ThenInclude(r => r.Rol)
                .FirstOrDefaultAsync(u => u.Correo == correo && u.InstitucionId == institucionId, ct);

            var ok = HashContrasena.Verificar(p.Contrasena, usuario?.ContrasenaHash ?? HashRelleno.Value);
            if (usuario is null || !usuario.Activo || !ok)
            {
                await bitacora.Registrar("login_fallido", "sesion", usuario?.Id.ToString(), ct: ct);
                return NoAutorizado();
            }

            if (usuario.MfaHabilitado)
                return Results.Ok(new LoginRespuesta(true, jwt.EmitirReto(usuario), null));

            await bitacora.Registrar("login", "sesion", usuario.Id.ToString(), ct: ct);
            return Results.Ok(new LoginRespuesta(false, null, jwt.Emitir(usuario)));
        });

        g.MapPost("/mfa", async (MfaPeticion p, Gente360DbContext db, ContextoInstitucionPeticion contexto,
            JwtEmisor jwt, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var reto = await jwt.ValidarRetoAsync(p.Reto);
            if (reto is null) return NoAutorizado();

            contexto.Establecer(reto.Value.InstitucionId);
            var usuario = await db.Usuarios.Include(u => u.Roles).ThenInclude(r => r.Rol)
                .FirstOrDefaultAsync(u => u.Id == reto.Value.UsuarioId && u.InstitucionId == reto.Value.InstitucionId, ct);

            if (usuario is null || !usuario.Activo || !usuario.MfaHabilitado
                || !TotpServicio.Verificar(usuario.TotpSecret, p.Codigo))
            {
                await bitacora.Registrar("mfa_fallido", "sesion", usuario?.Id.ToString(), ct: ct);
                return NoAutorizado();
            }

            await bitacora.Registrar("login", "sesion", usuario.Id.ToString(), ct: ct);
            return Results.Ok(new TokenRespuesta(jwt.Emitir(usuario)));
        });
    }

    // Respuesta uniforme: no revela si fallo el usuario, la institucion, la contrasena o el codigo.
    private static IResult NoAutorizado() =>
        Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Credenciales inválidas.");
}
