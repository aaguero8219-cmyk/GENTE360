using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Rebajos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Gente360.Api.Endpoints.PlanillasInsumosComun;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Personas de planilla (HU-PLA-08) y revision de insumos (HU-PLA-10 y 11). Dentro del grupo /planillas: consulta con
/// planilla.ver, propone el esquema planilla.calcular y resuelve planilla.revisar. Quien propone no resuelve y nadie resuelve
/// lo propio (tambien lo impide la BD). Los creditos los resuelve la persona RESPONSABLE designada en la configuracion; los de
/// ella misma, cualquier otra con planilla.revisar. La cuenta se aprueba escribiendola otra vez desde el documento de respaldo: el
/// servidor compara y la pantalla nunca la muestra completa.
/// </summary>
public static class PlanillasPersonasEndpoints
{
    public sealed record PersonaFila(long Id, string Nombre, string Identificacion, string? Esquema, bool TieneCuenta, int Creditos, int Pendientes);

    public sealed record PaginaPersonas(int Total, int Pagina, IReadOnlyList<PersonaFila> Personas);

    /// <param name="EsquemaSugerido">Segun el tipo de la categoria salarial de la plaza; null si no se conoce.</param>
    public sealed record PersonaDetalle(long Id, string Nombre, string Identificacion, string? Puesto, string? Plaza, string? EsquemaSugerido,
        IReadOnlyList<PerfilDto> Perfiles, IReadOnlyList<CuentaDto> Cuentas, IReadOnlyList<CreditoDto> Creditos);

    public sealed record AltaPerfil(string? Esquema, string? Respaldo, DateOnly? VigenteDesde);

    /// <summary>Insumo por resolver. <c>Impedimento</c>: por que quien consulta no puede resolverlo; null = puede.</summary>
    public sealed record PorRevisar(string Tipo, long Id, long PersonaId, string Persona, string Detalle, string Respaldo, DateOnly VigenteDesde,
        DateTimeOffset PropuestoEn, string? Impedimento, IReadOnlyList<string> Alertas);

    /// <param name="PropuestoEn">Version que la persona vio: si la propuesta cambio despues, no se resuelve.</param>
    /// <param name="Iban">Solo cuentas: el IBAN copiado del documento de respaldo.</param>
    public sealed record Aprobacion(DateTimeOffset? PropuestoEn, string? Iban);

    public sealed record Rechazo(DateTimeOffset? PropuestoEn, string? Motivo);

    private const int TamanoPagina = 50;

    public static void MapPlanillasPersonas(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/personas", ListarAsync);
        planillas.MapGet("/personas/{id:long}", ObtenerAsync);
        planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular").MapPost("/personas/{id:long}/perfiles", ProponerPerfilAsync);

        var revisar = planillas.MapGroup("/revision").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapGet("/", PorRevisarAsync);
        Resolucion<PerfilPago>(revisar, "perfil", "perfil_pago");
        Resolucion<CuentaPago>(revisar, "cuenta", "cuenta_pago");
        Resolucion<CreditoFiscal>(revisar, "credito", "credito_fiscal");
        Resolucion<ComponentePersona>(revisar, "componente", "componente_persona");
        Resolucion<RebajoPersona>(revisar, "rebajo", "rebajo_persona");
    }

    // ---------------------------------------------------------------- consulta

    private static async Task<IResult> ListarAsync(string? q, int? pagina, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IReloj dia, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var consulta = general.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Estado == EstadoPersona.Activo);
        foreach (var palabra in (q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5))
        {
            var patron = "%" + palabra.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            consulta = consulta.Where(p => EF.Functions.ILike(p.Nombre + " " + p.PrimerApellido + " " + (p.SegundoApellido ?? "") + " " + p.NumeroIdentificacion, patron));
        }
        var total = await consulta.CountAsync(ct);
        var n = Math.Max(1, pagina ?? 1);
        var personas = await consulta.OrderBy(p => p.PrimerApellido).ThenBy(p => p.SegundoApellido).ThenBy(p => p.Nombre).ThenBy(p => p.Id)
            .Skip((n - 1) * TamanoPagina).Take(TamanoPagina).ToListAsync(ct);

