using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Parametros;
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
/// ademas de la RLS. La bitacora va DESPUES del commit y lleva solo ids y codigos.
/// Un plus se paga por medio del concepto al que se vincula: sin concepto aprobado y vigente no se paga.
/// </summary>
public static partial class PlanillasPlusesEndpoints
{
    public sealed record ColumnaDto(long Id, string Nombre, string TipoDato, int Orden);

    public sealed record PlusDto(long Id, string Codigo, string Descripcion, string Tipo, bool Activo, IReadOnlyList<ColumnaDto> Columnas,
        ConceptoVinculado? Concepto, string EstadoPago);

    /// <summary>Concepto que paga el plus. Vigente: tiene una version aprobada que rige hoy (hora de Costa Rica).</summary>
    public sealed record ConceptoVinculado(long Id, string Codigo, string Nombre, bool Vigente);

    public sealed record VinculoEntrada(long? ConceptoId);

    /// <summary>Estados de pago de un plus: solo Listo puede pagarse.</summary>
    public const string SinConcepto = "SinConcepto";
    public const string ConceptoNoVigente = "ConceptoNoVigente";
    public const string Listo = "Listo";

    public sealed record AltaPlus(string? Codigo, string? Descripcion, string? Tipo);

    /// <summary>El codigo no se edita: cualquier <c>codigo</c> del cuerpo se ignora. <c>Activo</c> ausente conserva el valor actual.</summary>
    public sealed record EdicionPlus(string? Descripcion, string? Tipo, bool? Activo);

