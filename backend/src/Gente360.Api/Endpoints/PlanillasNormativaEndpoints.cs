using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Parametros nacionales de planilla (tasas CCSS, tramos de renta, montos de ley), administrados SOLO por la plataforma
/// (<see cref="InstitucionesEndpoints.PoliticaAdminPlataforma"/>: rol admin_plataforma y sesion SIN institucion; la RLS
/// de planilla.parametro_nacional solo deja escribir a esa sesion). Doble aprobacion: quien propone no aprueba ni
/// rechaza (tambien lo impide un CHECK). Un aprobado no se edita: se cierra su vigencia al aprobar el siguiente.
/// La bitacora va DESPUES del commit y lleva ids y codigos, nunca montos ni tasas.
/// </summary>
public static partial class PlanillasNormativaEndpoints
{
    /// <summary>Propuesta (alta o una entrada de la importacion). Valor con cifras como texto (ver ValorParametro).</summary>
    public sealed record PropuestaParametro(
        string? Codigo, string? Tipo, JsonElement Valor, DateOnly? VigenteDesde, DateOnly? VigenteHasta, string? Norma);

    public sealed record ParametroDto(
        long Id, string Codigo, string Tipo, JsonElement Valor, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Norma,
        string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, long? ResueltoPor, DateTimeOffset? ResueltoEn);

    public sealed record ResultadoImportacion(int Creados, int Omitidos);

