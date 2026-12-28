using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Pluses salariales (RQ 08-17): catalogo de mantenimiento sin ciclo de aprobacion. Se monta DENTRO del grupo /planillas
/// (autenticacion -> modulo activo -> planilla.ver); alta y edicion exigen ademas planilla.configurar. El codigo se digita
/// al crear y es inmutable (la BD lo garantiza con un trigger). Toda consulta filtra por la institucion de la sesion
/// ademas de la RLS. La bitacora va DESPUES del commit y lleva solo id y codigo.
/// </summary>
public static partial class PlanillasPlusesEndpoints
{
    public sealed record ColumnaDto(long Id, string Nombre, string TipoDato, int Orden);

    public sealed record PlusDto(long Id, string Codigo, string Descripcion, string Tipo, bool Activo, IReadOnlyList<ColumnaDto> Columnas);

    public sealed record AltaPlus(string? Codigo, string? Descripcion, string? Tipo);

    /// <summary>El codigo no se edita: cualquier <c>codigo</c> del cuerpo se ignora. <c>Activo</c> ausente conserva el valor actual.</summary>
    public sealed record EdicionPlus(string? Descripcion, string? Tipo, bool? Activo);

    public sealed record ColumnaEntrada(string? Nombre, string? TipoDato);

    /// <summary>Conjunto completo de columnas de la tabla de estructura. Ausente o nulo es 400; solo una lista vacia deja el plus sin columnas; maximo 50.</summary>
    public sealed record EstructuraEntrada(IReadOnlyList<ColumnaEntrada>? Columnas);

    private const int MaxNombreColumna = 100;

    private const int MaxColumnas = 50;

