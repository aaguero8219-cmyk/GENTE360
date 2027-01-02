using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Seguridad;

/// <summary>
/// Compuerta de reautenticacion (step-up) para las aprobaciones. Devuelve null si pasa; si no, un 400/403
/// (nunca 401: el cliente trata 401 como sesion vencida) despues de dejar rastro en bitacora.
/// </summary>
public interface IVerificadorStepUp
{
    /// <param name="ids">Lote (Inc 38): la lista COMPLETA de ids confirmados, que queda en el detalle de la bitacora.</param>
    Task<IResult?> VerificarAsync(HttpContext http, Usuario actor, long inst, string entidad, long entidadId, CancellationToken ct,
        IReadOnlyList<long>? ids = null);

    /// <summary>
    /// Step-up de una cuenta de PLATAFORMA (sin institucion, sin parametros de step-up propios): clave siempre; TOTP
    /// solo si la cuenta tiene MFA habilitado. Mismas respuestas y bitacora que <see cref="VerificarAsync"/>.
    /// </summary>
    Task<IResult?> VerificarPlataformaAsync(HttpContext http, Usuario actor, string entidad, long entidadId, CancellationToken ct);
}

public sealed class VerificadorStepUp(IParametrosStepUpRepositorio parametros, IProtectorSecretos protector,
    IBitacoraServicio bitacora, Gente360DbContext db) : IVerificadorStepUp
{
    public const string CabeceraMetodo = "X-StepUp-Metodo";
    public const string CabeceraCodigo = "X-StepUp-Codigo";

    public async Task<IResult?> VerificarAsync(HttpContext http, Usuario actor, long inst, string entidad, long entidadId, CancellationToken ct,
        IReadOnlyList<long>? ids = null)
    {
        var cfg = await parametros.ObtenerOEfimeroAsync(inst, ct);
        return await VerificarConAsync(http, actor, entidad, entidadId, totpPermitido: cfg.Modo == ModoStepUp.ClaveOTotp, ct, ids);
    }

    public Task<IResult?> VerificarPlataformaAsync(HttpContext http, Usuario actor, string entidad, long entidadId, CancellationToken ct) =>
        VerificarConAsync(http, actor, entidad, entidadId, totpPermitido: true, ct);

    private async Task<IResult?> VerificarConAsync(HttpContext http, Usuario actor, string entidad, long entidadId, bool totpPermitido,
        CancellationToken ct, IReadOnlyList<long>? ids = null)
    {
        var metodo = http.Request.Headers[CabeceraMetodo].ToString().Trim().ToLowerInvariant();
        var codigo = http.Request.Headers[CabeceraCodigo].ToString();
        var id = entidadId.ToString();

        string Detalle() => ids is null
            ? JsonSerializer.Serialize(new { metodo, ruta = http.Request.Path.Value })
            : JsonSerializer.Serialize(new { metodo, ruta = http.Request.Path.Value, ids = ids.Order().ToList() });

        if (string.IsNullOrWhiteSpace(metodo) || string.IsNullOrWhiteSpace(codigo))
        {
            await bitacora.Registrar("stepup_fallido", entidad, id, Detalle(), ct);
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "step_up_requerido",
                detail: "Se requiere confirmar su identidad para aprobar.");
        }

        bool ok;
        if (metodo == "clave")
        {
            ok = HashContrasena.Verificar(codigo, actor.ContrasenaHash);
        }
        else if (metodo == "totp")
        {
            if (!totpPermitido)
            {
                await bitacora.Registrar("stepup_fallido", entidad, id, Detalle(), ct);
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "step_up_invalido",
                    detail: "M\u00e9todo no permitido para esta instituci\u00f3n.");
            }
            if (!actor.MfaHabilitado)
            {
                await bitacora.Registrar("stepup_fallido", entidad, id, Detalle(), ct);
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "step_up_mfa_no_habilitado",
                    detail: "No tiene MFA habilitado.");
            }
            ok = TotpServicio.Verificar(protector.Descifrar(actor.TotpSecret), codigo, actor.TotpUltimoStep, out var step);
            if (ok)
            {
                // Anti-replay atomico (mismo patron que el login MFA).
                var filas = await db.Usuarios
                    .Where(u => u.Id == actor.Id && (u.TotpUltimoStep == null || u.TotpUltimoStep < step))
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpUltimoStep, step), ct);
                ok = filas == 1;
            }
        }
        else ok = false;

        if (!ok)
        {
            await bitacora.Registrar("stepup_fallido", entidad, id, Detalle(), ct);
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "step_up_invalido",
                detail: "La confirmaci\u00f3n de identidad no es v\u00e1lida.");
        }

        await bitacora.Registrar("stepup_confirmado", entidad, id, Detalle(), ct);
        return null;
    }
}
