using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Parametros y activacion de Carrera Profesional (Inc 27). Lectura: autenticado. Escritura: carrera.configurar.</summary>
public static class CarreraConfiguracionEndpoints
{
    public const string Recurso = "carrera";

    public sealed record ParametrosAlta(string? ModoActivacion, string? Regimen, long? TipoAprobacionId, int[]? DiasAviso,
        DateOnly? FechaCorteLey9635, int? MesesValidezSalarioReferencia, bool? ConservarReciboEnDevolucion = null);

    public sealed record ParametrosDto(string ModoActivacion, string? Regimen, long? TipoAprobacionId, int[] DiasAviso,
        DateOnly FechaCorteLey9635, int MesesValidezSalarioReferencia, bool ConservarReciboEnDevolucion);

    private static ParametrosDto A(ParametrosCarrera p) => new(p.ModoActivacion.ToString(), p.Regimen?.ToString(), p.TipoAprobacionId,
        p.DiasAviso, p.FechaCorteLey9635, p.MesesValidezSalarioReferencia, p.ConservarReciboEnDevolucion);

    public static void MapCarreraConfiguracion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/parametros").RequireAuthorization().RequierePermisoEscritura(Recurso, "configurar");

        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(A(await db.ParametrosCarrera.AsNoTracking().FirstOrDefaultAsync(ct) ?? new ParametrosCarrera())));

        g.MapPut("/", async (ParametrosAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!Enum.TryParse<ModoActivacionCarrera>(a.ModoActivacion, true, out var modo) || !Enum.IsDefined(modo))
                return CatalogosEndpoints.Invalido("modoActivacion", "El modo de activaci\u00f3n debe ser Inactivo, SoloHistorico o Completo.");
            RegimenCarrera? regimen = null;
            if (!string.IsNullOrWhiteSpace(a.Regimen))
            {
                if (!Enum.TryParse<RegimenCarrera>(a.Regimen, true, out var r) || !Enum.IsDefined(r))
                    return CatalogosEndpoints.Invalido("regimen", "El r\u00e9gimen debe ser AutoridadPresupuestaria, ServicioCivil o ReglamentoPropio.");
                regimen = r;
            }
            if (modo == ModoActivacionCarrera.Completo && regimen is null)
                return Results.UnprocessableEntity(new { error = "Para activar el m\u00f3dulo en modo Completo debe definirse el r\u00e9gimen.", campo = "regimen" });
            if (a.DiasAviso is { } dias && (dias.Length == 0 || dias.Any(d => d <= 0)))
                return CatalogosEndpoints.Invalido("diasAviso", "Los d\u00edas de aviso deben ser enteros positivos.");
            if (a.MesesValidezSalarioReferencia is <= 0)
                return CatalogosEndpoints.Invalido("mesesValidezSalarioReferencia", "La validez del salario de referencia debe ser mayor que cero.");

            // Reutiliza los tipos de aprobacion de Acciones de Personal: debe existir (RLS + filtro explicito) y estar activo.
            if (a.TipoAprobacionId is { } tipoId && !await db.TiposAprobacion.AsNoTracking().AnyAsync(t => t.Id == tipoId && t.InstitucionId == inst && t.Activo, ct))
                return CatalogosEndpoints.Invalido("tipoAprobacionId", "El tipo de aprobaci\u00f3n no existe o est\u00e1 inactivo.");

            var x = await db.ParametrosCarrera.FirstOrDefaultAsync(ct);
            string? anterior = null;
            if (x is null) db.ParametrosCarrera.Add(x = new ParametrosCarrera { InstitucionId = inst });
            else anterior = $"{x.ModoActivacion}/{x.Regimen}";
            x.ModoActivacion = modo;
            x.Regimen = regimen;
            x.TipoAprobacionId = a.TipoAprobacionId;
            if (a.DiasAviso is { } d2) x.DiasAviso = d2.OrderByDescending(v => v).Distinct().ToArray();
            if (a.FechaCorteLey9635 is { } fc) x.FechaCorteLey9635 = fc;
            if (a.MesesValidezSalarioReferencia is { } m) x.MesesValidezSalarioReferencia = m;
            if (a.ConservarReciboEnDevolucion is { } cr) x.ConservarReciboEnDevolucion = cr;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = "Los par\u00e1metros ya fueron creados por otra petici\u00f3n; reintente." });
            }
            // RH debe poder clasificar un comprobante de pago desde el expediente en cuanto el modulo se activa.
            if (modo != ModoActivacionCarrera.Inactivo) await Gente360.Infraestructura.Expediente.TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst, ct);
            await bitacora.Registrar("carrera_parametros_guardados", "parametros_carrera", x.Id.ToString(), anterior, $"{x.ModoActivacion}/{x.Regimen}", ct);
            return Results.Ok(A(x));
        });
    }
}
