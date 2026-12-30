using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Conceptos de planilla versionados. Se monta DENTRO del grupo /planillas (autenticacion -> modulo activo -> planilla.ver);
/// proponer un concepto o una version exige ademas planilla.configurar y aprobar o rechazar una version planilla.revisar
/// (Puede: permiso explicito + confirmacion de custodia, sin bypass). Toda consulta filtra por la institucion de la sesion
/// ademas de la RLS. La bitacora va DESPUES del commit y lleva ids, codigos y numeros de version, nada mas.
/// </summary>
public static partial class PlanillasConceptosEndpoints
{
    /// <summary>
    /// Datos versionables. Los cuatro efectos y PermiteSalarioGlobal son <c>bool?</c> a proposito: ausentes o null dan
    /// 400 (un efecto nunca se asume false por omision).
    /// </summary>
    public sealed record PropuestaVersion(
        bool? Cotiza, bool? GravaRenta, bool? SumaAguinaldo, bool? SumaSalarioEscolar, bool? PermiteSalarioGlobal,
        string? TipoCalculo, string? ParametroCodigo, int? Orden, string? Norma, DateOnly? VigenteDesde, DateOnly? VigenteHasta);

    /// <summary>Alta de concepto: lo estable (codigo, nombre, naturaleza, origen) mas los datos de la version 1. Origen ausente = General.</summary>
    public sealed record PropuestaConcepto(
        string? Codigo, string? Nombre, string? Naturaleza,
        bool? Cotiza, bool? GravaRenta, bool? SumaAguinaldo, bool? SumaSalarioEscolar, bool? PermiteSalarioGlobal,
        string? TipoCalculo, string? ParametroCodigo, int? Orden, string? Norma, DateOnly? VigenteDesde, DateOnly? VigenteHasta,
        string? Origen = null, string? ClaseRebajo = null)
    {
        public PropuestaVersion Version() => new(Cotiza, GravaRenta, SumaAguinaldo, SumaSalarioEscolar, PermiteSalarioGlobal,
            TipoCalculo, ParametroCodigo, Orden, Norma, VigenteDesde, VigenteHasta);
    }

    public sealed record VersionDto(
        long Id, int Version, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar, bool PermiteSalarioGlobal,
        string TipoCalculo, string? ParametroCodigo, int Orden, string Norma, DateOnly VigenteDesde, DateOnly? VigenteHasta,
        string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, long? ResueltoPor, DateTimeOffset? ResueltoEn);

    /// <summary>Concepto con TODAS sus versiones y la que rige en la fecha consultada (null si ninguna aprobada la cubre).</summary>
    public sealed record ConceptoDto(long Id, string Codigo, string Nombre, string Naturaleza, string Origen, string? ClaseRebajo,
        IReadOnlyList<VersionDto> Versiones, VersionDto? Vigente);

