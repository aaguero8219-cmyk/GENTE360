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

    public const string PoliticaLimite = "auth";

    public static void MapAutenticacion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/auth").AllowAnonymous().RequireRateLimiting(PoliticaLimite);

        g.MapPost("/login", async (LoginPeticion p, Gente360DbContext db, ContextoInstitucionPeticion contexto,
            JwtEmisor jwt, IBitacoraServicio bitacora, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(p.Correo) || string.IsNullOrEmpty(p.Contrasena))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["credenciales"] = ["Correo y contrase\u00f1a son obligatorios."] });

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
                    await bitacora.Registrar("login_fallido", "sesion", null,
                        DetalleIntento(p.Correo.Trim().ToLowerInvariant(), http), ct);
                    return NoAutorizado();
                }
            }
            contexto.Establecer(institucionId);

            var correo = p.Correo.Trim().ToLowerInvariant();
            var usuario = await db.Usuarios
                .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
                .Include(u => u.AccesosReservados)
                .FirstOrDefaultAsync(u => u.Correo == correo && u.InstitucionId == institucionId, ct);

            var ok = HashContrasena.Verificar(p.Contrasena, usuario?.ContrasenaHash ?? HashRelleno.Value);
            if (usuario is null || !usuario.Activo || !ok)
            {
                await bitacora.Registrar("login_fallido", "sesion", usuario?.Id.ToString(), DetalleIntento(correo, http), ct);
                return NoAutorizado();
            }

            if (usuario.MfaHabilitado)
                return Results.Ok(new LoginRespuesta(true, jwt.EmitirReto(usuario), null));

            await bitacora.Registrar("login", "sesion", usuario.Id.ToString(), ct: ct);
            return Results.Ok(new LoginRespuesta(false, null, jwt.Emitir(usuario)));
        });

        g.MapPost("/mfa", async (MfaPeticion p, Gente360DbContext db, ContextoInstitucionPeticion contexto,
            JwtEmisor jwt, IBitacoraServicio bitacora, IProtectorSecretos protector, HttpContext http, CancellationToken ct) =>
        {
            var reto = await jwt.ValidarRetoAsync(p.Reto);
            if (reto is null) return NoAutorizado();

            contexto.Establecer(reto.Value.InstitucionId);
            var usuario = await db.Usuarios
                .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
                .Include(u => u.AccesosReservados)
                .FirstOrDefaultAsync(u => u.Id == reto.Value.UsuarioId && u.InstitucionId == reto.Value.InstitucionId, ct);

            long stepAceptado = 0;
            var valido = usuario is { Activo: true, MfaHabilitado: true }
                && TotpServicio.Verificar(protector.Descifrar(usuario.TotpSecret), p.Codigo, usuario.TotpUltimoStep, out stepAceptado);
            if (valido)
            {
                // Anti-replay atomico: solo avanza el step si sigue siendo mayor al guardado (dos peticiones
                // simultaneas con el mismo codigo: una sola gana).
                var step = stepAceptado;
                var filas = await db.Usuarios
                    .Where(u => u.Id == usuario!.Id && (u.TotpUltimoStep == null || u.TotpUltimoStep < step))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpUltimoStep, step), ct);
                valido = filas == 1;
            }
            if (!valido)
            {
                await bitacora.Registrar("mfa_fallido", "sesion", usuario?.Id.ToString(), DetalleIntento(usuario?.Correo, http), ct);
                return NoAutorizado();
            }

            await bitacora.Registrar("login", "sesion", usuario.Id.ToString(), ct: ct);
            return Results.Ok(new TokenRespuesta(jwt.Emitir(usuario)));
        });
    }

    // Payload de bitacora para deteccion: correo intentado (acotado) e IP del cliente.
    private static string DetalleIntento(string? correo, HttpContext http) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            correo = correo is { Length: > 200 } ? correo[..200] : correo,
            ip = http.Connection.RemoteIpAddress?.ToString(),
        });

    // Respuesta uniforme: no revela si fallo el usuario, la institucion, la contrasena o el codigo.
    private static IResult NoAutorizado() =>
        Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Credenciales inv\u00e1lidas.");
}
