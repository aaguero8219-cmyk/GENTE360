using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de planilla de la institucion y sus excepciones a los parametros nacionales. Se monta DENTRO del grupo
/// /planillas (autenticacion -> modulo activo -> planilla.ver); la escritura exige ademas planilla.configurar y la
/// resolucion de excepciones planilla.revisar (Puede: permiso explicito + confirmacion de custodia, sin bypass).
/// Toda consulta filtra por la institucion de la sesion ademas de la RLS. La bitacora va DESPUES del commit y lleva
/// ids y codigos, nunca valores, montos ni tasas.
/// </summary>
public static class PlanillasConfiguracionEndpoints
{
    public sealed record ConfiguracionDto(string? TipoInstitucion, int? AguinaldoMesInicio, bool AguinaldoValidado,
        string? FrecuenciaPago, int? RedondeoDecimales, bool AdelantoQuincenal, long? ResponsableCreditosId, string? ResponsableCreditos);

    /// <summary>Persona que puede designarse responsable de los creditos fiscales.</summary>
    public sealed record RevisorDto(long Id, string Nombre);

    /// <summary>PUT: null = sin cambio. Un valor enviado de forma explicita queda VALIDADO por la institucion.</summary>
    public sealed record CambioConfiguracion(string? TipoInstitucion, int? AguinaldoMesInicio, string? FrecuenciaPago, int? RedondeoDecimales,
        bool? AdelantoQuincenal = null, long? ResponsableCreditosId = null);

    /// <summary>Elemento de la lista de pendientes: codigo estable, mensaje y referencia opcional (p. ej. el codigo del parametro).</summary>
    public sealed record Pendiente(string Codigo, string Mensaje, string? Referencia = null);

    public sealed record ExcepcionDto(
        long Id, string Codigo, string Tipo, JsonElement Valor, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Norma,
        string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, long? ResueltoPor, DateTimeOffset? ResueltoEn,
        bool RequiereRevision);

    /// <summary>Valor que rige en una fecha para la institucion: su excepcion aprobada o, si no hay, el nacional aprobado.</summary>
    public sealed record VigenteDto(
        string Codigo, string Tipo, JsonElement Valor, string Origen, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Norma,
        bool RequiereRevision);

    private const string EntidadConfig = "configuracion_planilla";
    private const string EntidadExcepcion = "parametro_institucion";

    private static readonly IReadOnlyDictionary<string, List<(DateOnly Desde, DateOnly? Hasta, DateTimeOffset? AprobadoEn)>> SinNacionales =
        new Dictionary<string, List<(DateOnly Desde, DateOnly? Hasta, DateTimeOffset? AprobadoEn)>>();

    /// <summary>Minimo de personas custodias vigentes que exige la operacion del modulo.</summary>
    public const int CustodiosMinimos = 2;

    public static void MapPlanillasConfiguracion(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/configuracion", ObtenerAsync);
        planillas.MapGet("/configuracion/pendientes", PendientesAsync);
        planillas.MapGet("/parametros", ListarAsync);
        // Lectura con planilla.ver (filtro del grupo /planillas, sin bypass de administracion).
        planillas.MapGet("/parametros/vigentes", VigentesAsync);

        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPut("/configuracion", ActualizarAsync);
        configurar.MapGet("/configuracion/revisores", RevisoresAsync);
        configurar.MapPost("/parametros", ProponerAsync);

        var revisar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapPost("/parametros/{id:long}/aprobar", AprobarAsync);
        revisar.MapPost("/parametros/{id:long}/rechazar", RechazarAsync);
    }

    // ---------------------------------------------------------------- configuracion

    private static async Task<IResult> ObtenerAsync(IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var c = await db.Configuraciones.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        return Results.Ok(Mapear(c, await NombreAsync(general, inst, c?.ResponsableCreditosId, ct)));
    }

    private static async Task<IResult> RevisoresAsync(IContextoInstitucion ctx, Gente360DbContext general, CancellationToken ct) =>
        Results.Ok(await PlanillasInsumosComun.Revisores(general, ctx.InstitucionId!.Value).OrderBy(u => u.Nombre).ThenBy(u => u.Id)
            .Select(u => new RevisorDto(u.Id, u.Nombre)).ToListAsync(ct));