    private const string EntidadPlus = "plus_salarial";

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,59}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoCodigo();

    public static void MapPlanillasPluses(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/pluses", ListarAsync);
        planillas.MapGet("/pluses/{id:long}", ObtenerAsync);

        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPost("/pluses", CrearAsync);
        configurar.MapPut("/pluses/{id:long}", EditarAsync);
        configurar.MapPut("/pluses/{id:long}/estructura", GuardarEstructuraAsync);
    }

    private static async Task<IResult> ListarAsync(IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var lista = await db.Pluses.AsNoTracking()
            .Where(x => x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .OrderBy(x => x.Codigo)
            .ToListAsync(ct);
        return Results.Ok(lista.Select(Mapear));
    }

    private static async Task<IResult> ObtenerAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var p = await db.Pluses.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .FirstOrDefaultAsync(ct);
        return p is null ? Results.NotFound() : Results.Ok(Mapear(p));
    }

    private static async Task<IResult> CrearAsync(AltaPlus cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var errores = new Dictionary<string, string[]>();
        var codigo = cuerpo.Codigo?.Trim() ?? "";
        if (!FormatoCodigo().IsMatch(codigo))
            errores["codigo"] = ["El c\u00f3digo es obligatorio: may\u00fasculas, d\u00edgitos y gui\u00f3n bajo, de 2 a 60 caracteres."];
        var descripcion = ValidarDescripcion(cuerpo.Descripcion, errores);
        var tipo = ValidarTipo(cuerpo.Tipo, errores);
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        if (await db.Pluses.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.Codigo == codigo, ct))
            return CodigoRepetido();

        var p = new PlusSalarial
        {
            InstitucionId = inst, Codigo = codigo, Descripcion = descripcion, Tipo = tipo!.Value, Activo = true,
            CreadoPor = actor, CreadoEn = reloj.GetUtcNow(),
        };
        db.Pluses.Add(p);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return CodigoRepetido();
        }

        await bitacora.Registrar("plus_creado", EntidadPlus, Id(p.Id), JsonSerializer.Serialize(new { id = p.Id, codigo = p.Codigo }), ct);
        return Results.Created($"/planillas/pluses/{p.Id}", Mapear(p));
    }

    private static async Task<IResult> EditarAsync(long id, EdicionPlus cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (usuario.UsuarioId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var p = await db.Pluses.Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (p is null) return Results.NotFound();

        var errores = new Dictionary<string, string[]>();
        var descripcion = ValidarDescripcion(cuerpo.Descripcion, errores);
        var tipo = ValidarTipo(cuerpo.Tipo, errores);
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        p.Descripcion = descripcion;
        p.Tipo = tipo!.Value;
        if (cuerpo.Activo is { } activo) p.Activo = activo;
        await db.SaveChangesAsync(ct);

        await bitacora.Registrar("plus_editado", EntidadPlus, Id(p.Id), JsonSerializer.Serialize(new { id = p.Id, codigo = p.Codigo }), ct);
        return Results.Ok(Mapear(p));
    }

    /// <summary>
    /// Tabla de estructura (RQ 08-18): reemplaza el conjunto completo de columnas. El orden lo asigna el servidor por posicion.
    /// La validacion acumula todos los pendientes en un solo 400. Las columnas anteriores quedan retiradas (no se borran) y las nuevas
    /// se agregan en UNA transaccion, con el retiro escrito antes del alta para no chocar con el indice unico de las vigentes.
    /// </summary>
    private static async Task<IResult> GuardarEstructuraAsync(long id, EstructuraEntrada? cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (!await db.Pluses.AsNoTracking().AnyAsync(x => x.Id == id && x.InstitucionId == inst, ct))
            return Results.NotFound();

        if (cuerpo?.Columnas is not { } entrada)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["columnas"] = ["La lista de columnas es obligatoria; env\u00ede una lista vac\u00eda para dejar el plus sin estructura."],
            });
        if (entrada.Count > MaxColumnas)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["columnas"] = [$"La estructura admite como m\u00e1ximo {MaxColumnas} columnas."],
            });
        var errores = new Dictionary<string, string[]>();
        var nuevas = new List<ColumnaEstructuraPlus>(entrada.Count);
        for (var i = 0; i < entrada.Count; i++)
        {
            var nombre = entrada[i]?.Nombre?.Trim() ?? "";
            if (nombre.Length == 0)
                errores[$"columnas[{i}].nombre"] = [$"Columna {i + 1}: el nombre es obligatorio."];
            else if (nombre.Length > MaxNombreColumna)
                errores[$"columnas[{i}].nombre"] = [$"Columna {i + 1}: el nombre no puede superar {MaxNombreColumna} caracteres."];

            var tipoTexto = entrada[i]?.TipoDato;
            TipoDatoColumna? tipoDato = null;
            if (tipoTexto is not null && Enum.GetNames<TipoDatoColumna>().Contains(tipoTexto, StringComparer.Ordinal))
                tipoDato = Enum.Parse<TipoDatoColumna>(tipoTexto);
            else
                errores[$"columnas[{i}].tipoDato"] =
                    [$"Columna {i + 1}: el tipo de dato es obligatorio y debe ser Numerico, Monetario, Texto, MontoOPorcentaje o CantidadDeMontoOPorcentaje."];

            if (tipoDato is { } t)
                nuevas.Add(new ColumnaEstructuraPlus { InstitucionId = inst, PlusId = id, Nombre = nombre, TipoDato = t, Orden = i });
        }
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        string codigo;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Bloqueo de la fila del plus: los guardados simultaneos se serializan y gana el ultimo, sin 500.
            var p = (await db.Pluses
                .FromSql($"SELECT * FROM planilla.plus_salarial WHERE id = {id} AND institucion_id = {inst} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct)).SingleOrDefault();
            if (p is null) return Results.NotFound();
            codigo = p.Codigo;

            // Se retiran DESPUES del bloqueo y antes del alta, para no chocar con el indice unico de las vigentes (institucion, plus, orden).
            var ahora = reloj.GetUtcNow();
            await db.ColumnasEstructuraPlus.Where(c => c.PlusId == id && c.InstitucionId == inst && c.RetiradaEn == null)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RetiradaEn, (DateTimeOffset?)ahora), ct);
            db.ColumnasEstructuraPlus.AddRange(nuevas);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await bitacora.Registrar("plus_estructura_actualizada", EntidadPlus, Id(id),
            JsonSerializer.Serialize(new { codigo, columnas = nuevas.Count }), ct);

        var actualizado = await db.Pluses.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .FirstAsync(ct);
        return Results.Ok(Mapear(actualizado));
    }

    private static string ValidarDescripcion(string? valor, Dictionary<string, string[]> errores)
    {
        var descripcion = valor?.Trim() ?? "";
        if (descripcion.Length == 0 || descripcion.Length > 200)
            errores["descripcion"] = ["La descripci\u00f3n es obligatoria (m\u00e1ximo 200 caracteres)."];
        return descripcion;
    }

    private static TipoPlus? ValidarTipo(string? valor, Dictionary<string, string[]> errores)
    {
        if (valor is not null && Enum.GetNames<TipoPlus>().Contains(valor, StringComparer.Ordinal))
            return Enum.Parse<TipoPlus>(valor);
        errores["tipo"] = ["El tipo debe ser Anios, Cantidad o Puntos."];
        return null;
    }

    private static IResult CodigoRepetido() =>
        Results.Conflict(new { mensaje = "Ya existe un plus con ese c\u00f3digo en la instituci\u00f3n." });

    private static PlusDto Mapear(PlusSalarial p) =>
        new(p.Id, p.Codigo, p.Descripcion, p.Tipo.ToString(), p.Activo,
            p.Columnas.OrderBy(c => c.Orden).ThenBy(c => c.Id)
                .Select(c => new ColumnaDto(c.Id, c.Nombre, c.TipoDato.ToString(), c.Orden)).ToList());

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
