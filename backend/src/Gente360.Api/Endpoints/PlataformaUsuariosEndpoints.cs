using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Cuentas de la PLATAFORMA (usuario con institucion_id null y rol admin_plataforma), administradas SOLO por la
/// plataforma (<see cref="InstitucionesEndpoints.PoliticaAdminPlataforma"/>). Existen para la doble aprobacion de los
/// parametros nacionales: quien propone no aprueba (lo impiden el codigo y un CHECK), asi que hacen falta al menos DOS
/// cuentas. La RLS de usuario/usuario_rol, con la sesion sin institucion (app.institucion_id reseteado), solo deja ver
/// y escribir filas con institucion_id null; el indice unico (institucion_id, correo) es NULLS NOT DISTINCT, de modo que
/// la BD rechaza dos cuentas de plataforma con el mismo correo.
/// La clave temporal NUNCA vuelve a quien crea la cuenta: se envia solo al correo de la cuenta nueva
/// (<see cref="IEnvioClaveTemporal"/>). Si volviera, una sola persona podria ingresar con ella, cambiarla y controlar las
/// dos cuentas, con lo que la doble aprobacion quedaria en una sola mano. Por eso: sin canal de correo no se crea (503);
/// si el envio falla la cuenta no se crea (502); crear exige step-up de quien crea. La clave obliga a cambiarla en el
/// primer ingreso. La bitacora va DESPUES del commit y lleva el correo destino, nunca la clave.
/// Riesgo residual: quien crea elige el correo destino; si usa uno propio, recibe la clave. Para detectarlo, el alta
/// queda en bitacora con el correo y se avisa por correo (sin clave) a TODAS las demas cuentas de plataforma activas.
/// Con una sola cuenta previa ese aviso le llega solo a quien crea: el alta de la segunda cuenta debe hacerse con un
/// testigo y verificar que el correo pertenece a otra persona (ver docs/despliegue-inc28.md).
/// </summary>
public static class PlataformaUsuariosEndpoints
{
    public sealed record CrearAdminPlataforma(string Correo, string Nombre);

    public static void MapPlataformaUsuarios(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/plataforma/usuarios")
            .RequireAuthorization(InstitucionesEndpoints.PoliticaAdminPlataforma);

        g.MapPost("/", CrearAsync).RequireRateLimiting(MfaEnrolamientoEndpoints.PoliticaLimite);
    }

    private static async Task<IResult> CrearAsync(CrearAdminPlataforma cuerpo, Gente360DbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, IEnvioClaveTemporal envio, IVerificadorStepUp stepUp,
        HttpContext http, ILoggerFactory logs, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actorId) return Results.StatusCode(StatusCodes.Status403Forbidden);

        var correo = (cuerpo.Correo ?? "").Trim().ToLowerInvariant();
        if (!CorreoValido(correo))
            return Results.BadRequest(new { error = "El correo no es v\u00e1lido." });
        var nombre = (cuerpo.Nombre ?? "").Trim();
        if (nombre.Length == 0)
            return Results.BadRequest(new { error = "El nombre es obligatorio." });

        if (!envio.Configurado)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "correo_no_configurado",
                detail: "No hay canal de correo configurado: la clave temporal solo se entrega por correo a la cuenta nueva.");

        // Quien crea debe ser una cuenta de plataforma real y activa, y reautenticarse (step-up).
        var actor = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == actorId && u.InstitucionId == null && u.Activo, ct);
        if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (await stepUp.VerificarPlataformaAsync(http, actor, "usuario_plataforma", 0, ct) is { } fallo) return fallo;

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

            // Se envia ANTES del commit: si el correo no sale, la transaccion se revierte y la cuenta no existe.
            try { await envio.EnviarAsync(correo, nombre, clave, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // El mensaje de la excepcion de MailKit no incluye el cuerpo (la clave).
                logs.CreateLogger(typeof(PlataformaUsuariosEndpoints)).LogWarning(ex,
                    "No se pudo enviar la clave temporal de una cuenta de plataforma nueva; se revierte el alta.");
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway, title: "correo_no_enviado",
                    detail: "No se pudo enviar la clave temporal por correo; la cuenta no se cre\u00f3.");
            }
            // Enviado el correo, ya no se cancela: se confirma aunque el cliente se haya desconectado.
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // Carrera contra el indice unico (institucion_id, correo) NULLS NOT DISTINCT: mismo resultado que el prechequeo.
            return Results.Conflict(new { error = "Ya existe una cuenta de plataforma con ese correo." });
        }

        // Aviso (sin clave) a las demas cuentas de plataforma activas. Mejor esfuerzo: la cuenta ya existe.
        var otras = await db.Usuarios.AsNoTracking()
            .Where(u => u.InstitucionId == null && u.Activo && u.Id != cuenta.Id)
            .Select(u => u.Correo).ToListAsync(CancellationToken.None);
        try { await envio.AvisarAltaAsync(otras, correo, nombre, CancellationToken.None); }
        catch (Exception ex)
        {
            logs.CreateLogger(typeof(PlataformaUsuariosEndpoints)).LogWarning(ex,
                "No se pudo avisar a las cuentas de plataforma del alta de la cuenta {Id}.", cuenta.Id);
        }

        // Despues del aviso: si la bitacora fallara, el aviso (el otro control de deteccion) ya salio.
        await bitacora.Registrar("usuario_plataforma_creado", "usuario", cuenta.Id.ToString(), null,
            JsonSerializer.Serialize(new { correo, nombre }), CancellationToken.None);

        return Results.Created($"/plataforma/usuarios/{cuenta.Id}", new { id = cuenta.Id });
    }

    private static bool CorreoValido(string correo)
    {
        if (correo.Length == 0 || correo.Length > 254) return false;
        try { return new System.Net.Mail.MailAddress(correo).Address == correo; }
        catch (FormatException) { return false; }
    }
}
