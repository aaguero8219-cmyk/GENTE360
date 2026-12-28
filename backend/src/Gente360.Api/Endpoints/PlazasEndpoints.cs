using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Plazas presupuestadas de RH. Lectura (lista, detalle, dotacion, CSV) = plazas.ver; escritura (alta y
/// movimientos) = plazas.gestionar. La institucion sale del contexto de la peticion, nunca del cliente; la
/// fecha del movimiento y el corte por defecto salen del reloj de Costa Rica.
/// </summary>
public static class PlazasEndpoints
{
    public const string Recurso = "plazas";

    public sealed record PlazaAltaSolicitud(
        string? Numero, string? Clase, string? Jornada, long? UnidadId, string? Condicion,
        string? CategoriaSalarial, decimal? MontoBase, string? Partida, string? Justificacion, DateOnly? Fecha,
        long? ClaseDePuestoId = null, long? EspecialidadId = null, long? CategoriaSalarialId = null, string? Programa = null,
        string? Subprograma = null, string? Actividad = null, string? Subpartida = null, string? FuenteFinanciamiento = null, long? JornadaId = null);

    public sealed record TrasladoSolicitud(long? UnidadId, string? Justificacion, DateOnly? Fecha);

    public sealed record ReclasificacionSolicitud(string? Clase, string? Jornada, string? Condicion, string? Justificacion, DateOnly? Fecha,
        long? ClaseDePuestoId = null, long? EspecialidadId = null, long? CategoriaSalarialId = null, string? Programa = null,
        string? Subprograma = null, string? Actividad = null, string? Subpartida = null, string? FuenteFinanciamiento = null, long? JornadaId = null);

    public sealed record PresupuestoSolicitud(string? CategoriaSalarial, decimal? MontoBase, string? Partida, string? Justificacion, DateOnly? Fecha,
        long? ClaseDePuestoId = null, long? EspecialidadId = null, long? CategoriaSalarialId = null, string? Programa = null,
        string? Subprograma = null, string? Actividad = null, string? Subpartida = null, string? FuenteFinanciamiento = null);

    public sealed record MovimientoSolicitud(string? Justificacion, DateOnly? Fecha);

    public static void MapPlazas(this IEndpointRouteBuilder app)
    {
        var lectura = app.MapGroup("/plazas").RequireAuthorization().RequierePermiso(Recurso, "ver");
        var escritura = app.MapGroup("/plazas").RequireAuthorization().RequierePermiso(Recurso, "gestionar");

        // ---------------------------------------------------------------- Lectura (plazas.ver)
        lectura.MapGet("", async (string? numero, string? clase, long? unidadId, EstadoPlaza? estado, string? ocupacion,
            int? pagina, int? tamano, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj, CancellationToken ct) =>
        {
            var filtro = new FiltroPlazas(Vacio(numero), Vacio(clase), unidadId, estado, Vacio(ocupacion),
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 25, 1, 200));
            return Results.Ok(await repo.ListarAsync(ctx.InstitucionId!.Value, filtro, reloj.HoyCR(), ct));
        });

        lectura.MapGet("/{id:long}", async (long id, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj, CancellationToken ct) =>
            await repo.DetalleAsync(ctx.InstitucionId!.Value, id, reloj.HoyCR(), ct) is { } d ? Results.Ok(d) : Results.NotFound());

        lectura.MapGet("/dotacion", async (ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj, CancellationToken ct) =>
            Results.Ok(await repo.DotacionAsync(ctx.InstitucionId!.Value, null, reloj.HoyCR(), ct)));

        lectura.MapGet("/dotacion.csv", async (HttpContext http, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj, CancellationToken ct) =>
        {
            var corte = reloj.HoyCR();
            var filas = await repo.DotacionAsync(ctx.InstitucionId!.Value, null, corte, ct);
            http.Response.Headers.Append("Content-Disposition", $"attachment; filename=\"plazas-dotacion-{corte:yyyy-MM-dd}.csv\"");
            var csv = CsvEscribir.Generar(
                ["Unidad", "Plazas", "Ocupadas", "Vacantes", "Congeladas", "Monto autorizado", "Monto ocupado"],
                filas.Select(f => (IReadOnlyList<string>)[f.Unidad, Num(f.Plazas), Num(f.Ocupadas), Num(f.Vacantes), Num(f.Congeladas),
                    f.MontoAutorizado.ToString(CultureInfo.InvariantCulture), f.MontoOcupado.ToString(CultureInfo.InvariantCulture)]));
            return Results.Text(csv, "text/csv; charset=utf-8");
        });

        // ---------------------------------------------------------------- Escritura (plazas.gestionar)
        escritura.MapPost("", async (PlazaAltaSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo, IReloj reloj,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (Vacio(s.Numero) is not { } numero || Vacio(s.Clase) is not { } clase || Vacio(s.Jornada) is not { } jornada)
                return Results.BadRequest(new { error = "N\u00famero, clase y jornada son obligatorios." });
            if (!TryCondicion(s.Condicion, out var condicion))
                return Results.BadRequest(new { error = "La condici\u00f3n no es v\u00e1lida." });
            if (Vacio(s.Justificacion) is not { } just)
                return Results.BadRequest(new { error = "La justificaci\u00f3n es obligatoria." });
            if (s.MontoBase is < 0)
                return Results.BadRequest(new { error = "El monto base no puede ser negativo." });

            var datos = new PlazaAltaDatos(numero, clase, jornada, s.UnidadId, condicion, Vacio(s.CategoriaSalarial), s.MontoBase,
                Vacio(s.Partida), just, s.Fecha ?? reloj.HoyCR(),
                Clasif(s.ClaseDePuestoId, s.EspecialidadId, s.CategoriaSalarialId, s.Programa, s.Subprograma, s.Actividad, s.Subpartida, s.FuenteFinanciamiento), s.JornadaId);
            var (res, plaza) = await repo.CrearAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, datos, ct);
            return res == ResultadoPlaza.Ok
                ? Results.Created($"/plazas/{plaza!.Id}", plaza)
                : Mapear(res);
        });

        escritura.MapPost("/{id:long}/trasladar", (long id, TrasladoSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
            Mover(s.Justificacion, j => repo.TrasladarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, s.UnidadId, j, s.Fecha ?? reloj.HoyCR(), ct)));

        escritura.MapPost("/{id:long}/reclasificar", (long id, ReclasificacionSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (Vacio(s.Clase) is not { } clase || Vacio(s.Jornada) is not { } jornada)
                return Task.FromResult(Results.BadRequest(new { error = "Clase y jornada son obligatorias." }));
            if (!TryCondicion(s.Condicion, out var condicion))
                return Task.FromResult(Results.BadRequest(new { error = "La condici\u00f3n no es v\u00e1lida." }));
            return Mover(s.Justificacion, j => repo.ReclasificarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, clase, jornada, condicion, j, s.Fecha ?? reloj.HoyCR(),
                Clasif(s.ClaseDePuestoId, s.EspecialidadId, s.CategoriaSalarialId, s.Programa, s.Subprograma, s.Actividad, s.Subpartida, s.FuenteFinanciamiento), ct, s.JornadaId));
        });

        escritura.MapPost("/{id:long}/presupuesto", (long id, PresupuestoSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (s.MontoBase is < 0)
                return Task.FromResult(Results.BadRequest(new { error = "El monto base no puede ser negativo." }));
            return Mover(s.Justificacion, j => repo.CambiarPresupuestoAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id,
                Vacio(s.CategoriaSalarial), s.MontoBase, Vacio(s.Partida), j, s.Fecha ?? reloj.HoyCR(),
                Clasif(s.ClaseDePuestoId, s.EspecialidadId, s.CategoriaSalarialId, s.Programa, s.Subprograma, s.Actividad, s.Subpartida, s.FuenteFinanciamiento), ct));
        });

        escritura.MapPost("/{id:long}/congelar", (long id, MovimientoSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
            Mover(s.Justificacion, j => repo.CongelarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, j, s.Fecha ?? reloj.HoyCR(), ct)));

        escritura.MapPost("/{id:long}/reactivar", (long id, MovimientoSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
            Mover(s.Justificacion, j => repo.ReactivarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, j, s.Fecha ?? reloj.HoyCR(), ct)));

        escritura.MapPost("/{id:long}/eliminar", (long id, MovimientoSolicitud s, ContextoInstitucionPeticion ctx, IPlazaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
            Mover(s.Justificacion, j => repo.EliminarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, j, s.Fecha ?? reloj.HoyCR(), ct)));
    }

    /// <summary>Exige justificacion (400) y mapea el resultado del movimiento.</summary>
    private static async Task<IResult> Mover(string? justificacion, Func<string, Task<ResultadoPlaza>> accion)
    {
        if (Vacio(justificacion) is not { } j)
            return Results.BadRequest(new { error = "La justificaci\u00f3n es obligatoria." });
        return Mapear(await accion(j));
    }

    private static IResult Mapear(ResultadoPlaza r) => r switch
    {
        ResultadoPlaza.Ok => Results.Ok(),
        ResultadoPlaza.NoEncontrada => Results.NotFound(),
        ResultadoPlaza.UnidadInvalida => Results.BadRequest(new { error = "La unidad indicada no existe." }),
        ResultadoPlaza.JornadaInvalida => Results.BadRequest(new { error = "La jornada no existe en el cat\u00e1logo de esta instituci\u00f3n o est\u00e1 inactiva." }),
        ResultadoPlaza.ClasificacionInvalida => Results.BadRequest(new { error = "La clase, especialidad o categor\u00eda salarial indicada no existe en la instituci\u00f3n." }),
        ResultadoPlaza.NumeroDuplicado => Results.Conflict(new { error = "Ya existe una plaza con ese n\u00famero." }),
        ResultadoPlaza.PlazaEliminada => Results.Conflict(new { error = "La plaza est\u00e1 eliminada y no admite movimientos." }),
        ResultadoPlaza.RequiereVacante => Results.Conflict(new { error = "La plaza est\u00e1 ocupada: el movimiento requiere que est\u00e9 vacante." }),
        _ => Results.Conflict(new { error = "El movimiento no es v\u00e1lido para el estado actual de la plaza." }),
    };

    private static bool TryCondicion(string? texto, out Condicion condicion)
    {
        condicion = default;
        return Enum.TryParse(texto, true, out condicion) && Enum.IsDefined(condicion);
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Null si no viene ningun dato de clasificacion (el movimiento no la toca); si no, el bloque completo.</summary>
    private static ClasificacionPlaza? Clasif(long? clase, long? esp, long? cat, string? prog, string? subprog, string? act, string? subp, string? fuente)
    {
        if (clase is null && esp is null && cat is null && Vacio(prog) is null && Vacio(subprog) is null && Vacio(act) is null && Vacio(subp) is null && Vacio(fuente) is null)
            return null;
        return new ClasificacionPlaza(clase, esp, cat, Vacio(prog), Vacio(subprog), Vacio(act), Vacio(subp), Vacio(fuente));
    }

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
}
