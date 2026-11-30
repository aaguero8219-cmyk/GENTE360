using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de vacaciones: programas (tramos de antiguedad), feriados, aprobadores por unidad y asignacion
/// de programa a persona. Lectura: cualquier autenticado; escritura: permiso vacaciones.configurar.
/// </summary>
public static class VacacionesConfigEndpoints
{
    public const string Recurso = "vacaciones";
    public const string Accion = "configurar";

    public sealed record TramoDto(int DesdeMeses, decimal DiasHabilesPorAnio);
    public sealed record ProgramaAlta(string? Nombre, bool? Activo, TramoDto[]? Tramos);
    public sealed record ProgramaDto(long Id, string Nombre, bool Activo, TramoDto[] Tramos);
    public sealed record FeriadoAlta(DateOnly? Fecha, string? Nombre, bool? Activo);
    public sealed record FeriadoDto(long Id, DateOnly Fecha, string Nombre, bool Activo);
    public sealed record AprobadorAlta(long PersonaId);
    public sealed record AprobadorDto(long Id, long UnidadId, long PersonaId, string PersonaNombre);
    public sealed record AsignarProgramaAlta(long? ProgramaId);

    public static void MapVacacionesConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/vacaciones/config").RequireAuthorization().RequierePermisoEscritura(Recurso, Accion);
        MapProgramas(g.MapGroup("/programas"));
        MapFeriados(g.MapGroup("/feriados"));
        MapAprobadores(g);
        MapAsignacion(g);
    }

    private static void MapProgramas(RouteGroupBuilder g)
    {
        g.MapGet("/", async (ContextoInstitucionPeticion ctx, IProgramaVacacionesRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, ContextoInstitucionPeticion ctx, IProgramaVacacionesRepositorio repo, CancellationToken ct) =>
            await repo.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is { } p ? Results.Ok(Dto(p)) : Results.NotFound());

        g.MapPost("/", async (ProgramaAlta a, ContextoInstitucionPeticion ctx, IProgramaVacacionesRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (ValidarPrograma(a) is { } err) return err;
            var p = new ProgramaVacaciones { InstitucionId = ctx.InstitucionId!.Value, Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? true, Tramos = Tramos(a) };
            return await Guardar(async () =>
            {
                await repo.CrearAsync(p, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/vacaciones/config/programas/{p.Id}", Dto(p));
            });
        });

        g.MapPut("/{id:long}", async (long id, ProgramaAlta a, ContextoInstitucionPeticion ctx, IProgramaVacacionesRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (ValidarPrograma(a) is { } err) return err;
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            var p = new ProgramaVacaciones { Id = id, InstitucionId = inst, Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? actual.Activo, Tramos = Tramos(a) };
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(p, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(Dto(p));
            });
        });

        // Baja logica: los programas se referencian desde personas.
        g.MapDelete("/{id:long}", async (long id, ContextoInstitucionPeticion ctx, IProgramaVacacionesRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            await repo.DesactivarAsync(inst, id, usuario.UsuarioId ?? 0, ct);
            return Results.NoContent();
        });
    }

    private static void MapFeriados(RouteGroupBuilder g)
    {
        g.MapGet("/", async (int? anio, ContextoInstitucionPeticion ctx, IFeriadoRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, anio, ct)).Select(Dto)));

        g.MapPost("/", async (FeriadoAlta a, ContextoInstitucionPeticion ctx, IFeriadoRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (ValidarFeriado(a) is { } err) return err;
            var f = new Feriado { InstitucionId = ctx.InstitucionId!.Value, Fecha = a.Fecha!.Value, Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? true };
            return await Guardar(async () =>
            {
                await repo.CrearAsync(f, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/vacaciones/config/feriados/{f.Id}", Dto(f));
            });
        });

        g.MapPut("/{id:long}", async (long id, FeriadoAlta a, ContextoInstitucionPeticion ctx, IFeriadoRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (ValidarFeriado(a) is { } err) return err;
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            var f = new Feriado { Id = id, InstitucionId = inst, Fecha = a.Fecha!.Value, Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? actual.Activo };
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(f, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(Dto(f));
            });
        });

        g.MapDelete("/{id:long}", async (long id, ContextoInstitucionPeticion ctx, IFeriadoRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            await repo.DesactivarAsync(inst, id, usuario.UsuarioId ?? 0, ct);
            return Results.NoContent();
        });
    }

    private static string NombreCompleto(string nombre, string apellido1, string? apellido2) =>
        string.Join(' ', new[] { nombre, apellido1, apellido2 }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private static void MapAprobadores(RouteGroupBuilder g)
    {
        g.MapGet("/unidades/{unidadId:long}/aprobadores", async (long unidadId, ContextoInstitucionPeticion ctx,
            IAprobadorVacacionesRepositorio repo, Gente360DbContext db, CancellationToken ct) =>
        {
            var lista = await repo.ListarPorUnidadAsync(ctx.InstitucionId!.Value, unidadId, ct);
            var ids = lista.Select(a => a.PersonaId).ToList();
            var nombres = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == ctx.InstitucionId!.Value && ids.Contains(p.Id))
                .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido }).ToListAsync(ct);
            return Results.Ok(lista.Select(a => Dto(a, nombres.FirstOrDefault(n => n.Id == a.PersonaId) is { } n
                ? NombreCompleto(n.Nombre, n.PrimerApellido, n.SegundoApellido) : "")));
        });

        g.MapPost("/unidades/{unidadId:long}/aprobadores", async (long unidadId, AprobadorAlta a, ContextoInstitucionPeticion ctx,
            IAprobadorVacacionesRepositorio repo, Gente360DbContext db, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var persona = await db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == a.PersonaId && p.InstitucionId == ctx.InstitucionId!.Value, ct);
            if (persona is null) return Invalido("personaId", "La persona no existe en esta instituci\u00f3n.");
            var x = new AprobadorVacaciones { InstitucionId = ctx.InstitucionId!.Value, UnidadId = unidadId, PersonaId = a.PersonaId };
            return await Guardar(async () =>
            {
                await repo.AgregarAsync(x, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/vacaciones/config/unidades/{unidadId}/aprobadores",
                    Dto(x, NombreCompleto(persona.Nombre, persona.PrimerApellido, persona.SegundoApellido)));
            });
        });

        g.MapDelete("/aprobadores/{id:long}", async (long id, ContextoInstitucionPeticion ctx,
            IAprobadorVacacionesRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            try
            {
                await repo.EliminarAsync(ctx.InstitucionId!.Value, id, usuario.UsuarioId ?? 0, ct);
                return Results.NoContent();
            }
            catch (InvalidOperationException)
            {
                return Results.NotFound();
            }
        });
    }

    private static void MapAsignacion(RouteGroupBuilder g)
    {
        g.MapGet("/personas/{id:long}/programa", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.Personas.AsNoTracking().Where(p => p.Id == id).Select(p => new { p.ProgramaVacacionesId }).FirstOrDefaultAsync(ct) is { } p
                ? Results.Ok(new { programaId = p.ProgramaVacacionesId }) : Results.NotFound());

        g.MapPut("/personas/{id:long}/programa", async (long id, AsignarProgramaAlta a, ContextoInstitucionPeticion ctx,
            Gente360DbContext db, IProgramaVacacionesRepositorio programas, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var persona = await db.Personas.FirstOrDefaultAsync(p => p.Id == id && p.InstitucionId == inst, ct);
            if (persona is null) return Results.NotFound();
            if (a.ProgramaId is { } pid && await programas.ObtenerAsync(inst, pid, ct) is null)
                return Invalido("programaId", "El programa no existe en esta instituci\u00f3n.");
            var anterior = persona.ProgramaVacacionesId;
            persona.ProgramaVacacionesId = a.ProgramaId;
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst, UsuarioId = usuario.UsuarioId ?? 0, Accion = "persona_programa_vacaciones",
                Entidad = "persona", EntidadId = id.ToString(CultureInfo.InvariantCulture),
                ValorAnterior = anterior?.ToString(CultureInfo.InvariantCulture),
                ValorNuevo = a.ProgramaId?.ToString(CultureInfo.InvariantCulture),
                Fecha = DateTimeOffset.UtcNow,
            });
            return await Guardar(async () =>
            {
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { programaId = persona.ProgramaVacacionesId });
            });
        });
    }

    private static List<TramoVacaciones> Tramos(ProgramaAlta a) =>
        a.Tramos!.Select(t => new TramoVacaciones { DesdeMeses = t.DesdeMeses, DiasHabilesPorAnio = t.DiasHabilesPorAnio }).ToList();

    private static ProgramaDto Dto(ProgramaVacaciones p) =>
        new(p.Id, p.Nombre, p.Activo, p.Tramos.OrderBy(t => t.DesdeMeses).Select(t => new TramoDto(t.DesdeMeses, t.DiasHabilesPorAnio)).ToArray());
    private static FeriadoDto Dto(Feriado f) => new(f.Id, f.Fecha, f.Nombre, f.Activo);
    private static AprobadorDto Dto(AprobadorVacaciones a, string nombre) => new(a.Id, a.UnidadId, a.PersonaId, nombre);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static IResult? ValidarPrograma(ProgramaAlta a)
    {
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        if (a.Tramos is null || a.Tramos.Length == 0)
            return Invalido("tramos", "Debe indicar al menos un tramo.");
        if (a.Tramos.Any(t => t.DesdeMeses < 0))
            return Invalido("tramos", "Los meses de antig\u00fcedad no pueden ser negativos.");
        if (a.Tramos.Any(t => t.DiasHabilesPorAnio < 0))
            return Invalido("tramos", "Los d\u00edas h\u00e1biles por a\u00f1o no pueden ser negativos.");
        if (a.Tramos.Select(t => t.DesdeMeses).Distinct().Count() != a.Tramos.Length)
            return Invalido("tramos", "No puede repetir los meses de antig\u00fcedad entre tramos.");
        return null;
    }

    private static IResult? ValidarFeriado(FeriadoAlta a)
    {
        if (a.Fecha is null) return Invalido("fecha", "La fecha es obligatoria.");
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        return null;
    }

    private static async Task<IResult> Guardar(Func<Task<IResult>> ok)
    {
        try
        {
            return await ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un registro con esos datos." });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Invalido("referencia", "Alguna de las referencias indicadas no es v\u00e1lida para esta instituci\u00f3n.");
        }
    }
}
