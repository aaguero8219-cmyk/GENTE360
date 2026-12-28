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
        DateOnly? FechaCorteLey9635, int? MesesValidezSalarioReferencia, bool? ConservarReciboEnDevolucion = null, int? PlazoDevolucionDias = null);

    public sealed record ParametrosDto(string ModoActivacion, string? Regimen, long? TipoAprobacionId, int[] DiasAviso,
        DateOnly FechaCorteLey9635, int MesesValidezSalarioReferencia, bool ConservarReciboEnDevolucion, int PlazoDevolucionDias);

    /// <param name="Niveles">Cantidad de niveles; 0 = el tipo no tiene pasos y la solicitud se resuelve sin cadena.</param>
    /// <param name="UltimoPuedeResolver">Alguna persona del ultimo nivel tiene cuenta con carrera.resolver; si no, ninguna solicitud se podria aprobar.</param>
    public sealed record CadenaDto(long Id, string Nombre, int Niveles, bool UltimoPuedeResolver);

    private static ParametrosDto A(ParametrosCarrera p) => new(p.ModoActivacion.ToString(), p.Regimen?.ToString(), p.TipoAprobacionId,
        p.DiasAviso, p.FechaCorteLey9635, p.MesesValidezSalarioReferencia, p.ConservarReciboEnDevolucion, p.PlazoDevolucionDias);

    /// <summary>Texto de bitacora: lo que cambia el comportamiento del tramite, para poder comparar antes y despues.</summary>
    private static string Resumen(ParametrosCarrera p) =>
        $"{p.ModoActivacion}/{p.Regimen};cadena={p.TipoAprobacionId};plazoDevolucion={p.PlazoDevolucionDias};conservarRecibo={p.ConservarReciboEnDevolucion}";

    public static void MapCarreraConfiguracion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/parametros").RequireAuthorization().RequierePermisoEscritura(Recurso, "configurar");

        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(A(await db.ParametrosCarrera.AsNoTracking().FirstOrDefaultAsync(ct) ?? new ParametrosCarrera())));

        app.MapGroup("/carrera/parametros/cadenas").RequireAuthorization().RequierePermiso(Recurso, "configurar").MapGet("/", async (ContextoInstitucionPeticion ctx, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var tipos = await db.TiposAprobacion.AsNoTracking().Where(t => t.InstitucionId == inst && t.Activo).OrderBy(t => t.Nombre).Select(t => new { t.Id, t.Nombre }).ToListAsync(ct);
            var pasos = await db.PasosAprobacionTipo.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => new { p.TipoAprobacionId, p.Orden, p.AprobadorPersonaId }).ToListAsync(ct);
            var resuelven = (await db.Usuarios.AsNoTracking().Where(u => u.InstitucionId == inst && u.PersonaId != null
                    && u.Roles.Any(ur => ur.Rol.Activo && ur.Rol.Permisos.Any(rp => rp.Permiso.Recurso == Recurso && rp.Permiso.Accion == "resolver")))
                .Select(u => u.PersonaId!.Value).ToListAsync(ct)).ToHashSet();
            return Results.Ok(tipos.Select(t =>
            {
                var suyos = pasos.Where(p => p.TipoAprobacionId == t.Id).ToList();
                var ultimo = suyos.Count == 0 ? 0 : suyos.Max(p => p.Orden);
                return new CadenaDto(t.Id, t.Nombre, suyos.Select(p => p.Orden).Distinct().Count(), suyos.Any(p => p.Orden == ultimo && resuelven.Contains(p.AprobadorPersonaId)));
            }));
        });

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

            if (a.PlazoDevolucionDias is < 1 or > ParametrosCarrera.PlazoDevolucionMaximo)
                return CatalogosEndpoints.Invalido("plazoDevolucionDias", $"El plazo de devoluci\u00f3n debe estar entre 1 y {ParametrosCarrera.PlazoDevolucionMaximo} d\u00edas.");

            // Reutiliza los tipos de aprobacion de Acciones de Personal: debe existir (RLS + filtro explicito) y estar activo.
            if (a.TipoAprobacionId is { } tipoId && !await db.TiposAprobacion.AsNoTracking().AnyAsync(t => t.Id == tipoId && t.InstitucionId == inst && t.Activo, ct))
                return CatalogosEndpoints.Invalido("tipoAprobacionId", "El tipo de aprobaci\u00f3n no existe o est\u00e1 inactivo.");

            var x = await db.ParametrosCarrera.FirstOrDefaultAsync(ct);
            string? anterior = null;
            if (x is null) db.ParametrosCarrera.Add(x = new ParametrosCarrera { InstitucionId = inst });
            else anterior = Resumen(x);
            x.ModoActivacion = modo;
            x.Regimen = regimen;
            x.TipoAprobacionId = a.TipoAprobacionId;
            if (a.DiasAviso is { } d2) x.DiasAviso = d2.OrderByDescending(v => v).Distinct().ToArray();
            if (a.FechaCorteLey9635 is { } fc) x.FechaCorteLey9635 = fc;
            if (a.MesesValidezSalarioReferencia is { } m) x.MesesValidezSalarioReferencia = m;
            if (a.ConservarReciboEnDevolucion is { } cr) x.ConservarReciboEnDevolucion = cr;
            if (a.PlazoDevolucionDias is { } pd) x.PlazoDevolucionDias = pd;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = "Los par\u00e1metros ya fueron creados por otra petici\u00f3n; reintente." });
            }
            // RH debe poder clasificar un comprobante de pago desde el expediente en cuanto el modulo se activa.
            if (modo != ModoActivacionCarrera.Inactivo) await Gente360.Infraestructura.Expediente.TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst, ct);
            await bitacora.Registrar("carrera_parametros_guardados", "parametros_carrera", x.Id.ToString(), anterior, Resumen(x), ct);
            return Results.Ok(A(x));
        });
    }
}