    private const string Entidad = "parametro_nacional";

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,59}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoCodigo();

    public static void MapPlanillasNormativa(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/plataforma/planillas/parametros")
            .RequireAuthorization(InstitucionesEndpoints.PoliticaAdminPlataforma);

        g.MapGet("/", async (string? codigo, PlanillasDbContext db, CancellationToken ct) =>
        {
            var q = db.ParametrosNacionales.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(codigo)) q = q.Where(x => x.Codigo == codigo.Trim());
            var lista = await q.OrderBy(x => x.Codigo).ThenBy(x => x.VigenteDesde).ThenBy(x => x.Id).ToListAsync(ct);
            return Results.Ok(lista.Select(Mapear));
        });

        g.MapPost("/", ProponerAsync);
        g.MapPost("/importar", ImportarAsync);
        g.MapPost("/{id:long}/aprobar", AprobarAsync);
        g.MapPost("/{id:long}/rechazar", RechazarAsync);
    }

    private static async Task<IResult> ProponerAsync(PropuestaParametro cuerpo, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var errores = new Dictionary<string, string[]>();
        var p = Validar(cuerpo, "", errores);
        if (p is null) return Results.ValidationProblem(errores);

        p.PropuestoPor = actor;
        p.PropuestoEn = reloj.GetUtcNow();
        db.ParametrosNacionales.Add(p);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { mensaje = "Ya existe una propuesta pendiente o aprobada de ese c\u00f3digo con la misma fecha de inicio." });
        }

        await bitacora.Registrar("parametro_nacional_propuesto", Entidad, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo }), ct);
        return Results.Created($"/plataforma/planillas/parametros/{p.Id}", Mapear(p));
    }

    /// <summary>
    /// Importa una lista de propuestas: valida TODO antes de guardar (un error = 400 sin guardar nada, con la posicion
    /// de la entrada) y omite las que ya existen vivas (mismo codigo y fecha de inicio, no rechazadas): reimportar el
    /// mismo archivo no duplica. Nada queda aprobado.
    /// </summary>
    private static async Task<IResult> ImportarAsync(List<PropuestaParametro>? cuerpo, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (cuerpo is null || cuerpo.Count == 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["parametros"] = ["La lista de par\u00e1metros est\u00e1 vac\u00eda."] });

        var errores = new Dictionary<string, string[]>();
        var nuevos = new List<ParametroNacional>();
        var vistos = new HashSet<(string, DateOnly)>();
        for (var i = 0; i < cuerpo.Count; i++)
        {
            var prefijo = $"[{i}].";
            var p = cuerpo[i] is null ? null : Validar(cuerpo[i], prefijo, errores);
            if (cuerpo[i] is null) errores[$"[{i}]"] = ["Entrada vac\u00eda."];
            if (p is null) continue;
            if (!vistos.Add((p.Codigo, p.VigenteDesde)))
                errores[$"[{i}]"] = ["C\u00f3digo y fecha de inicio repetidos dentro del archivo."];
            nuevos.Add(p);
        }
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var codigos = nuevos.Select(n => n.Codigo).Distinct().ToList();
        var existentes = (await db.ParametrosNacionales.AsNoTracking()
                .Where(x => codigos.Contains(x.Codigo) && x.Estado != EstadoPropuesta.Rechazado)
                .Select(x => new { x.Codigo, x.VigenteDesde }).ToListAsync(ct))
            .Select(x => (x.Codigo, x.VigenteDesde)).ToHashSet();
        var ahora = reloj.GetUtcNow();
        var aCrear = nuevos.Where(n => !existentes.Contains((n.Codigo, n.VigenteDesde))).ToList();
        foreach (var n in aCrear)
        {
            n.PropuestoPor = actor;
            n.PropuestoEn = ahora;
        }
        db.ParametrosNacionales.AddRange(aCrear);
        try
        {
            await db.SaveChangesAsync(ct); // un solo SaveChanges: todo o nada
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { mensaje = "Otra importaci\u00f3n registr\u00f3 los mismos par\u00e1metros; vuelva a intentarlo." });
        }

        var resultado = new ResultadoImportacion(aCrear.Count, nuevos.Count - aCrear.Count);
        await bitacora.Registrar("parametros_nacionales_importados", Entidad, null,
            JsonSerializer.Serialize(new { resultado.Creados, resultado.Omitidos, ids = aCrear.Select(n => n.Id), codigos }), ct);
        return Results.Ok(resultado);
    }

    /// <summary>
    /// Aprueba una propuesta. En UNA transaccion: vuelve a leer la fila BLOQUEADA (FOR UPDATE) exigiendo que siga
    /// Propuesto (si otra peticion la resolvio entre tanto: 409, sin sobrescribirla), revalida su valor guardado (422 si
    /// no es valido), cierra la vigencia abierta anterior del mismo codigo (vigente_hasta = nueva.vigente_desde) y guarda;
    /// DESPUES aprueba la nueva (en el orden inverso la exclusion la rechazaria). Un traslape (23P01) o una regla
    /// CHECK/trigger (23514) responde 409 y no cambia nada.
    /// </summary>
    private static async Task<IResult> AprobarAsync(long id, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        // Prechequeo sin seguimiento (404/409/403); la decision real se toma sobre la fila bloqueada.
        var invalida = Resoluble(await db.ParametrosNacionales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct), actor);
        if (invalida is not null) return invalida;

        ParametroNacional p;
        long? cerrado = null;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, ct);
            if (bloqueada is null) return YaResuelta();
            p = bloqueada;
            if (p.PropuestoPor == actor) return Resoluble(p, actor)!;
            try
            {
                ValorParametro.Leer(p.Tipo, p.ValorJson);
            }
            catch (FormatException)
            {
                return Results.UnprocessableEntity(new { mensaje = "El valor guardado de la propuesta no es v\u00e1lido; rech\u00e1cela y proponga uno nuevo." });
            }

            var abierta = await db.ParametrosNacionales
                .Where(x => x.Codigo == p.Codigo && x.Estado == EstadoPropuesta.Aprobado && x.VigenteHasta == null
                    && x.VigenteDesde < p.VigenteDesde)
                .FirstOrDefaultAsync(ct);
            if (abierta is not null)
            {
                abierta.VigenteHasta = p.VigenteDesde;
                await db.SaveChangesAsync(ct);
                cerrado = abierta.Id;
            }

            p.Estado = EstadoPropuesta.Aprobado;
            p.ResueltoPor = actor;
            p.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           { SqlState: PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new
            {
                mensaje = "La vigencia se traslapa con otra aprobada del mismo c\u00f3digo o incumple una regla; no se aprob\u00f3 nada.",
            });
        }

        // Despues del commit (la transaccion ya libero la conexion): ids y codigo, nunca el valor.
        await bitacora.Registrar("parametro_nacional_aprobado", Entidad, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo, vigenciaCerrada = cerrado }), ct);
        return Results.Ok(Mapear(p));
    }

    /// <summary>Rechaza con la misma guarda que aprobar (fila bloqueada y aun Propuesto): no se sobrescriben entre si.</summary>
    private static async Task<IResult> RechazarAsync(long id, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var invalida = Resoluble(await db.ParametrosNacionales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct), actor);
        if (invalida is not null) return invalida;

        ParametroNacional p;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, ct);
            if (bloqueada is null) return YaResuelta();
            p = bloqueada;
            if (p.PropuestoPor == actor) return Resoluble(p, actor)!;
            p.Estado = EstadoPropuesta.Rechazado;
            p.ResueltoPor = actor;
            p.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new { mensaje = "La propuesta ya no puede rechazarse." });
        }

        await bitacora.Registrar("parametro_nacional_rechazado", Entidad, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo }), ct);
        return Results.Ok(Mapear(p));
    }

    /// <summary>
    /// Dentro de la transaccion del llamador: la fila bloqueada FOR UPDATE solo si sigue Propuesto (con seguimiento).
    /// Si otra transaccion la resolvio, Postgres reevalua el WHERE tras la espera y no la devuelve.
    /// </summary>
    private static async Task<ParametroNacional?> BloquearPropuestaAsync(PlanillasDbContext db, long id, CancellationToken ct) =>
        (await db.ParametrosNacionales
            .FromSql($"SELECT * FROM planilla.parametro_nacional WHERE id = {id} AND estado = 'Propuesto' FOR UPDATE")
            .AsTracking().ToListAsync(ct)).SingleOrDefault();

    private static IResult YaResuelta() => Results.Conflict(new { mensaje = "La propuesta ya fue resuelta." });

    /// <summary>404 si no existe, 409 si ya no esta pendiente, 403 si quien resuelve es quien propuso.</summary>
    private static IResult? Resoluble(ParametroNacional? p, long actor)
    {
        if (p is null) return Results.NotFound();
        if (p.Estado != EstadoPropuesta.Propuesto)
            return Results.Conflict(new { mensaje = "La propuesta ya fue resuelta." });
        if (p.PropuestoPor == actor)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                detail: "Quien propone un par\u00e1metro no puede aprobarlo ni rechazarlo: debe resolverlo otra persona.");
        return null;
    }

    /// <summary>
    /// Valida una propuesta; agrega errores con el prefijo dado y devuelve null si hay alguno. Tambien la usan las
    /// excepciones institucionales (PlanillasConfiguracionEndpoints): mismas reglas de codigo, tipo, valor, norma y vigencia.
    /// </summary>
    internal static ParametroNacional? Validar(PropuestaParametro c, string prefijo, Dictionary<string, string[]> errores)
    {
        var antes = errores.Count;
        void Error(string campo, string msg) => errores[prefijo + campo] = [msg];

        var codigo = (c.Codigo ?? "").Trim();
        if (!FormatoCodigo().IsMatch(codigo))
            Error("codigo", "El c\u00f3digo es obligatorio: may\u00fasculas, d\u00edgitos y gui\u00f3n bajo (2 a 60), iniciando con letra.");

        TipoParametro tipo = default;
        var tipoValido = c.Tipo is not null && Enum.GetNames<TipoParametro>().Contains(c.Tipo, StringComparer.Ordinal);
        if (tipoValido) tipo = Enum.Parse<TipoParametro>(c.Tipo!);
        else Error("tipo", "El tipo debe ser Tasa, Monto o Tramos.");

        if (string.IsNullOrWhiteSpace(c.Norma))
            Error("norma", "La norma que respalda el valor es obligatoria.");
        else if (c.Norma.Trim().Length > 500)
            Error("norma", "La norma admite hasta 500 caracteres.");

        if (c.VigenteDesde is null)
            Error("vigenteDesde", "La fecha de inicio de vigencia es obligatoria.");
        else if (c.VigenteHasta is { } h && h <= c.VigenteDesde)
            Error("vigenteHasta", "El fin de vigencia debe ser posterior al inicio.");

        ValorParametro? valor = null;
        if (tipoValido && !ValorParametro.TryCrear(tipo, c.Valor, out valor, out var errValor))
            Error("valor", errValor!);

        if (errores.Count > antes) return null;
        return new ParametroNacional
        {
            Codigo = codigo,
            Tipo = tipo,
            ValorJson = valor!.ToJson(),
            VigenteDesde = c.VigenteDesde!.Value,
            VigenteHasta = c.VigenteHasta,
            Norma = c.Norma!.Trim(),
            Estado = EstadoPropuesta.Propuesto,
        };
    }

    private static ParametroDto Mapear(ParametroNacional p)
    {
        using var doc = JsonDocument.Parse(p.ValorJson);
        return new ParametroDto(p.Id, p.Codigo, p.Tipo.ToString(), doc.RootElement.Clone(), p.VigenteDesde, p.VigenteHasta,
            p.Norma, p.Estado.ToString(), p.PropuestoPor, p.PropuestoEn, p.ResueltoPor, p.ResueltoEn);
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