    private static async Task<string?> NombreAsync(Gente360DbContext general, long inst, long? usuario, CancellationToken ct) =>
        usuario is null ? null
            : await general.Usuarios.AsNoTracking().Where(u => u.Id == usuario && u.InstitucionId == inst).Select(u => u.Nombre).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Actualiza (o crea) la configuracion. Si cambia el tipo de institucion y no se envia el mes de aguinaldo, el
    /// paquete institucional PROPONE el del tipo y queda sin validar. Lo enviado explicitamente queda validado.
    /// </summary>
    private static async Task<IResult> ActualizarAsync(CambioConfiguracion cuerpo, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var errores = new Dictionary<string, string[]>();
        TipoInstitucionPublica? tipo = null;
        if (cuerpo.TipoInstitucion is not null)
        {
            if (Enum.GetNames<TipoInstitucionPublica>().Contains(cuerpo.TipoInstitucion, StringComparer.Ordinal))
                tipo = Enum.Parse<TipoInstitucionPublica>(cuerpo.TipoInstitucion);
            else errores["tipoInstitucion"] = ["El tipo debe ser GobiernoCentral, Autonoma, Semiautonoma o Municipalidad."];
        }
        FrecuenciaPago? frecuencia = null;
        if (cuerpo.FrecuenciaPago is not null)
        {
            if (Enum.GetNames<FrecuenciaPago>().Contains(cuerpo.FrecuenciaPago, StringComparer.Ordinal))
                frecuencia = Enum.Parse<FrecuenciaPago>(cuerpo.FrecuenciaPago);
            else errores["frecuenciaPago"] = ["La frecuencia debe ser Semanal, Bisemanal, Quincenal o Mensual."];
        }
        if (cuerpo.AguinaldoMesInicio is { } mes && (mes < 1 || mes > 12))
            errores["aguinaldoMesInicio"] = ["El mes de inicio del aguinaldo debe estar entre 1 y 12."];
        if (cuerpo.RedondeoDecimales is { } dec && (dec < 0 || dec > 2))
            errores["redondeoDecimales"] = ["El redondeo admite de 0 a 2 decimales."];
        if (cuerpo.ResponsableCreditosId is { } resp && !await PlanillasInsumosComun.Revisores(general, inst).AnyAsync(u => u.Id == resp, ct))
            errores["responsableCreditosId"] = ["La persona responsable debe tener acceso confirmado para revisar planilla."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var c = await db.Configuraciones.FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (c is null)
        {
            c = new ConfiguracionPlanilla { InstitucionId = inst };
            db.Configuraciones.Add(c);
        }

        if (cuerpo.AdelantoQuincenal == true && (frecuencia ?? c.FrecuenciaPago) != FrecuenciaPago.Mensual)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["adelantoQuincenal"] = ["El adelanto solo aplica al pago mensual."] });

