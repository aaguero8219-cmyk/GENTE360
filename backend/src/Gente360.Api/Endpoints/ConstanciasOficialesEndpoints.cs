using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Constancias OFICIALES, lado RH (permiso <c>constancias.emitir</c>): bandeja de pendientes, emitir (genera el PDF sin
/// el QR de GENTE360, crea el paquete de firma en RUBRICA con la cedula del RH actuante y pasa la solicitud a EnFirma) y
/// rechazar. Diseno Inc 14, 7.1. Si <c>Rubrica:Habilitado=false</c>, emitir responde 503.
/// </summary>
public static class ConstanciasOficialesEndpoints
{
    public static void MapConstanciasOficiales(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/constancias/oficiales").RequireAuthorization();

        g.MapGet("/bandeja", async (HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudConstanciaOficialRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            return Results.Ok((await repo.BandejaAsync(inst, ct)).Select(ConstanciasOficialesComun.DtoBandeja).ToList());
        });

        g.MapPost("/{id:long}/emitir", Emitir);

        g.MapPost("/{id:long}/rechazar", async (long id, ConstanciasOficialesComun.RechazarPeticion a, HttpContext http,
            ContextoInstitucionPeticion ctx, ISolicitudConstanciaOficialRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (string.IsNullOrWhiteSpace(a.Motivo))
                return Results.UnprocessableEntity(new { error = "El motivo del rechazo es obligatorio." });
            if (await repo.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            if (!await repo.RechazarAsync(inst, id, actor.Id, a.Motivo.Trim(), ct))
                return Results.Conflict(new { error = "La solicitud ya no se puede rechazar." });
            return Results.Ok((await repo.ObtenerAsync(inst, id, ct)) is { } s ? ConstanciasOficialesComun.Dto(s) : null);
        });
    }

    private static async Task<IResult> Emitir(
        long id, HttpContext http, ContextoInstitucionPeticion ctx,
        ISolicitudConstanciaOficialRepositorio repo, ISolicitudFirmaRepositorio firmas, IServicioConstancias servicio,
        IPersonaRepositorio personas, IOptions<RubricaOpciones> rubricaOpciones, TimeProvider reloj, CancellationToken ct)
    {
        if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var opc = rubricaOpciones.Value;
        if (!opc.Habilitado) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        // El cliente SALIENTE solo esta registrado si Rubrica:Habilitado=true; se resuelve despues del gate para no fallar
        // la resolucion del handler cuando la firma esta apagada.
        if (http.RequestServices.GetService<IClienteRubrica>() is not { } cliente)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        var sol = await repo.ObtenerAsync(inst, id, ct);
        if (sol is null) return Results.NotFound();
        // Guard anti doble-emision: solo desde Solicitada (si ya EnFirma/Firmada/Rechazada -> 409, sin crear otro paquete).
        if (sol.Estado != EstadoConstanciaOficial.Solicitada)
            return Results.Conflict(new { error = "La solicitud no est\u00e1 pendiente de emisi\u00f3n." });

        // Cedula del RH actuante: Usuario.PersonaId -> Persona.NumeroIdentificacion (baranda local; RUBRICA es el gate real).
        if (actor.PersonaId is not { } rhPersonaId)
            return Results.UnprocessableEntity(new { error = "Tu usuario no est\u00e1 ligado a un funcionario; no pod\u00e9s firmar." });
        var rhPersona = await personas.ObtenerAsync(inst, rhPersonaId, ct);
        if (rhPersona is null || string.IsNullOrWhiteSpace(rhPersona.NumeroIdentificacion))
            return Results.UnprocessableEntity(new { error = "El funcionario de RH no tiene una identificaci\u00f3n registrada para firmar." });
        var cedula = rhPersona.NumeroIdentificacion.Trim();

        // PDF de la constancia SIN el QR de GENTE360 (RUBRICA pone su propio sello).
        var paraFirma = await servicio.GenerarParaFirmaAsync(inst, sol.PersonaId, sol.Tipo, ct);
        if (paraFirma.Pdf is not { } pdf)
            return Results.UnprocessableEntity(new { error = ConstanciasOficialesComun.MensajeFallo(paraFirma.Fallo), motivo = paraFirma.Fallo?.ToString() });

        // referenciaExterna = g360-{inst}-const-{solicitudId}-{intento}; intento = n\u00ba de SolicitudFirma previas + 1.
        var intento = await firmas.ContarPorEntidadAsync(inst, ConstanciasOficialesComun.EntidadTipo, sol.Id, ct) + 1;
        var referencia = string.Create(CultureInfo.InvariantCulture, $"g360-{inst}-const-{sol.Id}-{intento}");
        var urlRetorno = opc.UrlRetornoBase.TrimEnd('/') + "/" + sol.Id.ToString(CultureInfo.InvariantCulture);
        var titulo = "Constancia oficial (" + TipoTexto(sol.Tipo) + ") - " + paraFirma.PersonaNombre;
        var datos = new DatosPaquete(titulo, referencia, [cedula], urlRetorno, FechaLimite: null, Posicion: null);
        var nombreArchivo = "constancia-oficial-" + sol.Id.ToString(CultureInfo.InvariantCulture) + ".pdf";

        PaqueteCreado paquete;
        try
        {
            paquete = await cliente.CrearPaqueteAsync(pdf, nombreArchivo, datos, ct);
        }
        catch (ErrorRubricaException ex)
        {
            // Falla EN FIRME: no se creo SolicitudFirma ni se movio la solicitud (queda en Solicitada). RUBRICA es el gate
            // autoritativo del padron de firmantes (p. ej. cedula desconocida -> 400).
            var estado = ex.Estado is >= 400 and < 500 ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status502BadGateway;
            return Results.Json(new { error = "R\u00daBRICA rechaz\u00f3 la creaci\u00f3n del paquete de firma.", detalle = ex.Message }, statusCode: estado);
        }

        var firma = new SolicitudFirma
        {
            InstitucionId = inst,
            // La persona del expediente destino es el FUNCIONARIO (dueno de la constancia), NO el RH firmante.
            PersonaId = sol.PersonaId,
            Tipo = TipoFirma.ConstanciaOficial,
            ReferenciaExterna = referencia,
            CodigoRubrica = paquete.Codigo,
            Estado = EstadoFirma.Enviada,
            FirmantesJson = JsonSerializer.Serialize(new[] { new { cedula } }),
            EntidadTipo = ConstanciasOficialesComun.EntidadTipo,
            EntidadId = sol.Id,
            FechaCreacion = reloj.GetUtcNow(),
        };
        try
        {
            await firmas.CrearEnviadaAsync(firma, actor.Id, ct);
        }
        catch (DbUpdateException)
        {
            // Indice unico (institucion, referencia): un doble clic concurrente con la misma referencia ya creo el paquete.
            return Results.Conflict(new { error = "La constancia ya est\u00e1 en proceso de firma." });
        }

        if (!await repo.MarcarEnFirmaAsync(inst, sol.Id, firma.Id, actor.Id, ct))
        {
            // Otra emision concurrente movio la solicitud antes: se deja sin efecto esta SolicitudFirma.
            await firmas.MarcarCanceladaAsync(inst, firma.Id, actor.Id, ct);
            return Results.Conflict(new { error = "La constancia ya est\u00e1 en proceso de firma." });
        }

        return Results.Ok(new { urlFirma = paquete.UrlFirma, codigo = paquete.Codigo, solicitudFirmaId = firma.Id, referencia });
    }

    private static string TipoTexto(TipoConstancia tipo) => tipo switch
    {
        TipoConstancia.Laboral => "laboral",
        TipoConstancia.Salarial => "salarial",
        TipoConstancia.TiempoLaborado => "tiempo laborado",
        _ => "constancia",
    };

    private static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != ctx.InstitucionId) return null;
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "constancias", "emitir") ? actor : null;
    }
}
