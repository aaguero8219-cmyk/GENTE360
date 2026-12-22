using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Bandeja de selecciones de Reclutamiento y Seleccion para Talento Humano: lista, detalle, sincronizar e ingreso.</summary>
public static class ReclutamientoEndpoints
{
    public sealed record IngresoPeticion(string? Estado, string? FechaIngreso, string? NumeroEmpleado, string? Observacion);

    /// <summary>Fila de la bandeja: solo la persona seleccionada (nunca los demas postulantes).</summary>
    public sealed record SeleccionDto(string Concurso, string TipoConcurso, string Resultado, string Estado, DateTimeOffset FechaCierre,
        string? Motivo, string PlazaCodigo, string Cargo, string? Identificacion, string? NombreCandidato, int? Puntaje, long? PersonaId,
        DateTimeOffset Recibido, DateTimeOffset? Procesado);

    public sealed record DocumentoDto(string? Id, string? Tipo, string? Titulo, bool? TieneArchivo);

    /// <summary>Nomina de elegibles sin identidad: solo posicion y puntaje (Ley 8968).</summary>
    public sealed record ElegibleDto(int? Posicion, decimal? Puntaje);

    public sealed record DetalleDto(SeleccionDto Seleccion, string? Correo, string? Telefono, IReadOnlyList<DocumentoDto> Documentos,
        IReadOnlyList<ElegibleDto> NominaElegibles);

