using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Estructura organizacional del Manual de Puestos (Inc 30 §6.1, §6.2, §6.6, §6.9). Lectura (estructura por clase e historial
/// de titulares) = manual-puestos.ver. Las ausencias del titular afectan la regla de ocupación de la plaza, así que se
/// rigen por plazas.gestionar. La institución sale del contexto de la petición; el corte por defecto es hoy (reloj de Costa Rica).
/// </summary>
public static class ManualPuestosEstructuraEndpoints
{
    private const int MotivoMax = 120;
    private const int ObservacionMax = 1000;

    public sealed record AusenciaAlta(DateOnly? Desde, string? Motivo, string? Observacion);
    public sealed record AusenciaEdicion(string? Motivo, string? Observacion);
    public sealed record ReintegroSolicitud(DateOnly? Fecha);

    public static void MapManualPuestosEstructura(this IEndpointRouteBuilder app)
    {
        var lectura = app.MapGroup("/manual-puestos").RequireAuthorization()
            .RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "ver");
        var escritura = app.MapGroup("/manual-puestos/puestos/{plazaId:long}/ausencias").RequireAuthorization()
            .RequierePermiso(PlazasEndpoints.Recurso, "gestionar");

        lectura.MapGet("/clases/{claseId:long}/estructura", async (long claseId, string? corte, ContextoInstitucionPeticion ctx,
            IEstructuraPuestos estructura, IReloj reloj, CancellationToken ct) =>
        {
            DateOnly fecha;
            if (string.IsNullOrWhiteSpace(corte)) fecha = reloj.HoyCR();
            else if (!DateOnly.TryParseExact(corte.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha))
                return CatalogosEndpoints.Invalido("corte", "El corte debe tener el formato yyyy-MM-dd.");
            return await estructura.PorClaseAsync(ctx.InstitucionId!.Value, claseId, fecha, ct) is { } e ? Results.Ok(e) : Results.NotFound();
        });

        lectura.MapGet("/puestos/{plazaId:long}/titulares", async (long plazaId, ContextoInstitucionPeticion ctx,
            IEstructuraPuestos estructura, CancellationToken ct) =>
            await estructura.TitularesAsync(ctx.InstitucionId!.Value, plazaId, ct) is { } t ? Results.Ok(t) : Results.NotFound());

        escritura.MapPost("", async (long plazaId, AusenciaAlta s, ContextoInstitucionPeticion ctx, Gente360DbContext db,
            IAusenciaTitular ausencias, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await TieneClase(db, ctx.InstitucionId!.Value, plazaId, ct)) return Results.NotFound();
            if (Validar(s.Motivo, s.Observacion) is { } err) return err;
            if (s.Desde is not { } desde) return CatalogosEndpoints.Invalido("desde", "La fecha de inicio de la ausencia es obligatoria.");
            var (r, ausencia) = await ausencias.RegistrarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, plazaId, desde, s.Motivo!, s.Observacion, ct);
            return r == ResultadoAusencia.Ok
                ? Results.Created($"/manual-puestos/puestos/{plazaId}/ausencias/{ausencia!.Id}",
                    new AusenciaVista(ausencia.Id, ausencia.Desde, ausencia.Hasta, ausencia.Motivo, ausencia.Observacion))
                : Mapear(r);
        });

        escritura.MapPut("/{id:long}", async (long plazaId, long id, AusenciaEdicion s, ContextoInstitucionPeticion ctx, Gente360DbContext db,
            IAusenciaTitular ausencias, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await TieneClase(db, ctx.InstitucionId!.Value, plazaId, ct)) return Results.NotFound();
            if (Validar(s.Motivo, s.Observacion) is { } err) return err;
            return Mapear(await ausencias.EditarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, plazaId, id, s.Motivo!, s.Observacion, ct));
        });

        escritura.MapPost("/{id:long}/reintegro", async (long plazaId, long id, ReintegroSolicitud s, ContextoInstitucionPeticion ctx,
            Gente360DbContext db, IAusenciaTitular ausencias, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await TieneClase(db, ctx.InstitucionId!.Value, plazaId, ct)) return Results.NotFound();
            if (s.Fecha is not { } fecha) return CatalogosEndpoints.Invalido("fecha", "La fecha del reintegro es obligatoria.");
            return Mapear(await ausencias.ReintegrarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, plazaId, id, fecha, ct));
        });
    }

    /// <summary>Toda ruta por plaza responde 404 si la plaza no existe en la institución (RLS) o no tiene clase (§6.9).</summary>
    private static Task<bool> TieneClase(Gente360DbContext db, long inst, long plazaId, CancellationToken ct) =>
        db.Plazas.AsNoTracking().AnyAsync(p => p.Id == plazaId && p.InstitucionId == inst && p.ClaseDePuestoId != null, ct);

    /// <summary>El servicio lanza ArgumentException con motivo en blanco o largo: se valida antes para responder 400.</summary>
    private static IResult? Validar(string? motivo, string? observacion)
    {
        var m = motivo?.Trim();
        if (string.IsNullOrEmpty(m) || m.Length > MotivoMax)
            return CatalogosEndpoints.Invalido("motivo", $"El motivo es obligatorio (1 a {MotivoMax} caracteres).");
        if (observacion?.Trim().Length > ObservacionMax)
            return CatalogosEndpoints.Invalido("observacion", $"La observaci\u00f3n admite a lo sumo {ObservacionMax} caracteres.");
        return null;
    }

    private static IResult Mapear(ResultadoAusencia r) => r switch
    {
        ResultadoAusencia.Ok => Results.NoContent(),
        ResultadoAusencia.PlazaInexistente or ResultadoAusencia.AusenciaInexistente => Results.NotFound(),
        ResultadoAusencia.FechaInvalida => CatalogosEndpoints.Invalido("fecha", "La fecha no puede ser anterior al inicio de la ausencia."),
        ResultadoAusencia.SinTitularEnPropiedad => Results.Conflict(new { mensaje = "La plaza no tiene un titular en propiedad vigente en esa fecha." }),
        ResultadoAusencia.YaHayAusenciaAbierta => Results.Conflict(new { mensaje = "La plaza ya tiene una ausencia abierta; reintegre al titular antes de registrar otra." }),
        ResultadoAusencia.AusenciaCerrada => Results.Conflict(new { mensaje = "La ausencia ya fue cerrada con el reintegro y no admite cambios." }),
        ResultadoAusencia.SustitutoVigente => Results.Conflict(new { mensaje = "Hay un sustituto vigente despu\u00e9s de esa fecha; cierre primero el nombramiento del interino." }),
        _ => Results.Conflict(new { mensaje = "La operaci\u00f3n no es v\u00e1lida para el estado actual de la plaza." }),
    };
}