        var campos = new List<string>();
        if (tipo is { } t && t != c.TipoInstitucion)
        {
            c.TipoInstitucion = t;
            campos.Add("tipoInstitucion");
            if (cuerpo.AguinaldoMesInicio is null)
            {
                // Nuevo tipo: el paquete propone; la institucion debe validarlo.
                c.AguinaldoMesInicio = PaqueteInstitucional.Proponer(t).AguinaldoMesInicio;
                c.AguinaldoValidado = false;
                campos.Add("aguinaldoPropuesto");
            }
        }
        if (cuerpo.AguinaldoMesInicio is { } m)
        {
            c.AguinaldoMesInicio = m;
            c.AguinaldoValidado = true;
            campos.Add("aguinaldoMesInicio");
        }
        if (frecuencia is { } f)
        {
            c.FrecuenciaPago = f;
            campos.Add("frecuenciaPago");
            if (f != FrecuenciaPago.Mensual) c.AdelantoQuincenal = false;
        }
        if (cuerpo.AdelantoQuincenal is { } adelanto)
        {
            c.AdelantoQuincenal = adelanto;
            campos.Add("adelantoQuincenal");
        }
        if (cuerpo.ResponsableCreditosId is { } responsable)
        {
            c.ResponsableCreditosId = responsable;
            campos.Add("responsableCreditosId");
        }
        if (cuerpo.RedondeoDecimales is { } r)
        {
            c.RedondeoDecimales = r;
            campos.Add("redondeoDecimales");
        }
        c.ActualizadoPor = actor;
        c.ActualizadoEn = reloj.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new { mensaje = "Otra persona actualiz\u00f3 la configuraci\u00f3n al mismo tiempo; vuelva a intentarlo." });
        }

        await bitacora.Registrar("configuracion_planilla_actualizada", EntidadConfig, Id(c.Id),
            JsonSerializer.Serialize(new { campos, responsableCreditos = c.ResponsableCreditosId }), ct);
        return Results.Ok(Mapear(c, await NombreAsync(general, inst, c.ResponsableCreditosId, ct)));
    }

    /// <summary>
    /// Lo que falta para operar la planilla. Extensible: cada elemento es (codigo, mensaje, referencia). Parametros
    /// nacionales "sin aprobar para el anio" (anio de IReloj.HoyCR()): de los codigos con alguna fila nacional no
    /// rechazada cuya vigencia toca el anio, mas los tramos obligatorios, se listan los que NO tienen un aprobado que
    /// cubra hoy o que tienen una propuesta pendiente que toca el anio. Conceptos ("concepto"): sin ninguna version aprobada
    /// o con una version propuesta sin resolver. Pluses activos ("plus_sin_concepto", "plus_concepto_no_vigente"): los que hoy
    /// no podrian pagarse. Referencia = codigo del plus.
    /// </summary>
    private static async Task<IResult> PendientesAsync(IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IReloj reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var lista = new List<Pendiente>();

        var c = await db.Configuraciones.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (c?.TipoInstitucion is null)
            lista.Add(new("tipo_institucion", "Defina el tipo de instituci\u00f3n."));
        if (c?.AguinaldoMesInicio is null || !c.AguinaldoValidado)
            lista.Add(new("periodo_aguinaldo", c?.AguinaldoMesInicio is null
                ? "Defina el periodo del aguinaldo."
                : "Valide el periodo del aguinaldo propuesto por el paquete institucional."));
        if (c?.FrecuenciaPago is null)
            lista.Add(new("frecuencia_pago", "Defina la frecuencia de pago."));

        var hoy = reloj.HoyCR();
        var inicio = new DateOnly(hoy.Year, 1, 1);
        var fin = inicio.AddYears(1);
        var filas = await db.ParametrosNacionales.AsNoTracking()
            .Where(x => x.Estado != EstadoPropuesta.Rechazado
                && x.VigenteDesde < fin && (x.VigenteHasta == null || x.VigenteHasta > inicio))
            .Select(x => new { x.Codigo, x.Estado, x.VigenteDesde, x.VigenteHasta })
            .ToListAsync(ct);
        var codigos = filas.Select(x => x.Codigo).Concat(GeneradorNormativaPlanillas.TramosObligatorios)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (var codigo in codigos)
        {
            var delCodigo = filas.Where(x => x.Codigo == codigo).ToList();
            var cubreHoy = delCodigo.Any(x => x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= hoy && (x.VigenteHasta is null || hoy < x.VigenteHasta));
            var pendiente = delCodigo.Any(x => x.Estado == EstadoPropuesta.Propuesto);
            if (!cubreHoy || pendiente)
                lista.Add(new("parametro_nacional",
                    $"El par\u00e1metro nacional {codigo} no est\u00e1 aprobado para {hoy.Year.ToString(CultureInfo.InvariantCulture)}.", codigo));
        }

        // Conceptos sin aprobar: los que NO tienen ninguna version aprobada (no se pueden calcular) o tienen una version
        // propuesta pendiente de resolver. Referencia = codigo del concepto.
        var conceptos = await db.Conceptos.AsNoTracking()
            .Where(x => x.InstitucionId == inst
                && (!x.Versiones.Any(v => v.InstitucionId == inst && v.Estado == EstadoPropuesta.Aprobado)
                    || x.Versiones.Any(v => v.InstitucionId == inst && v.Estado == EstadoPropuesta.Propuesto)))
            .OrderBy(x => x.Codigo)
            .Select(x => new { x.Codigo, Aprobada = x.Versiones.Any(v => v.InstitucionId == inst && v.Estado == EstadoPropuesta.Aprobado) })
            .ToListAsync(ct);
        foreach (var k in conceptos)
            lista.Add(new("concepto", k.Aprobada
                ? $"El concepto {k.Codigo} tiene una versi\u00f3n propuesta sin resolver."
                : $"El concepto {k.Codigo} no tiene ninguna versi\u00f3n aprobada.", k.Codigo));

        // Pluses activos que hoy no se pagarian: sin concepto, o con uno sin version aprobada que rija hoy.
        var pluses = await db.Pluses.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Activo)
            .Where(p => !db.ConceptoVersiones.Any(v => v.InstitucionId == inst && v.ConceptoId == p.ConceptoId
                && v.Estado == EstadoPropuesta.Aprobado && v.VigenteDesde <= hoy && (v.VigenteHasta == null || hoy < v.VigenteHasta)))
            .OrderBy(p => p.Codigo)
            .Select(p => new { p.Codigo, p.ConceptoId })
            .ToListAsync(ct);
        foreach (var p in pluses)
            lista.Add(p.ConceptoId is null
                ? new("plus_sin_concepto", $"El plus {p.Codigo} no tiene un concepto que lo pague.", p.Codigo)
                : new("plus_concepto_no_vigente", $"El concepto que paga el plus {p.Codigo} no tiene una versi\u00f3n aprobada y vigente.", p.Codigo));

        // Despues de las consultas de planilla (una conexion a la vez): esquema public.
        if (c?.ResponsableCreditosId is not { } encargado)
            lista.Add(new("responsable_creditos", "Designe a la persona responsable de validar los cr\u00e9ditos fiscales."));
        else if (!await PlanillasInsumosComun.Revisores(general, inst).AnyAsync(u => u.Id == encargado, ct))
            lista.Add(new("responsable_creditos", "La persona responsable de los cr\u00e9ditos fiscales ya no puede revisar planilla; designe a otra."));

        // Custodias vigentes en el esquema public.
        var custodios = await general.CustodiosAcceso.AsNoTracking()
            .CountAsync(x => x.InstitucionId == inst && x.Recurso == RecursosReservados.Planilla && x.RetiradoEn == null, ct);
        if (custodios < CustodiosMinimos)
            lista.Add(new("custodios", $"Se requieren al menos {CustodiosMinimos} personas custodias vigentes."));

        return Results.Ok(lista);
    }

    // ---------------------------------------------------------------- valores vigentes

    /// <summary>
    /// Valor que rige en <c>fecha</c> (por omision hoy en CR) para cada codigo con un nacional aprobado que la cubre o una
    /// excepcion APROBADA de esta institucion que la cubre. Equivale a IParametrosLegales.VigenteParaAsync por codigo,
    /// resuelto en lote: la excepcion prevalece sobre el nacional; las propuestas pendientes o rechazadas no cuentan.
    /// Son parametros legales (no datos salariales) y es solo lectura: sin bitacora. Consultas secuenciales sobre el mismo
    /// contexto, sin transaccion (una conexion a la vez).
    /// </summary>
    private static async Task<IResult> VigentesAsync(DateOnly? fecha, IContextoInstitucion ctx, PlanillasDbContext db, IReloj reloj,
        CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var dia = fecha ?? reloj.HoyCR();
        // [desde, hasta): el dia hasta ya pertenece a la vigencia siguiente.
        var nacionales = await db.ParametrosNacionales.AsNoTracking()
            .Where(x => x.Estado == EstadoPropuesta.Aprobado && x.VigenteDesde <= dia && (x.VigenteHasta == null || dia < x.VigenteHasta))
            .ToListAsync(ct);
        var excepciones = await db.ParametrosInstitucion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Aprobado
                && x.VigenteDesde <= dia && (x.VigenteHasta == null || dia < x.VigenteHasta))
            .ToListAsync(ct);
        var historia = await ParametrosLegales.NacionalesAprobadosAsync(db,
            excepciones.Select(x => x.Codigo).Distinct(StringComparer.Ordinal).ToList(), ct);

        var porCodigo = new SortedDictionary<string, VigenteDto>(StringComparer.Ordinal);
        foreach (var n in nacionales.OrderBy(x => x.VigenteDesde))
            porCodigo[n.Codigo] = Vigente(n.Codigo, n.Tipo, n.ValorJson, OrigenParametro.Nacional, n.VigenteDesde, n.VigenteHasta, n.Norma, false);
        foreach (var e in excepciones.OrderBy(x => x.VigenteDesde))
            porCodigo[e.Codigo] = Vigente(e.Codigo, e.Tipo, e.ValorJson, OrigenParametro.Institucion, e.VigenteDesde, e.VigenteHasta, e.Norma,
                e.RequiereRevision(historia.GetValueOrDefault(e.Codigo, [])));
        return Results.Ok(porCodigo.Values);
    }

    private static VigenteDto Vigente(string codigo, TipoParametro tipo, string valorJson, OrigenParametro origen, DateOnly desde,
        DateOnly? hasta, string norma, bool revision)
    {
        using var doc = JsonDocument.Parse(valorJson);
        return new VigenteDto(codigo, tipo.ToString(), doc.RootElement.Clone(), origen.ToString(), desde, hasta, norma, revision);
    }

    // ---------------------------------------------------------------- excepciones

    private static async Task<IResult> ListarAsync(string? codigo, IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var q = db.ParametrosInstitucion.AsNoTracking().Where(x => x.InstitucionId == inst);
        if (!string.IsNullOrWhiteSpace(codigo)) q = q.Where(x => x.Codigo == codigo.Trim());
        var lista = await q.OrderBy(x => x.Codigo).ThenBy(x => x.VigenteDesde).ThenBy(x => x.Id).ToListAsync(ct);
        var nacionales = await ParametrosLegales.NacionalesAprobadosAsync(db,
            lista.Where(x => x.Estado == EstadoPropuesta.Aprobado).Select(x => x.Codigo).Distinct().ToList(), ct);
        return Results.Ok(lista.Select(x => Mapear(x, nacionales)));
    }

    private static async Task<IResult> ProponerAsync(PlanillasNormativaEndpoints.PropuestaParametro cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var errores = new Dictionary<string, string[]>();
        var v = PlanillasNormativaEndpoints.Validar(cuerpo, "", errores);
        if (v is null) return Results.ValidationProblem(errores);

        // Si el codigo existe a nivel nacional, la excepcion debe tener la misma forma de valor.
        var tiposNacionales = await db.ParametrosNacionales.AsNoTracking()
            .Where(x => x.Codigo == v.Codigo && x.Estado != EstadoPropuesta.Rechazado)
            .Select(x => x.Tipo).Distinct().ToListAsync(ct);
        if (tiposNacionales.Count > 0 && !tiposNacionales.Contains(v.Tipo))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["tipo"] = ["El tipo no coincide con el del par\u00e1metro nacional del mismo c\u00f3digo."],
            });

        var p = new ParametroInstitucion
        {
            InstitucionId = inst,
            Codigo = v.Codigo,
            Tipo = v.Tipo,
            ValorJson = v.ValorJson,
            VigenteDesde = v.VigenteDesde,
            VigenteHasta = v.VigenteHasta,
            Norma = v.Norma,
            Estado = EstadoPropuesta.Propuesto,
            PropuestoPor = actor,
            PropuestoEn = reloj.GetUtcNow(),
        };
        db.ParametrosInstitucion.Add(p);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { mensaje = "Ya existe una propuesta pendiente o aprobada de ese c\u00f3digo con la misma fecha de inicio." });
        }

        await bitacora.Registrar("parametro_institucion_propuesto", EntidadExcepcion, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo }), ct);
        return Results.Created($"/planillas/parametros/{p.Id}", Mapear(p, SinNacionales));
    }

    /// <summary>
    /// Aprueba una excepcion con la misma guarda que los parametros nacionales: fila de ESTA institucion bloqueada FOR
    /// UPDATE y aun Propuesto (409 si no), revalidacion del valor guardado (422), cierre de la vigencia abierta anterior
    /// del mismo codigo en la institucion y luego aprobacion. 23P01/23514 responden 409 sin cambiar nada.
    /// </summary>
    private static async Task<IResult> AprobarAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var invalida = Resoluble(await db.ParametrosInstitucion.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct), actor);
        if (invalida is not null) return invalida;

        ParametroInstitucion p;
        long? cerrado = null;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, inst, ct);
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

            var abierta = await db.ParametrosInstitucion
                .Where(x => x.InstitucionId == inst && x.Codigo == p.Codigo && x.Estado == EstadoPropuesta.Aprobado
                    && x.VigenteHasta == null && x.VigenteDesde < p.VigenteDesde)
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
                mensaje = "La vigencia se traslapa con otra excepci\u00f3n aprobada del mismo c\u00f3digo o incumple una regla; no se aprob\u00f3 nada.",
            });
        }

        await bitacora.Registrar("parametro_institucion_aprobado", EntidadExcepcion, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo, vigenciaCerrada = cerrado }), ct);
        return Results.Ok(Mapear(p, SinNacionales));
    }

    private static async Task<IResult> RechazarAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var invalida = Resoluble(await db.ParametrosInstitucion.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct), actor);
        if (invalida is not null) return invalida;

        ParametroInstitucion p;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearPropuestaAsync(db, id, inst, ct);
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

        await bitacora.Registrar("parametro_institucion_rechazado", EntidadExcepcion, Id(p.Id),
            JsonSerializer.Serialize(new { codigo = p.Codigo }), ct);
        return Results.Ok(Mapear(p, SinNacionales));
    }

    private static async Task<ParametroInstitucion?> BloquearPropuestaAsync(PlanillasDbContext db, long id, long inst, CancellationToken ct) =>
        (await db.ParametrosInstitucion
            .FromSql($"SELECT * FROM planilla.parametro_institucion WHERE id = {id} AND institucion_id = {inst} AND estado = 'Propuesto' FOR UPDATE")
            .AsTracking().ToListAsync(ct)).SingleOrDefault();

    private static IResult YaResuelta() => Results.Conflict(new { mensaje = "La propuesta ya fue resuelta." });

    /// <summary>404 si no existe en esta institucion, 409 si ya no esta pendiente, 403 si quien resuelve es quien propuso.</summary>
    private static IResult? Resoluble(ParametroInstitucion? p, long actor)
    {
        if (p is null) return Results.NotFound();
        if (p.Estado != EstadoPropuesta.Propuesto)
            return Results.Conflict(new { mensaje = "La propuesta ya fue resuelta." });
        if (p.PropuestoPor == actor)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                detail: "Quien propone una excepci\u00f3n no puede aprobarla ni rechazarla: debe resolverla otra persona.");
        return null;
    }

    private static ConfiguracionDto Mapear(ConfiguracionPlanilla? c, string? responsable) =>
        c is null
            ? new ConfiguracionDto(null, null, false, null, null, false, null, null)
            : new ConfiguracionDto(c.TipoInstitucion?.ToString(), c.AguinaldoMesInicio, c.AguinaldoValidado,
                c.FrecuenciaPago?.ToString(), c.RedondeoDecimales, c.AdelantoQuincenal, c.ResponsableCreditosId, responsable);

    private static ExcepcionDto Mapear(ParametroInstitucion p,
        IReadOnlyDictionary<string, List<(DateOnly Desde, DateOnly? Hasta, DateTimeOffset? AprobadoEn)>> nacionales)
    {
        using var doc = JsonDocument.Parse(p.ValorJson);
        return new ExcepcionDto(p.Id, p.Codigo, p.Tipo.ToString(), doc.RootElement.Clone(), p.VigenteDesde, p.VigenteHasta,
            p.Norma, p.Estado.ToString(), p.PropuestoPor, p.PropuestoEn, p.ResueltoPor, p.ResueltoEn,
            p.RequiereRevision(nacionales.GetValueOrDefault(p.Codigo, [])));
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