    private static readonly Dictionary<string, EstadoLocalSeleccion> Estados = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nombrado"] = EstadoLocalSeleccion.Nombrado,
        ["renuncio"] = EstadoLocalSeleccion.Renuncio,
        ["no_se_presento"] = EstadoLocalSeleccion.NoSePresento,
    };

    public static void MapReclutamiento(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/reclutamiento/selecciones").RequireAuthorization()
            .RequierePermiso(ReclutamientoIntegracionEndpoints.Recurso, "gestionar");

        g.MapGet("/", async (string? estado, ContextoInstitucionPeticion ctx, ISeleccionReclutamientoRepositorio repo, CancellationToken ct) =>
        {
            EstadoLocalSeleccion? filtro = null;
            if (!string.IsNullOrWhiteSpace(estado))
            {
                if (!Enum.TryParse<EstadoLocalSeleccion>(estado.Replace("_", ""), true, out var e))
                    return Results.BadRequest(new { error = "Estado inv\u00e1lido." });
                filtro = e;
            }
            var lista = await repo.ListarAsync(ctx.InstitucionId!.Value, filtro, ct);
            return Results.Ok(lista.Select(Mapear));
        });

        g.MapGet("/{concurso}", async (string concurso, ContextoInstitucionPeticion ctx, ISeleccionReclutamientoRepositorio repo, CancellationToken ct) =>
        {
            var s = await repo.ObtenerAsync(ctx.InstitucionId!.Value, concurso, ct);
            if (s is null) return Results.NotFound(new { error = "Selecci\u00f3n no encontrada." });
            return Results.Ok(Detalle(s));
        });

        g.MapPost("/{concurso}/sincronizar", async (string concurso, ContextoInstitucionPeticion ctx, ISeleccionReclutamientoRepositorio repo,
            IProcesadorSeleccion procesador, IServiceProvider sp, CancellationToken ct) =>
        {
            var cliente = sp.GetService<IClienteReclutamiento>();
            if (cliente is null) return Deshabilitado();
            try
            {
                var (dto, json) = await cliente.SeleccionadoAsync(concurso, ct);
                await procesador.ProcesarAsync(concurso, ctx.InstitucionId!.Value, dto, json, ct);
            }
            catch (ErrorReclutamientoException ex) { return ErrorRs(ex); }
            catch (HttpRequestException ex) { return Caido(ex); }
            var s = await repo.ObtenerAsync(ctx.InstitucionId!.Value, concurso, ct);
            return s is null ? Results.NotFound(new { error = "Selecci\u00f3n no encontrada." }) : Results.Ok(Detalle(s));
        });

        g.MapPost("/{concurso}/ingreso", async (string concurso, IngresoPeticion? p, ContextoInstitucionPeticion ctx,
            ISeleccionReclutamientoRepositorio repo, IServiceProvider sp, TimeProvider tiempo, CancellationToken ct) =>
        {
            if (p?.Estado is null || !Estados.TryGetValue(p.Estado.Trim(), out var nuevo))
                return Results.BadRequest(new { error = "El estado debe ser nombrado, renuncio o no_se_presento." });
            string? fecha = null;
            if (nuevo == EstadoLocalSeleccion.Nombrado)
            {
                if (!DateOnly.TryParseExact(p.FechaIngreso, "yyyy-MM-dd", out var f))
                    return Results.BadRequest(new { error = "La fecha de ingreso es obligatoria (yyyy-MM-dd) para un nombramiento." });
                fecha = f.ToString("yyyy-MM-dd");
            }

            var s = await repo.ObtenerAsync(ctx.InstitucionId!.Value, concurso, ct);
            if (s is null) return Results.NotFound(new { error = "Selecci\u00f3n no encontrada." });
            if (s.Resultado == ResultadoSeleccion.Desierto)
                return Results.Conflict(new { error = "El concurso est\u00e1 desierto: no hay ingreso que confirmar." });
            // Idempotente: ya confirmado con el mismo estado => se devuelve lo existente, sin reenviar a RS.
            if (s.EstadoLocal == nuevo) return Results.Ok(new { yaConfirmado = true, seleccion = Mapear(s) });
            if (s.EstadoLocal != EstadoLocalSeleccion.Pendiente)
                return Results.Conflict(new { error = "El ingreso ya fue confirmado con otro estado." });

            var cliente = sp.GetService<IClienteReclutamiento>();
            if (cliente is null) return Deshabilitado();
            try
            {
                // Primero RS (idempotente, reenviable); el estado local solo cambia si RS acepto.
                await cliente.ConfirmarIngresoAsync(concurso,
                    new IngresoRs(p.Estado.Trim().ToLowerInvariant(), fecha, p.NumeroEmpleado, p.Observacion), ct);
            }
            catch (ErrorReclutamientoException ex) { return ErrorRs(ex); }
            catch (HttpRequestException ex) { return Caido(ex); }

            s.EstadoLocal = nuevo;
            s.Procesado = tiempo.GetUtcNow();
            await repo.ActualizarAsync(s, ct);
            return Results.Ok(new { yaConfirmado = false, seleccion = Mapear(s) });
        });
    }

    private static IResult Deshabilitado() =>
        Results.Json(new { error = "La integraci\u00f3n con Reclutamiento no est\u00e1 habilitada." }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult ErrorRs(ErrorReclutamientoException ex) =>
        Results.Json(new { error = ex.Mensaje, estadoRs = ex.Estado },
            statusCode: ex.Estado == StatusCodes.Status409Conflict ? StatusCodes.Status409Conflict : StatusCodes.Status502BadGateway);

    private static IResult Caido(HttpRequestException ex) =>
        Results.Json(new { error = "No se pudo contactar a Reclutamiento: " + ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static SeleccionDto Mapear(SeleccionReclutamiento s) =>
        new(s.Concurso, s.TipoConcurso, s.Resultado.ToString(), s.EstadoLocal.ToString(), s.FechaCierre, s.Motivo, s.PlazaCodigo, s.Cargo,
            s.Identificacion, s.NombreCandidato, s.Puntaje, s.PersonaId, s.Recibido, s.Procesado);

    /// <summary>Del payload se extrae SOLO lo de la persona seleccionada y la nomina sin nombres.</summary>
    private static DetalleDto Detalle(SeleccionReclutamiento s)
    {
        string? correo = null, tel = null;
        var docs = new List<DocumentoDto>();
        var eleg = new List<ElegibleDto>();
        try
        {
            using var d = JsonDocument.Parse(s.Payload);
            var raiz = d.RootElement;
            if (raiz.TryGetProperty("persona", out var per) && per.ValueKind == JsonValueKind.Object)
            {
                correo = Texto(per, "correo");
                tel = Texto(per, "telefono");
                if (per.TryGetProperty("documentos", out var ds) && ds.ValueKind == JsonValueKind.Array)
                    foreach (var x in ds.EnumerateArray())
                        docs.Add(new DocumentoDto(Texto(x, "id"), Texto(x, "tipo"), Texto(x, "titulo"),
                            x.TryGetProperty("tieneArchivo", out var t) && t.ValueKind is JsonValueKind.True or JsonValueKind.False ? t.GetBoolean() : null));
            }
            if (raiz.TryGetProperty("nominaElegibles", out var ne) && ne.ValueKind == JsonValueKind.Array)
                foreach (var x in ne.EnumerateArray())
                    eleg.Add(new ElegibleDto(
                        x.TryGetProperty("posicion", out var po) && po.ValueKind == JsonValueKind.Number ? po.GetInt32() : null,
                        x.TryGetProperty("puntaje", out var pu) && pu.ValueKind == JsonValueKind.Number ? pu.GetDecimal() : null));
        }
        catch (JsonException) { }
        return new DetalleDto(Mapear(s), correo, tel, docs, eleg);
    }

    private static string? Texto(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