    public sealed record ColumnaEntrada(long? Id, string? Nombre, string? TipoDato);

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
        configurar.MapPut("/pluses/{id:long}/concepto", VincularAsync);
        configurar.MapDelete("/pluses/{id:long}/concepto", DesvincularAsync);
    }

    private static async Task<IResult> ListarAsync(IContextoInstitucion ctx, PlanillasDbContext db, IReloj dia, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var lista = await db.Pluses.AsNoTracking()
            .Where(x => x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .OrderBy(x => x.Codigo)
            .ToListAsync(ct);
        var conceptos = await ConceptosAsync(db, inst, lista, dia, ct);
        return Results.Ok(lista.Select(p => Mapear(p, conceptos)));
    }

    private static async Task<IResult> ObtenerAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IReloj dia, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var p = await db.Pluses.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .FirstOrDefaultAsync(ct);
        return p is null ? Results.NotFound() : Results.Ok(Mapear(p, await ConceptosAsync(db, inst, [p], dia, ct)));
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
        return Results.Created($"/planillas/pluses/{p.Id}", Mapear(p, SinConceptos));
    }

    private static async Task<IResult> EditarAsync(long id, EdicionPlus cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, IReloj dia, CancellationToken ct)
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
        return Results.Ok(Mapear(p, await ConceptosAsync(db, inst, [p], dia, ct)));
    }

    /// <summary>
    /// Vincula el plus con el concepto que lo paga. El concepto debe ser de esta institucion, de naturaleza Pago y de origen
    /// General: el de carrera profesional esta reservado. Puede estar aun sin aprobar; el plus queda ConceptoNoVigente.
    /// </summary>
    private static async Task<IResult> VincularAsync(long id, VinculoEntrada? cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, IReloj dia, CancellationToken ct)
    {
        if (cuerpo?.ConceptoId is not { } conceptoId)
            return ConceptoInvalido("Elija el concepto que paga el plus.");
        var inst = ctx.InstitucionId!.Value;
        var concepto = await db.Conceptos.AsNoTracking()
            .Where(x => x.Id == conceptoId && x.InstitucionId == inst)
            .Select(x => new { x.Naturaleza, x.Origen })
            .FirstOrDefaultAsync(ct);
        if (concepto is null)
            return ConceptoInvalido("No existe ese concepto en la instituci\u00f3n.");
        if (concepto.Origen == OrigenConcepto.CarreraProfesional)
            return ConceptoInvalido("Ese concepto est\u00e1 reservado para los puntos que llegan del m\u00f3dulo de carrera profesional; vincularlo a un plus los pagar\u00eda dos veces.");
        if (concepto.Origen != OrigenConcepto.General)
            return ConceptoInvalido("Ese concepto est\u00e1 reservado para pagar el salario; elija uno de origen General.");
        if (concepto.Naturaleza != NaturalezaConcepto.Pago)
            return ConceptoInvalido("Un plus solo se paga con un concepto de naturaleza Pago.");
        return await CambiarConceptoAsync(id, conceptoId, "plus_concepto_vinculado", inst, db, usuario, bitacora, dia, ct);
    }

    private static Task<IResult> DesvincularAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, IReloj dia, CancellationToken ct) =>
        CambiarConceptoAsync(id, null, "plus_concepto_desvinculado", ctx.InstitucionId!.Value, db, usuario, bitacora, dia, ct);

    private static async Task<IResult> CambiarConceptoAsync(long id, long? conceptoId, string accion, long inst, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, IReloj dia, CancellationToken ct)
    {
        if (usuario.UsuarioId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        PlusSalarial p;
        long? anterior;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Bloqueo de la fila: el concepto anterior que va a la bitacora es el que realmente se reemplazo.
            var fila = (await db.Pluses
                .FromSql($"SELECT * FROM planilla.plus_salarial WHERE id = {id} AND institucion_id = {inst} FOR UPDATE")
                .AsTracking().ToListAsync(ct)).SingleOrDefault();
            if (fila is null) return Results.NotFound();
            p = fila;
            anterior = p.ConceptoId;
            p.ConceptoId = conceptoId;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (anterior != conceptoId)
            await bitacora.Registrar(accion, EntidadPlus, Id(p.Id),
                JsonSerializer.Serialize(new { id = p.Id, codigo = p.Codigo, conceptoAnterior = anterior, concepto = conceptoId }), ct);
        await db.Entry(p).Collection(x => x.Columnas).Query().Where(c => c.InstitucionId == inst && c.RetiradaEn == null).LoadAsync(ct);
        return Results.Ok(Mapear(p, await ConceptosAsync(db, inst, [p], dia, ct)));
    }

    /// <summary>
    /// Tabla de estructura (RQ 08-18): el cuerpo es el conjunto completo de columnas y se aplica como diff por id: con id se conserva la
    /// columna (cambian nombre y orden; el tipo de dato es inmutable), sin id se crea y las vigentes ausentes quedan retiradas. El orden lo asigna el servidor por posicion.
    /// La validacion acumula todos los pendientes en un solo 400. Los retiros (no se borra nada) y las altas van en UNA transaccion,
    /// en un orden de escritura que no choca con el indice unico parcial de las vigentes.
    /// </summary>
    private static async Task<IResult> GuardarEstructuraAsync(long id, EstructuraEntrada? cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, IReloj dia, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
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
        var pedidas = new List<(long? Id, string Nombre, TipoDatoColumna Tipo, int Orden)>(entrada.Count);
        var idsVistos = new HashSet<long>();
        for (var i = 0; i < entrada.Count; i++)
        {
            if (entrada[i]?.Id is { } idColumna && !idsVistos.Add(idColumna))
                errores[$"columnas[{i}].id"] = [$"Columna {i + 1}: la columna est\u00e1 repetida en la lista."];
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
                pedidas.Add((entrada[i]!.Id, nombre, t, i));
        }
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        string codigo;
        int creadas, retiradas;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Bloqueo de la fila del plus: los guardados simultaneos se serializan y gana el ultimo, sin 500.
            var p = (await db.Pluses
                .FromSql($"SELECT * FROM planilla.plus_salarial WHERE id = {id} AND institucion_id = {inst} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct)).SingleOrDefault();
            if (p is null) return Results.NotFound();
            codigo = p.Codigo;

            var vigentes = await db.ColumnasEstructuraPlus.AsNoTracking()
                .Where(c => c.PlusId == id && c.InstitucionId == inst && c.RetiradaEn == null).ToListAsync(ct);
            var porId = vigentes.ToDictionary(c => c.Id);
            foreach (var pedida in pedidas.Where(x => x.Id is not null))
            {
                if (!porId.TryGetValue(pedida.Id!.Value, out var actual))
                    return Results.BadRequest(new { codigo = "columna_no_vigente", mensaje = "Una de las columnas ya no forma parte de la estructura vigente de este plus. Recargue la estructura e intente de nuevo." });
                if (actual.TipoDato != pedida.Tipo)
                    return Results.BadRequest(new { codigo = "tipo_dato_inmutable", mensaje = "El tipo de dato de una columna guardada no se puede cambiar. Quite la columna y agregue otra." });
            }

            // Orden de escritura: (1) retirar las ausentes; (2) correr el orden de las conservadas para liberar los ordenes finales
            // (el indice unico es parcial sobre las vigentes y orden >= 0); (3) fijar nombre y orden final; (4) insertar las nuevas.
            var ahora = reloj.GetUtcNow();
            var conservadas = pedidas.Where(x => x.Id is not null).Select(x => x.Id!.Value).ToList();
            var idsRetiradas = vigentes.Where(c => !conservadas.Contains(c.Id)).Select(c => c.Id).ToArray();
            retiradas = idsRetiradas.Length;
            // Inc 34: los valores abiertos de las columnas que se retiran se cierran en esta transaccion (bloqueo por id despues del
            // del plus); quien guarda es quien los cierra.
            await PlanillasValoresPuestoEndpoints.CerrarAbiertosAsync(db, inst, null, idsRetiradas, actor, ahora, dia.HoyCR(), ct);
            await db.ColumnasEstructuraPlus
                .Where(c => c.PlusId == id && c.InstitucionId == inst && c.RetiradaEn == null && !conservadas.Contains(c.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.RetiradaEn, (DateTimeOffset?)ahora), ct);
            await db.ColumnasEstructuraPlus
                .Where(c => c.PlusId == id && c.InstitucionId == inst && c.RetiradaEn == null)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Orden, c => c.Orden + 1000), ct);
            foreach (var (columnaId, nombre, _, orden) in pedidas.Where(x => x.Id is not null))
            {
                await db.ColumnasEstructuraPlus.Where(x => x.Id == columnaId && x.InstitucionId == inst && x.PlusId == id)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Nombre, nombre).SetProperty(x => x.Orden, orden), ct);
            }
            var nuevas = pedidas.Where(x => x.Id is null)
                .Select(x => new ColumnaEstructuraPlus { InstitucionId = inst, PlusId = id, Nombre = x.Nombre, TipoDato = x.Tipo, Orden = x.Orden }).ToList();
            creadas = nuevas.Count;
            db.ColumnasEstructuraPlus.AddRange(nuevas);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await bitacora.Registrar("plus_estructura_actualizada", EntidadPlus, Id(id),
            JsonSerializer.Serialize(new { codigo, columnas = pedidas.Count, creadas, retiradas }), ct);

        var actualizado = await db.Pluses.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Include(x => x.Columnas.Where(c => c.InstitucionId == inst && c.RetiradaEn == null))
            .FirstAsync(ct);
        return Results.Ok(Mapear(actualizado, await ConceptosAsync(db, inst, [actualizado], dia, ct)));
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

    private static IResult ConceptoInvalido(string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["conceptoId"] = [mensaje] });

    private static readonly IReadOnlyDictionary<long, ConceptoVinculado> SinConceptos = new Dictionary<long, ConceptoVinculado>();

    /// <summary>Conceptos vinculados a estos pluses, con su vigencia de hoy, en una sola consulta.</summary>
    private static async Task<IReadOnlyDictionary<long, ConceptoVinculado>> ConceptosAsync(PlanillasDbContext db, long inst,
        IReadOnlyCollection<PlusSalarial> pluses, IReloj dia, CancellationToken ct)
    {
        var ids = pluses.Where(p => p.ConceptoId is not null).Select(p => p.ConceptoId!.Value).Distinct().ToList();
        if (ids.Count == 0) return SinConceptos;
        var hoy = dia.HoyCR();
        return await db.Conceptos.AsNoTracking()
            .Where(x => x.InstitucionId == inst && ids.Contains(x.Id))
            .Select(x => new ConceptoVinculado(x.Id, x.Codigo, x.Nombre,
                x.Versiones.Any(v => v.InstitucionId == inst && v.Estado == EstadoPropuesta.Aprobado
                    && v.VigenteDesde <= hoy && (v.VigenteHasta == null || hoy < v.VigenteHasta))))
            .ToDictionaryAsync(x => x.Id, ct);
    }

    private static PlusDto Mapear(PlusSalarial p, IReadOnlyDictionary<long, ConceptoVinculado> conceptos)
    {
        var concepto = p.ConceptoId is { } c ? conceptos.GetValueOrDefault(c) : null;
        return new(p.Id, p.Codigo, p.Descripcion, p.Tipo.ToString(), p.Activo,
            p.Columnas.OrderBy(x => x.Orden).ThenBy(x => x.Id)
                .Select(x => new ColumnaDto(x.Id, x.Nombre, x.TipoDato.ToString(), x.Orden)).ToList(),
            concepto, concepto is null ? SinConcepto : concepto.Vigente ? Listo : ConceptoNoVigente);
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