    private const string EntidadConcepto = "concepto";
    private const string EntidadVersion = "concepto_version";

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,59}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormatoCodigo();

    public static void MapPlanillasConceptos(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/conceptos", ListarAsync);
        planillas.MapGet("/conceptos/{id:long}", ObtenerAsync);

        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPost("/conceptos", CrearAsync);
        configurar.MapPost("/conceptos/{id:long}/versiones", ProponerVersionAsync);

        var revisar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapPost("/conceptos/versiones/{id:long}/aprobar", AprobarAsync);
        revisar.MapPost("/conceptos/versiones/{id:long}/rechazar", RechazarAsync);
    }

    // ---------------------------------------------------------------- lectura

    /// <summary>Lista los conceptos de la institucion con sus versiones; <c>fecha</c> (por omision hoy en CR) elige la vigente.</summary>
    private static async Task<IResult> ListarAsync(DateOnly? fecha, IContextoInstitucion ctx, PlanillasDbContext db, IReloj reloj,
        CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var dia = fecha ?? reloj.HoyCR();
        var lista = await db.Conceptos.AsNoTracking()
            .Where(x => x.InstitucionId == inst)
            .Include(x => x.Versiones.Where(v => v.InstitucionId == inst))
            .OrderBy(x => x.Codigo)
            .ToListAsync(ct);
        return Results.Ok(lista.Select(x => Mapear(x, dia)));
    }

    private static async Task<IResult> ObtenerAsync(long id, DateOnly? fecha, IContextoInstitucion ctx, PlanillasDbContext db,
        IReloj reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var c = await db.Conceptos.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Include(x => x.Versiones.Where(v => v.InstitucionId == inst))
            .FirstOrDefaultAsync(ct);
        return c is null ? Results.NotFound() : Results.Ok(Mapear(c, fecha ?? reloj.HoyCR()));
    }

    // ---------------------------------------------------------------- propuestas

    /// <summary>Crea el concepto y su version 1 Propuesta en un solo guardado (una sola transaccion implicita).</summary>
    private static async Task<IResult> CrearAsync(PropuestaConcepto cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var errores = new Dictionary<string, string[]>();
        var codigo = cuerpo.Codigo?.Trim() ?? "";
        if (!FormatoCodigo().IsMatch(codigo))
            errores["codigo"] = ["El c\u00f3digo es obligatorio: may\u00fasculas, d\u00edgitos y gui\u00f3n bajo, de 2 a 60 caracteres."];
        var nombre = cuerpo.Nombre?.Trim() ?? "";
        if (nombre.Length == 0 || nombre.Length > 200)
            errores["nombre"] = ["El nombre es obligatorio (m\u00e1ximo 200 caracteres)."];
        NaturalezaConcepto naturaleza = default;
        if (cuerpo.Naturaleza is null || !Enum.GetNames<NaturalezaConcepto>().Contains(cuerpo.Naturaleza, StringComparer.Ordinal))
            errores["naturaleza"] = ["La naturaleza debe ser Pago, Rebajo o CargaPatronal."];
        else naturaleza = Enum.Parse<NaturalezaConcepto>(cuerpo.Naturaleza);

        var origen = OrigenConcepto.General;
        if (cuerpo.Origen is not null)
        {
            if (!Enum.GetNames<OrigenConcepto>().Contains(cuerpo.Origen, StringComparer.Ordinal))
                errores["origen"] = ["El origen debe ser General, CarreraProfesional, SalarioBase o SalarioGlobal."];
            else origen = Enum.Parse<OrigenConcepto>(cuerpo.Origen);
        }
        if (origen != OrigenConcepto.General && naturaleza != NaturalezaConcepto.Pago && !errores.ContainsKey("naturaleza"))
            errores["origen"] = ["Un concepto de carrera profesional o de salario debe ser de naturaleza Pago."];

        // La clase solo existe en los rebajos (la BD lo exige con ck_concepto_clase_rebajo): obligatoria en ellos, prohibida en el resto.
        Gente360.Dominio.Planillas.Conceptos.ClaseRebajo? clase = null;
        if (naturaleza == NaturalezaConcepto.Rebajo && !errores.ContainsKey("naturaleza"))
        {
            if (cuerpo.ClaseRebajo is null)
                return Results.BadRequest(new { codigo = "clase_rebajo_requerida", mensaje = "Un rebajo debe indicar su clase: PensionAlimentaria, Embargo o Voluntario." });
            if (!Enum.GetNames<Gente360.Dominio.Planillas.Conceptos.ClaseRebajo>().Contains(cuerpo.ClaseRebajo, StringComparer.Ordinal))
                errores["claseRebajo"] = ["La clase debe ser PensionAlimentaria, Embargo o Voluntario."];
            else clase = Enum.Parse<Gente360.Dominio.Planillas.Conceptos.ClaseRebajo>(cuerpo.ClaseRebajo);
        }
        else if (cuerpo.ClaseRebajo is not null && !errores.ContainsKey("naturaleza"))
            errores["claseRebajo"] = ["La clase solo aplica a los conceptos de naturaleza Rebajo."];

        var v = await ValidarVersionAsync(cuerpo.Version(), inst, db, errores, ct);
        if (v is null || errores.Count > 0) return Results.ValidationProblem(errores);

        if (await db.Conceptos.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.Codigo == codigo, ct))
            return CodigoRepetido();
        if (origen != OrigenConcepto.General
            && await db.Conceptos.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.Origen == origen, ct))
            return OrigenRepetido(origen);

        var ahora = reloj.GetUtcNow();
        v.Version = 1;
        v.InstitucionId = inst;
        v.PropuestoPor = actor;
        v.PropuestoEn = ahora;
        var c = new Concepto
        {
            InstitucionId = inst, Codigo = codigo, Nombre = nombre, Naturaleza = naturaleza, Origen = origen, ClaseRebajo = clase, CreadoPor = actor, CreadoEn = ahora,
            Versiones = [v],
        };
        db.Conceptos.Add(c);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            return pg.ConstraintName == "ux_concepto_origen_reservado" ? OrigenRepetido(origen) : CodigoRepetido();
        }

        await bitacora.Registrar("concepto_propuesto", EntidadConcepto, Id(c.Id),
            JsonSerializer.Serialize(new { codigo = c.Codigo, version = v.Version, versionId = v.Id }), ct);
        return Results.Created($"/planillas/conceptos/{c.Id}", Mapear(c, DateOnly.MinValue));
    }

    /// <summary>Propone la version N+1. 409 si el concepto ya tiene una version Propuesta (tambien lo impide la BD).</summary>
    private static async Task<IResult> ProponerVersionAsync(long id, PropuestaVersion cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var concepto = await db.Conceptos.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Select(x => new { x.Id, x.Codigo })
            .FirstOrDefaultAsync(ct);
        if (concepto is null) return Results.NotFound();

        var errores = new Dictionary<string, string[]>();
        var v = await ValidarVersionAsync(cuerpo, inst, db, errores, ct);
        if (v is null) return Results.ValidationProblem(errores);

        var existentes = await db.ConceptoVersiones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.ConceptoId == id)
            .Select(x => new { x.Version, x.Estado })
            .ToListAsync(ct);
        if (existentes.Any(x => x.Estado == EstadoPropuesta.Propuesto)) return PropuestaPendiente();

        v.InstitucionId = inst;
        v.ConceptoId = id;
        v.Version = existentes.Count == 0 ? 1 : existentes.Max(x => x.Version) + 1;
        v.PropuestoPor = actor;
        v.PropuestoEn = reloj.GetUtcNow();
        db.ConceptoVersiones.Add(v);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Carrera: otra persona propuso a la vez (indice de una sola propuesta o numero de version repetido).
            return PropuestaPendiente();
        }

        await bitacora.Registrar("concepto_version_propuesta", EntidadVersion, Id(v.Id),
            JsonSerializer.Serialize(new { conceptoId = id, codigo = concepto.Codigo, version = v.Version }), ct);
        return Results.Created($"/planillas/conceptos/{id}", Mapear(v));
    }

    // ---------------------------------------------------------------- resolucion

    /// <summary>
    /// Aprueba una version con la guarda de los parametros: fila de ESTA institucion bloqueada FOR UPDATE y aun Propuesta
    /// (409 si no), cierre de la version aprobada abierta anterior del mismo concepto (vigente_hasta = desde de la nueva),
    /// guardado, y luego aprobacion en la misma transaccion. 23P01/23514 responden 409 sin cambiar nada.
    /// </summary>
    private static async Task<IResult> AprobarAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var previa = await LeerParaResolverAsync(db, id, inst, ct);
        var invalida = Resoluble(previa?.Version, actor);
        if (invalida is not null) return invalida;

        ConceptoVersion v;
        int? cerrada = null;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, inst, ct);
            if (bloqueada is null) return YaResuelta();
            v = bloqueada;
            if (v.PropuestoPor == actor) return Resoluble(v, actor)!;

            var abierta = await db.ConceptoVersiones
                .Where(x => x.InstitucionId == inst && x.ConceptoId == v.ConceptoId && x.Estado == EstadoPropuesta.Aprobado
                    && x.VigenteHasta == null && x.VigenteDesde < v.VigenteDesde)
                .FirstOrDefaultAsync(ct);
            if (abierta is not null)
            {
                abierta.VigenteHasta = v.VigenteDesde;
                await db.SaveChangesAsync(ct);
                cerrada = abierta.Version;
            }

            v.Estado = EstadoPropuesta.Aprobado;
            v.ResueltoPor = actor;
            v.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           { SqlState: PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new
            {
                mensaje = "La vigencia se traslapa con otra versi\u00f3n aprobada del concepto o incumple una regla; no se aprob\u00f3 nada.",
            });
        }

        await bitacora.Registrar("concepto_version_aprobada", EntidadVersion, Id(v.Id),
            JsonSerializer.Serialize(new { conceptoId = v.ConceptoId, codigo = previa!.Codigo, version = v.Version, versionCerrada = cerrada }), ct);
        return Results.Ok(Mapear(v));
    }

    private static async Task<IResult> RechazarAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var previa = await LeerParaResolverAsync(db, id, inst, ct);
        var invalida = Resoluble(previa?.Version, actor);
        if (invalida is not null) return invalida;

        ConceptoVersion v;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, inst, ct);
            if (bloqueada is null) return YaResuelta();
            v = bloqueada;
            if (v.PropuestoPor == actor) return Resoluble(v, actor)!;
            v.Estado = EstadoPropuesta.Rechazado;
            v.ResueltoPor = actor;
            v.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new { mensaje = "La versi\u00f3n ya no puede rechazarse." });
        }

        await bitacora.Registrar("concepto_version_rechazada", EntidadVersion, Id(v.Id),
            JsonSerializer.Serialize(new { conceptoId = v.ConceptoId, codigo = previa!.Codigo, version = v.Version }), ct);
        return Results.Ok(Mapear(v));
    }

    private sealed record ParaResolver(ConceptoVersion Version, string Codigo);

    /// <summary>Prechequeo fuera de la transaccion: la version de ESTA institucion y el codigo de su concepto (para la bitacora).</summary>
    private static async Task<ParaResolver?> LeerParaResolverAsync(PlanillasDbContext db, long id, long inst, CancellationToken ct) =>
        await db.ConceptoVersiones.AsNoTracking()
            .Where(x => x.Id == id && x.InstitucionId == inst)
            .Join(db.Conceptos.Where(c => c.InstitucionId == inst), v => v.ConceptoId, c => c.Id, (v, c) => new ParaResolver(v, c.Codigo))
            .FirstOrDefaultAsync(ct);

    private static async Task<ConceptoVersion?> BloquearPropuestaAsync(PlanillasDbContext db, long id, long inst, CancellationToken ct) =>
        (await db.ConceptoVersiones
            .FromSql($"SELECT * FROM planilla.concepto_version WHERE id = {id} AND institucion_id = {inst} AND estado = 'Propuesto' FOR UPDATE")
            .AsTracking().ToListAsync(ct)).SingleOrDefault();

    // ---------------------------------------------------------------- validacion y mapeo

    /// <summary>
    /// Valida los datos versionables y devuelve la version sin numero ni autoria (o null con los errores). El parametro,
    /// si viene, debe EXISTIR: alguna fila NO rechazada con ese codigo en parametro_nacional, o en parametro_institucion
    /// de ESTA institucion (pendiente o aprobada; la vigencia se resuelve al calcular).
    /// </summary>
    private static async Task<ConceptoVersion?> ValidarVersionAsync(PropuestaVersion p, long inst, PlanillasDbContext db,
        Dictionary<string, string[]> errores, CancellationToken ct)
    {
        const string efecto = "Indique expl\u00edcitamente true o false; no se asume ning\u00fan valor.";
        if (p.Cotiza is null) errores["cotiza"] = [efecto];
        if (p.GravaRenta is null) errores["gravaRenta"] = [efecto];
        if (p.SumaAguinaldo is null) errores["sumaAguinaldo"] = [efecto];
        if (p.SumaSalarioEscolar is null) errores["sumaSalarioEscolar"] = [efecto];
        if (p.PermiteSalarioGlobal is null) errores["permiteSalarioGlobal"] = [efecto];

        TipoCalculo tipo = default;
        if (p.TipoCalculo is null || !Enum.GetNames<TipoCalculo>().Contains(p.TipoCalculo, StringComparer.Ordinal))
            errores["tipoCalculo"] = ["El tipo de c\u00e1lculo debe ser MontoMensual, Porcentaje o CantidadPorValor."];
        else if ((tipo = Enum.Parse<TipoCalculo>(p.TipoCalculo)) == TipoCalculo.Formula)
            errores["tipoCalculo"] = ["Las f\u00f3rmulas se habilitan con el motor de c\u00e1lculo; use otro tipo de c\u00e1lculo."];

        var norma = p.Norma?.Trim() ?? "";
        if (norma.Length == 0 || norma.Length > 500)
            errores["norma"] = ["La norma que respalda la versi\u00f3n es obligatoria (m\u00e1ximo 500 caracteres)."];
        if (p.Orden is not { } orden || orden < 0)
            errores["orden"] = ["El orden es obligatorio y no puede ser negativo."];
        if (p.VigenteDesde is null)
            errores["vigenteDesde"] = ["La fecha de inicio de la vigencia es obligatoria."];
        else if (p.VigenteHasta is { } hasta && hasta <= p.VigenteDesde)
            errores["vigenteHasta"] = ["El fin de la vigencia debe ser posterior al inicio."];

        var parametro = string.IsNullOrWhiteSpace(p.ParametroCodigo) ? null : p.ParametroCodigo.Trim();
        if (parametro is not null)
        {
            if (!FormatoCodigo().IsMatch(parametro))
                errores["parametroCodigo"] = ["El c\u00f3digo de par\u00e1metro no tiene un formato v\u00e1lido."];
            else if (!await db.ParametrosNacionales.AsNoTracking()
                         .AnyAsync(x => x.Codigo == parametro && x.Estado != EstadoPropuesta.Rechazado, ct)
                     && !await db.ParametrosInstitucion.AsNoTracking()
                         .AnyAsync(x => x.InstitucionId == inst && x.Codigo == parametro && x.Estado != EstadoPropuesta.Rechazado, ct))
                errores["parametroCodigo"] = ["No existe un par\u00e1metro nacional ni una excepci\u00f3n de la instituci\u00f3n con ese c\u00f3digo."];
        }
        if (errores.Count > 0) return null;

        return new ConceptoVersion
        {
            Cotiza = p.Cotiza!.Value, GravaRenta = p.GravaRenta!.Value, SumaAguinaldo = p.SumaAguinaldo!.Value,
            SumaSalarioEscolar = p.SumaSalarioEscolar!.Value, PermiteSalarioGlobal = p.PermiteSalarioGlobal!.Value,
            TipoCalculo = tipo, ParametroCodigo = parametro, Orden = p.Orden!.Value, Norma = norma,
            VigenteDesde = p.VigenteDesde!.Value, VigenteHasta = p.VigenteHasta, Estado = EstadoPropuesta.Propuesto,
        };
    }

    private static IResult CodigoRepetido() =>
        Results.Conflict(new { mensaje = "Ya existe un concepto con ese c\u00f3digo en la instituci\u00f3n." });

    private static IResult OrigenRepetido(OrigenConcepto origen) =>
        Results.Conflict(new { mensaje = $"La instituci\u00f3n ya tiene un concepto para {(origen switch
        {
            OrigenConcepto.SalarioBase => "el salario base",
            OrigenConcepto.SalarioGlobal => "el salario global",
            _ => "los puntos de carrera profesional",
        })}; proponga una versi\u00f3n nueva de ese concepto." });

    private static IResult PropuestaPendiente() =>
        Results.Conflict(new { mensaje = "El concepto ya tiene una versi\u00f3n propuesta; res\u00faelvala antes de proponer otra." });

    private static IResult YaResuelta() => Results.Conflict(new { mensaje = "La versi\u00f3n ya fue resuelta." });

    /// <summary>404 si no existe en esta institucion, 409 si ya no esta pendiente, 403 si quien resuelve es quien propuso.</summary>
    private static IResult? Resoluble(ConceptoVersion? v, long actor)
    {
        if (v is null) return Results.NotFound();
        if (v.Estado != EstadoPropuesta.Propuesto) return YaResuelta();
        if (v.PropuestoPor == actor)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                detail: "Quien propone una versi\u00f3n no puede aprobarla ni rechazarla: debe resolverla otra persona.");
        return null;
    }

    private static ConceptoDto Mapear(Concepto c, DateOnly fecha)
    {
        var versiones = c.Versiones.OrderBy(x => x.Version).ToList();
        var vigente = ConceptoVersion.VigenteEn(versiones, fecha);
        return new ConceptoDto(c.Id, c.Codigo, c.Nombre, c.Naturaleza.ToString(), c.Origen.ToString(), c.ClaseRebajo?.ToString(), versiones.Select(Mapear).ToList(),
            vigente is null ? null : Mapear(vigente));
    }

    private static VersionDto Mapear(ConceptoVersion v) =>
        new(v.Id, v.Version, v.Cotiza, v.GravaRenta, v.SumaAguinaldo, v.SumaSalarioEscolar, v.PermiteSalarioGlobal,
            v.TipoCalculo.ToString(), v.ParametroCodigo, v.Orden, v.Norma, v.VigenteDesde, v.VigenteHasta, v.Estado.ToString(),
            v.PropuestoPor, v.PropuestoEn, v.ResueltoPor, v.ResueltoEn);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