        var ids = personas.Select(p => p.Id).ToList();
        var perfiles = await Vivos(db.PerfilesPago, inst, ids).ToListAsync(ct);
        // Sin traer el IBAN cifrado: para la lista basta saber si hay cuenta.
        var cuentas = await Vivos(db.CuentasPago, inst, ids)
            .Select(x => new CuentaPago { PersonaId = x.PersonaId, Estado = x.Estado, VigenteDesde = x.VigenteDesde, VigenteHasta = x.VigenteHasta }).ToListAsync(ct);
        var creditos = await Vivos(db.CreditosFiscales, inst, ids).ToListAsync(ct);
        var hoy = dia.HoyCR();

        return Results.Ok(new PaginaPersonas(total, n, personas.Select(p =>
        {
            var suyos = new IEnumerable<InsumoPropuesto>[] { perfiles, cuentas, creditos }.SelectMany(x => x).Where(x => x.PersonaId == p.Id).ToList();
            return new PersonaFila(p.Id, NombreCompleto(p), p.NumeroIdentificacion,
                perfiles.FirstOrDefault(x => x.PersonaId == p.Id && Rige(x, hoy))?.Esquema.ToString(),
                cuentas.Any(x => x.PersonaId == p.Id && Rige(x, hoy)),
                creditos.Count(x => x.PersonaId == p.Id && Rige(x, hoy)),
                suyos.Count(x => x.Estado == EstadoPropuesta.Propuesto));
        }).ToList()));
    }

    private static IQueryable<T> Vivos<T>(DbSet<T> tabla, long inst, IReadOnlyCollection<long> personas) where T : InsumoPropuesto =>
        // Anulado solo existe en perfil_pago (reversion de un traslado; nunca rigio). En cuentas y creditos el filtro no tiene efecto:
        // sus CHECK de estado no admiten Anulado.
        tabla.AsNoTracking().Where(x => x.InstitucionId == inst && personas.Contains(x.PersonaId)
            && x.Estado != EstadoPropuesta.Rechazado && x.Estado != EstadoPropuesta.Anulado);

    private static async Task<IResult> ObtenerAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, IReloj dia, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var p = await general.Personas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (p is null) return Results.NotFound();
        var hoy = dia.HoyCR();
        var nomb = await general.Nombramientos.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == id && x.VigenciaDesde <= hoy && (x.VigenciaHasta == null || hoy < x.VigenciaHasta))
            .FirstOrDefaultAsync(ct);
        var plaza = nomb?.PlazaId is { } pid
            ? await general.Plazas.AsNoTracking().Where(x => x.Id == pid && x.InstitucionId == inst).Select(x => new { x.Numero, x.CategoriaSalarialId }).FirstOrDefaultAsync(ct)
            : null;
        TipoCategoriaSalarial? tipo = plaza?.CategoriaSalarialId is { } cid
            ? await general.CategoriasSalariales.AsNoTracking().Where(x => x.Id == cid && x.InstitucionId == inst).Select(x => (TipoCategoriaSalarial?)x.Tipo).FirstOrDefaultAsync(ct)
            : null;
        var dependientes = await DependientesAsync(general, inst, [id], ct);

        async Task<List<T>> Suyos<T>(DbSet<T> tabla) where T : InsumoPropuesto =>
            await tabla.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderByDescending(x => x.Id).ToListAsync(ct);
        var perfiles = await Suyos(db.PerfilesPago);
        var cuentas = await Suyos(db.CuentasPago);
        var creditos = await Suyos(db.CreditosFiscales);
        return Results.Ok(new PersonaDetalle(p.Id, NombreCompleto(p), p.NumeroIdentificacion, nomb?.Puesto, plaza?.Numero,
            tipo is null ? null : (tipo == TipoCategoriaSalarial.Global ? EsquemaSalarial.Global : EsquemaSalarial.Compuesto).ToString(),
            perfiles.Select(Mapear).ToList(), cuentas.Select(Mapear).ToList(), creditos.Select(x => Mapear(x, dependientes)).ToList()));
    }

    // ---------------------------------------------------------------- esquema salarial

    private static async Task<IResult> ProponerPerfilAsync(long id, AltaPerfil cuerpo, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (!await general.Personas.AsNoTracking().AnyAsync(x => x.Id == id && x.InstitucionId == inst, ct)) return Results.NotFound();

        var errores = new Dictionary<string, string[]>();
        EsquemaSalarial esquema = default;
        if (cuerpo.Esquema is null || !Enum.GetNames<EsquemaSalarial>().Contains(cuerpo.Esquema, StringComparer.Ordinal))
            errores["esquema"] = ["El esquema debe ser Compuesto o Global."];
        else esquema = Enum.Parse<EsquemaSalarial>(cuerpo.Esquema);
        var respaldo = ValidarRespaldo(cuerpo.Respaldo, errores);
        if (cuerpo.VigenteDesde is null) errores["vigenteDesde"] = ["Indique desde cu\u00e1ndo rige."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var x = new PerfilPago
        {
            InstitucionId = inst, PersonaId = id, Esquema = esquema, Respaldo = respaldo!, VigenteDesde = cuerpo.VigenteDesde!.Value,
            PropuestoPor = actor, PropuestoEn = reloj.GetUtcNow(),
        };
        db.PerfilesPago.Add(x);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new { mensaje = "La persona ya tiene un esquema propuesto; resu\u00e9lvalo antes de proponer otro." });
        }
        await RegistrarAsync(bitacora, "planilla_perfil_propuesta", x, ct);
        return Results.Created($"/planillas/personas/{id}", Mapear(x));
    }

    // ---------------------------------------------------------------- revision

    private static async Task<IResult> PorRevisarAsync(HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IProtectorCuentas protector, IReloj dia, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var hoy = dia.HoyCR();

        async Task<List<T>> Pendientes<T>(DbSet<T> tabla) where T : InsumoPropuesto =>
            await tabla.AsNoTracking().Where(x => x.InstitucionId == inst && x.Estado == EstadoPropuesta.Propuesto).ToListAsync(ct);
        var perfiles = await Pendientes(db.PerfilesPago);
        var cuentas = await Pendientes(db.CuentasPago);
        var creditos = await Pendientes(db.CreditosFiscales);
        var componentes = await Pendientes(db.ComponentesPersona);
        // Las rebajas de un lote se resuelven con el lote (una sola fila); las propuestas a mano, una por una.
        var rebajos = (await Pendientes(db.RebajosPersona)).Where(x => x.LoteId is null).ToList();
        var lotes = await db.LotesRebajos.AsNoTracking().Where(l => l.InstitucionId == inst && l.Estado == EstadoLote.Cargado).ToListAsync(ct);
        var conceptosRebajo = rebajos.Select(x => x.ConceptoId).Distinct().ToList();
        var codigosRebajo = conceptosRebajo.Count == 0 ? new Dictionary<long, string>() : await db.Conceptos.AsNoTracking()
            .Where(c => c.InstitucionId == inst && conceptosRebajo.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Codigo, ct);
        var plusIds = componentes.Select(x => x.PlusId).Distinct().ToList();
        var codigosPlus = plusIds.Count == 0 ? new Dictionary<long, string>() : await db.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst && plusIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Codigo, ct);

        // Dependientes declarados tambien por otra persona (propuestos o vigentes).
        var identificaciones = creditos.Select(x => x.DependienteIdentificacion).Distinct().ToList();
        var otros = identificaciones.Count == 0 ? [] : await db.CreditosFiscales.AsNoTracking()
            .Where(x => x.InstitucionId == inst && identificaciones.Contains(x.DependienteIdentificacion) && x.Estado != EstadoPropuesta.Rechazado
                && (x.VigenteHasta == null || x.VigenteHasta > hoy)).ToListAsync(ct);

        // Cuentas repetidas: se comparan descifradas en memoria; el resultado solo dice que se repite.
        var repetidas = new HashSet<long>();
        if (cuentas.Count > 0)
        {
            var vivas = await db.CuentasPago.AsNoTracking()
                .Where(x => x.InstitucionId == inst && x.Estado != EstadoPropuesta.Rechazado && (x.VigenteHasta == null || x.VigenteHasta > hoy)).ToListAsync(ct);
            var claras = vivas.Select(x => (x.PersonaId, Iban: protector.Descifrar(x.IbanCifrado))).Where(x => x.Iban is not null).ToList();
            foreach (var c in cuentas)
                if (protector.Descifrar(c.IbanCifrado) is { } iban && claras.Any(x => x.PersonaId != c.PersonaId && x.Iban == iban))
                    repetidas.Add(c.Id);
        }

        var todos = new IEnumerable<InsumoPropuesto>[] { perfiles, cuentas, creditos, otros, componentes, rebajos }.SelectMany(x => x).Select(x => x.PersonaId).Distinct().ToList();
        var nombres = (await general.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && todos.Contains(p.Id)).ToListAsync(ct))
            .ToDictionary(p => p.Id, NombreCompleto);
        var dependientes = await DependientesAsync(general, inst, creditos.Select(x => x.PersonaId).Distinct().ToList(), ct);

        var responsable = await ResponsableAsync(db, general, inst, ct);

        string? Impedimento(InsumoPropuesto x) =>
            x.PropuestoPor == actor.Id || x.PersonaId == actor.PersonaId ? "Usted la propuso o es sobre sus datos: la resuelve otra persona."
                : x is CreditoFiscal ? ImpedimentoCredito(x, actor.Id, responsable) : null;

        PorRevisar Fila(string tipo, InsumoPropuesto x, string detalle, params string?[] alertas) =>
            new(tipo, x.Id, x.PersonaId, nombres.GetValueOrDefault(x.PersonaId, ""), detalle, x.Respaldo, x.VigenteDesde, x.PropuestoEn,
                Impedimento(x), alertas.Where(a => a is not null).Select(a => a!).ToList());

        var filas = perfiles.Select(x => Fila("perfil", x, $"Salario {x.Esquema.ToString().ToLowerInvariant()}"))
            .Concat(cuentas.Select(x => Fila("cuenta", x, $"Cuenta terminada en {x.Ultimos4}", repetidas.Contains(x.Id) ? "Otra persona ya usa esta misma cuenta." : null)))
            .Concat(creditos.Select(x =>
            {
                var dto = Mapear(x, dependientes);
                var duplicado = otros.FirstOrDefault(o => o.PersonaId != x.PersonaId && o.DependienteIdentificacion == x.DependienteIdentificacion);
                return Fila("credito", x, $"{(x.Tipo == TipoCreditoFiscal.Hijo ? "Hijo o hija" : "C\u00f3nyuge")}: {dto.Dependiente ?? "sin registro en el expediente"}",
                    dto.Dependiente is null ? "La persona ya no tiene registrado a este dependiente." : null,
                    duplicado is null ? null : $"Tambi\u00e9n lo declar\u00f3 {nombres.GetValueOrDefault(duplicado.PersonaId, "otra persona")}.");
            }))
            .Concat(componentes.Select(x => Fila("componente", x,
                $"Plus {codigosPlus.GetValueOrDefault(x.PlusId, "")}: {Cifras(x.Cantidad)}" + (x.Monto is { } monto ? $", monto {Cifras(monto)}" : ""))))
            // Sin montos: el detalle de una rebaja nombra el concepto y la forma, nada mas.
            .Concat(rebajos.Select(x => Fila("rebajo", x, $"Rebaja {codigosRebajo.GetValueOrDefault(x.ConceptoId, "")} ({x.Forma})")))
            .Concat(lotes.Select(l => new PorRevisar("lote_rebajos", l.Id, 0, l.NombreArchivo, $"Lote de rebajas: {l.FilasValidas} v\u00e1lidas, {l.FilasError} con error",
                "", DateOnly.FromDateTime(l.CargadoEn.UtcDateTime), l.CargadoEn, l.CargadoPor == actor.Id ? "Usted carg\u00f3 el lote: lo resuelve otra persona." : null, [])));
        return Results.Ok(filas.OrderBy(x => x.PropuestoEn).ToList());
    }

    private static async Task<Usuario?> ResponsableAsync(PlanillasDbContext db, Gente360DbContext general, long inst, CancellationToken ct)
    {
        var id = await db.Configuraciones.AsNoTracking().Where(x => x.InstitucionId == inst).Select(x => x.ResponsableCreditosId).FirstOrDefaultAsync(ct);
        return id is null ? null : await general.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.InstitucionId == inst, ct);
    }

    /// <summary>El responsable no puede validar los suyos: esos quedan para otra persona con planilla.revisar.</summary>
    private static string? ImpedimentoCredito(InsumoPropuesto x, long actor, Usuario? responsable) =>
        responsable is null ? "Falta designar en la configuraci\u00f3n a la persona responsable de validar los cr\u00e9ditos fiscales."
        : responsable.Id == actor || (responsable.PersonaId is { } p && p == x.PersonaId) ? null
        : $"La valida {responsable.Nombre}, responsable de los cr\u00e9ditos fiscales.";

    private static void Resolucion<T>(RouteGroupBuilder g, string tipo, string tabla) where T : InsumoPropuesto
    {
        g.MapPost($"/{tipo}/{{id:long}}/aprobar", (long id, Aprobacion cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
            IProtectorCuentas protector, IBitacoraServicio bitacora, IReloj dia, TimeProvider reloj, CancellationToken ct) =>
            ResolverAsync<T>(true, tipo, tabla, id, cuerpo.PropuestoEn, cuerpo.Iban, null, http, ctx, db, general, protector, bitacora, dia, reloj, ct));
        g.MapPost($"/{tipo}/{{id:long}}/rechazar", (long id, Rechazo cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
            IProtectorCuentas protector, IBitacoraServicio bitacora, IReloj dia, TimeProvider reloj, CancellationToken ct) =>
            ResolverAsync<T>(false, tipo, tabla, id, cuerpo.PropuestoEn, null, cuerpo.Motivo, http, ctx, db, general, protector, bitacora, dia, reloj, ct));
    }

    private static async Task<IResult> ResolverAsync<T>(bool aprobar, string tipo, string tabla, long id, DateTimeOffset? propuestoEn, string? iban, string? motivo,
        HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, IProtectorCuentas protector, IBitacoraServicio bitacora, IReloj dia,
        TimeProvider reloj, CancellationToken ct) where T : InsumoPropuesto
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (propuestoEn is null) return Error("propuestoEn", "Indique la versi\u00f3n que revis\u00f3.");
        var texto = motivo?.Trim() ?? "";
        if (!aprobar && texto.Length is 0 or > 500) return Error("motivo", "El motivo del rechazo es obligatorio (m\u00e1ximo 500 caracteres).");

        var responsable = typeof(T) == typeof(CreditoFiscal) ? await ResponsableAsync(db, general, inst, ct) : null;

        T x;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // El nombre de la tabla es una constante de este archivo; los valores van como parametros.
            var fila = (await db.Set<T>().FromSqlRaw($"SELECT * FROM planilla.{tabla} WHERE id = {{0}} AND institucion_id = {{1}} FOR UPDATE", id, inst)
                .AsTracking().ToListAsync(ct)).SingleOrDefault();
            if (fila is null) return Results.NotFound();
            x = fila;
            // Las filas de un lote se resuelven solo con el lote.
            if (x is RebajoPersona { LoteId: not null })
                return Results.Conflict(new { codigo = "rebajo_de_lote", mensaje = "La rebaja pertenece a un lote: se aprueba o rechaza con todo el lote." });
            if (x.Estado != EstadoPropuesta.Propuesto) return Results.Conflict(new { mensaje = "La solicitud ya fue resuelta." });
            if (x.PropuestoPor == actor.Id)
                return Prohibido("misma_persona", "Debe resolverla otra persona: usted la propuso.");
            if (x.PersonaId == actor.PersonaId)
                return Prohibido("datos_propios", "Debe resolverla otra persona: es sobre sus propios datos.");
            if (x is CreditoFiscal && ImpedimentoCredito(x, actor.Id, responsable) is { } impedimento)
                return responsable is null ? Results.Conflict(new { mensaje = impedimento })
                    : Results.Problem(statusCode: StatusCodes.Status403Forbidden, detail: impedimento);
            if (x.PropuestoEn != propuestoEn)
                return Results.Conflict(new { mensaje = "La solicitud cambi\u00f3 despu\u00e9s de que usted la abri\u00f3; rev\u00edsela otra vez." });

            if (aprobar)
            {
                if (x is CuentaPago cuenta)
                {
                    if (protector.Descifrar(cuenta.IbanCifrado) is not { } registrada)
                        return Results.Conflict(new { mensaje = "La cuenta no se puede leer; rech\u00e1cela y pida que la registren de nuevo." });
                    if (Iban.Normalizar(iban) != registrada)
                        return Error("iban", "La cuenta no coincide con la que registr\u00f3 la persona. Comp\u00e1rela con el documento de respaldo.");
                }
                if (x is ComponentePersona componente)
                {
                    // Regla del salario global en los dos ordenes; el bloqueo por persona evita que un perfil Global se apruebe a la vez.
                    await ReglaSalarioGlobal.BloquearPersonaAsync(db, inst, x.PersonaId, ct);
                    var plus = await db.Pluses.AsNoTracking().FirstOrDefaultAsync(p => p.Id == componente.PlusId && p.InstitucionId == inst, ct);
                    // El plus pudo quedar inactivo o sin concepto despues de proponerlo.
                    if (plus is not { Activo: true, ConceptoId: { } conceptoId }) return PlanillasComponentesEndpoints.PlusSinConcepto();
                    if (await ReglaSalarioGlobal.ChocaConGlobalAsync(db, inst, x.PersonaId, conceptoId, x.VigenteDesde, x.VigenteHasta, ct))
                        return PlanillasComponentesEndpoints.ExcluidoGlobal();
                }
                if (x is PerfilPago { Esquema: EsquemaSalarial.Global })
                {
                    await ReglaSalarioGlobal.BloquearPersonaAsync(db, inst, x.PersonaId, ct);
                    if (await ReglaSalarioGlobal.HayComponentesExcluidosAsync(db, inst, x.PersonaId, x.VigenteDesde, ct))
                        return Results.Conflict(new
                        {
                            codigo = "componentes_excluidos",
                            mensaje = "La persona tiene pluses vigentes que el salario global no admite; ci\u00e9rrelos antes de aprobar este esquema.",
                        });
                }
                // Solo el esquema y la cuenta son uno a la vez: la nueva sustituye a la vigente. Los creditos y los pluses
                // reconocidos conviven; aprobar uno nunca cierra otro.
                if (x is PerfilPago or CuentaPago)
                {
                    // La cuenta rige desde que se aprueba.
                    var abierta = await db.Set<T>().Where(o => o.InstitucionId == inst && o.PersonaId == x.PersonaId && o.Estado == EstadoPropuesta.Aprobado
                        && o.VigenteHasta == null).FirstOrDefaultAsync(ct);
                    if (x is CuentaPago)
                    {
                        x.VigenteDesde = dia.HoyCR();
                        if (abierta is not null && abierta.VigenteDesde >= x.VigenteDesde) x.VigenteDesde = abierta.VigenteDesde.AddDays(1);
                    }
                    if (abierta is not null && abierta.VigenteDesde < x.VigenteDesde)
                    {
                        abierta.VigenteHasta = x.VigenteDesde;
                        await db.SaveChangesAsync(ct);
                    }
                }
                // El total de anualidades que envia el expediente sustituye al anterior del mismo plus.
                if (x is ComponentePersona nuevoTotal && nuevoTotal.Respaldo.StartsWith(AnualidadesPlanilla.Prefijo, StringComparison.Ordinal))
                {
                    var anterior = await db.ComponentesPersona.AsTracking().FirstOrDefaultAsync(o => o.InstitucionId == inst && o.PersonaId == x.PersonaId
                        && o.PlusId == nuevoTotal.PlusId && o.Estado == EstadoPropuesta.Aprobado && o.VigenteHasta == null, ct);
                    if (anterior is not null && anterior.VigenteDesde < x.VigenteDesde)
                    {
                        anterior.VigenteHasta = x.VigenteDesde;
                        await db.SaveChangesAsync(ct);
                    }
                }
                x.Estado = EstadoPropuesta.Aprobado;
            }
            else
            {
                x.Estado = EstadoPropuesta.Rechazado;
                x.MotivoRechazo = texto;
            }
            x.ResueltoPor = actor.Id;
            x.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            // Dos componentes aprobados del mismo plus no se traslapan (EXCLUDE ex_componente_persona_sin_solape).
            if (typeof(T) == typeof(ComponentePersona) && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
                return Results.Conflict(new
                {
                    codigo = "componente_traslapado",
                    mensaje = "La persona ya tiene este plus aprobado en una vigencia que se traslapa; ci\u00e9rrelo antes de aprobar este. No se cambi\u00f3 nada.",
                });
            return Results.Conflict(new { mensaje = "La vigencia se traslapa con otro registro aprobado de la persona; no se cambi\u00f3 nada." });
        }

        await RegistrarAsync(bitacora, AccionResolucion(tipo, aprobar), x, ct);
        return Results.NoContent();
    }

    // Literales completos (no interpolados): GeneradorEventos dispara avisos por el nombre exacto de la accion y
    // GeneradorVocabularioTests comprueba que cada accion del mapa se emita como literal en el backend.
    private static string AccionResolucion(string tipo, bool aprobar) => (tipo, aprobar) switch
    {
        ("perfil", true) => "planilla_perfil_aprobada",
        ("perfil", false) => "planilla_perfil_rechazada",
        ("cuenta", true) => "planilla_cuenta_aprobada",
        ("cuenta", false) => "planilla_cuenta_rechazada",
        ("credito", true) => "planilla_credito_aprobada",
        ("credito", false) => "planilla_credito_rechazada",
        ("componente", true) => "planilla_componente_aprobada",
        ("componente", false) => "planilla_componente_rechazada",
        ("rebajo", true) => "rebajo_aprobado",
        ("rebajo", false) => "rebajo_rechazado",
        _ => throw new ArgumentOutOfRangeException(nameof(tipo), tipo, "Tipo de insumo sin accion de bitacora."),
    };

    private static string NombreCompleto(Persona p) => string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
}
