using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Rebajos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Rebajos;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Gente360.Api.Endpoints.PlanillasInsumosComun;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Rebajas de la persona (pension, embargos y voluntarias, Inc 35): se consultan con planilla.ver, se proponen a mano o por archivo y
/// se cierran con planilla.calcular; aprobar y rechazar (una rebaja, o un lote completo) lo hace OTRA persona con planilla.revisar.
/// Montos y tasas viajan como texto con punto decimal. La bitacora lleva solo ids, nunca montos; los errores de un lote llevan un
/// codigo, nunca un monto.
/// </summary>
public static class PlanillasRebajosEndpoints
{
    public sealed record AltaRebajo(long? ConceptoId, string? Forma, string? Monto, string? Tasa, string? SaldoInicial, string? BeneficiarioNombre,
        string? BeneficiarioIdentificacion, string? Referencia, DateOnly? RecibidoEn, string? Respaldo, DateOnly? VigenteDesde, DateOnly? VigenteHasta);

    public sealed record CierreRebajo(DateOnly? Hasta);

    public sealed record ResolucionLote(string? Motivo);

    public sealed record RebajoDto(long Id, long ConceptoId, string CodigoConcepto, string? Clase, string Forma, string? Monto, string? Tasa, string? SaldoInicial,
        string BeneficiarioNombre, string BeneficiarioIdentificacion, string? Referencia, DateOnly RecibidoEn, string Respaldo, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo, long? LoteId);

    /// <summary>Rebaja de un lote con la persona a la que se descuenta: lo que quien revisa necesita para aprobar el lote (spec 8.4).</summary>
    public sealed record RebajoLoteDto(long Id, long ConceptoId, string CodigoConcepto, string? Clase, string Forma, string? Monto, string? Tasa, string? SaldoInicial,
        string BeneficiarioNombre, string BeneficiarioIdentificacion, string? Referencia, DateOnly RecibidoEn, string Respaldo, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo, long? LoteId,
        long PersonaId, string Persona, string PersonaIdentificacion);

    public sealed record ErrorFila(int Fila, string Columna, string Mensaje);

    public sealed record LoteDto(long Id, string NombreArchivo, int FilasLeidas, int FilasValidas, int FilasError, string Estado, long CargadoPor,
        DateTimeOffset CargadoEn, long? ResueltoPor, DateTimeOffset? ResueltoEn, string? MotivoRechazo, IReadOnlyList<ErrorFila> Errores);

    private const decimal MontoMax = 9999999999999999.99m;
    private const string EntidadLote = "lote_rebajos";

    public static void MapPlanillasRebajos(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/personas/{personaId:long}/rebajos", ListarAsync);
        planillas.MapGet("/rebajos/lotes/{id:long}", ObtenerLoteAsync);
        planillas.MapGet("/rebajos/lotes/{id:long}/rebajos", RebajosDelLoteAsync);
        planillas.MapGet("/rebajos/plantilla", () => Results.File(LectorLoteRebajos.Plantilla(), "text/csv; charset=utf-8", "plantilla-rebajos.csv"));

        var calcular = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular");
        calcular.MapPost("/personas/{personaId:long}/rebajos", ProponerAsync);
        calcular.MapPost("/rebajos/{id:long}/cerrar", CerrarAsync);
        calcular.MapPost("/rebajos/lotes", CargarLoteAsync).DisableAntiforgery();

        var revisar = planillas.MapGroup("/revision/rebajos/lotes").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapPost("/{id:long}/aprobar", (long id, ResolucionLote? cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
            Gente360DbContext general, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct) =>
            ResolverLoteAsync(true, id, null, http, ctx, db, general, bitacora, reloj, ct));
        revisar.MapPost("/{id:long}/rechazar", (long id, ResolucionLote? cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
            Gente360DbContext general, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct) =>
            ResolverLoteAsync(false, id, cuerpo?.Motivo, http, ctx, db, general, bitacora, reloj, ct));
    }

    // ---------------------------------------------------------------- validacion compartida (a mano y por archivo)

    /// <summary>Texto con punto decimal; la tasa admite hasta seis decimales (numeric(9,6)).</summary>
    private static bool TryTasa(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        if (!decimal.TryParse(texto.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor)) return false;
        return valor == Math.Round(valor, 6) && valor > 0 && valor <= 1;
    }

    private static string Cifra(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string CifraTasa(decimal v) => v.ToString("0.0#####", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reglas que la BD no impone (Task 4 las dejo a la API) y las que si impone, para devolver un codigo claro en lugar de un 23514.
    /// Devuelve (codigo, columna) del primer error, o null si la rebaja es valida; rellena <paramref name="x"/> con los valores.
    /// </summary>
    private static (string Codigo, string Columna)? Validar(RebajoPersona x, ClaseRebajo clase, string? forma, string? monto, string? tasa, string? saldo,
        string? beneficiarioNombre, string? beneficiarioIdentificacion, string? referencia, DateOnly? recibido, DateOnly? desde, DateOnly? hasta)
    {
        if (forma is null || !Enum.GetNames<FormaRebajo>().Contains(forma, StringComparer.OrdinalIgnoreCase)) return ("forma_invalida", "forma");
        var f = Enum.Parse<FormaRebajo>(forma, ignoreCase: true);
        // Solo los embargos son por parte embargable; en los demas la forma es monto fijo o porcentaje.
        if (f == FormaRebajo.ParteEmbargable && clase != ClaseRebajo.Embargo) return ("forma_invalida", "forma");
        x.Forma = f;

        var hayMonto = !string.IsNullOrWhiteSpace(monto);
        var hayTasa = !string.IsNullOrWhiteSpace(tasa);
        var haySaldo = !string.IsNullOrWhiteSpace(saldo);
        if (hayMonto)
        {
            if (!PlanillasComponentesEndpoints.TryDecimal2(monto, MontoMax, out var m) || m <= 0) return ("monto_invalido", "monto");
            x.Monto = m;
        }
        if (hayTasa)
        {
            if (!TryTasa(tasa, out var t)) return ("monto_invalido", "tasa");
            x.Tasa = t;
        }
        if (haySaldo)
        {
            if (!PlanillasComponentesEndpoints.TryDecimal2(saldo, MontoMax, out var s) || s <= 0) return ("monto_invalido", "saldo_inicial");
            x.SaldoInicial = s;
        }
        // Cada forma lleva su dato: monto fijo = monto; porcentaje = tasa; parte embargable = saldo inicial (obligatorio solo aqui; opcional en las otras).
        switch (f)
        {
            case FormaRebajo.MontoFijo when !hayMonto || hayTasa: return ("monto_invalido", hayMonto ? "tasa" : "monto");
            case FormaRebajo.Porcentaje when !hayTasa || hayMonto: return ("monto_invalido", hayTasa ? "monto" : "tasa");
            case FormaRebajo.ParteEmbargable when !haySaldo || hayMonto || hayTasa: return ("monto_invalido", haySaldo ? (hayMonto ? "monto" : "tasa") : "saldo_inicial");
        }

        if (recibido is null) return ("fecha_invalida", "recibido_en");
        if (desde is null) return ("fecha_invalida", "vigente_desde");
        if (hasta is not null && hasta <= desde) return ("fecha_invalida", "vigente_hasta");
        x.RecibidoEn = recibido.Value;
        x.VigenteDesde = desde.Value;
        x.VigenteHasta = hasta;

        var nombre = beneficiarioNombre?.Trim() ?? "";
        var ident = beneficiarioIdentificacion?.Trim() ?? "";
        if (nombre.Length is 0 or > 200) return ("beneficiario_requerido", "beneficiario_nombre");
        if (ident.Length is 0 or > 60) return ("beneficiario_requerido", "beneficiario_identificacion");
        x.BeneficiarioNombre = nombre;
        x.BeneficiarioIdentificacion = ident;

        var refer = referencia?.Trim();
        if ((clase is ClaseRebajo.PensionAlimentaria or ClaseRebajo.Embargo) && string.IsNullOrEmpty(refer)) return ("referencia_requerida", "referencia");
        if (refer is { Length: > 100 }) return ("referencia_requerida", "referencia");
        x.Referencia = string.IsNullOrEmpty(refer) ? null : refer;
        return null;
    }

    private static IResult Rechazo((string Codigo, string Columna) e) => Results.BadRequest(new
    {
        codigo = e.Codigo,
        campo = e.Columna,
        mensaje = e.Codigo switch
        {
            "forma_invalida" => "La forma debe ser MontoFijo o Porcentaje (ParteEmbargable solo en embargos).",
            "monto_invalido" => "El monto, la tasa o el saldo inicial no corresponden a la forma elegida o no son v\u00e1lidos.",
            "fecha_invalida" => "Las fechas son obligatorias y la de fin debe ser posterior a la de inicio.",
            "referencia_requerida" => "Las pensiones y los embargos exigen la referencia del expediente u oficio (m\u00e1ximo 100 caracteres).",
            "beneficiario_requerido" => "Indique el nombre y la identificaci\u00f3n del beneficiario.",
            _ => "Dato inv\u00e1lido.",
        },
    });

    private static RebajoDto Mapear(RebajoPersona x, string codigo, ClaseRebajo? clase) => new(x.Id, x.ConceptoId, codigo, clase?.ToString(), x.Forma.ToString(),
        x.Monto is { } m ? Cifra(m) : null, x.Tasa is { } t ? CifraTasa(t) : null, x.SaldoInicial is { } s ? Cifra(s) : null, x.BeneficiarioNombre,
        x.BeneficiarioIdentificacion, x.Referencia, x.RecibidoEn, x.Respaldo, x.VigenteDesde, x.VigenteHasta, x.Estado.ToString(), x.PropuestoPor,
        x.PropuestoEn, x.MotivoRechazo, x.LoteId);

    private static DateTimeOffset AMicrosegundos(DateTimeOffset t) => t.AddTicks(-(t.Ticks % 10));

    private static Task RegistrarRebajo(IBitacoraServicio bitacora, string accion, RebajoPersona x, CancellationToken ct) =>
        bitacora.Registrar(accion, Entidad, x.PersonaId.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { personaId = x.PersonaId, conceptoId = x.ConceptoId, loteId = x.LoteId }), ct);

    // ---------------------------------------------------------------- a mano

    private static async Task<IResult> ListarAsync(long personaId, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (!await general.Personas.AsNoTracking().AnyAsync(x => x.Id == personaId && x.InstitucionId == inst, ct)) return Results.NotFound();
        var lista = await db.RebajosPersona.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.VigenteDesde).ThenByDescending(x => x.Id).ToListAsync(ct);
        var ids = lista.Select(x => x.ConceptoId).Distinct().ToList();
        var conceptos = await db.Conceptos.AsNoTracking().Where(c => c.InstitucionId == inst && ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Codigo, c.ClaseRebajo }).ToDictionaryAsync(c => c.Id, ct);
        return Results.Ok(lista.Select(x => Mapear(x, conceptos[x.ConceptoId].Codigo, conceptos[x.ConceptoId].ClaseRebajo)).ToList());
    }

    private static async Task<IResult> ProponerAsync(long personaId, AltaRebajo cuerpo, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (!await general.Personas.AsNoTracking().AnyAsync(x => x.Id == personaId && x.InstitucionId == inst, ct)) return Results.NotFound();

        var errores = new Dictionary<string, string[]>();
        var respaldo = ValidarRespaldo(cuerpo.Respaldo, errores);
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var concepto = cuerpo.ConceptoId is { } cid
            ? await db.Conceptos.AsNoTracking().Where(c => c.Id == cid && c.InstitucionId == inst)
                .Select(c => new { c.Id, c.Naturaleza, c.ClaseRebajo, c.Codigo }).FirstOrDefaultAsync(ct)
            : null;
        if (concepto is not { Naturaleza: NaturalezaConcepto.Rebajo, ClaseRebajo: { } clase })
            return Results.BadRequest(new { codigo = "concepto_no_rebajo", mensaje = "El concepto debe existir y ser de naturaleza Rebajo." });

        var x = new RebajoPersona
        {
            InstitucionId = inst, PersonaId = personaId, ConceptoId = concepto.Id, Respaldo = respaldo!,
            PropuestoPor = actor, PropuestoEn = AMicrosegundos(reloj.GetUtcNow()),
        };
        if (Validar(x, clase, cuerpo.Forma, cuerpo.Monto, cuerpo.Tasa, cuerpo.SaldoInicial, cuerpo.BeneficiarioNombre, cuerpo.BeneficiarioIdentificacion,
            cuerpo.Referencia, cuerpo.RecibidoEn, cuerpo.VigenteDesde, cuerpo.VigenteHasta) is { } e) return Rechazo(e);
        // El concepto debe tener una version aprobada que rija al inicio de la rebaja (spec 6.2).
        var versiones = await db.ConceptoVersiones.AsNoTracking().Where(v => v.InstitucionId == inst && v.ConceptoId == concepto.Id && v.Estado == EstadoPropuesta.Aprobado).ToListAsync(ct);
        if (ConceptoVersion.VigenteEn(versiones, x.VigenteDesde) is null)
            return Results.UnprocessableEntity(new { codigo = "concepto_sin_version_aprobada", mensaje = "El concepto no tiene una versi\u00f3n aprobada vigente en esa fecha." });

        db.RebajosPersona.Add(x);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new { codigo = "rebajo_invalido", mensaje = "La rebaja no cumple las reglas de la base de datos; revise los datos." });
        }
        await RegistrarRebajo(bitacora, "rebajo_propuesto", x, ct);
        return Results.Created($"/planillas/personas/{personaId}/rebajos", Mapear(x, concepto.Codigo, clase));
    }

    /// <summary>Cierra la vigencia de una rebaja aprobada y abierta (nada se borra ni se edita): <c>hasta</c> es EXCLUSIVO.</summary>
    /// <remarks>
    /// Nadie cierra una rebaja sobre su propio salario (datos_propios). Pensiones y embargos no se cierran con fecha anterior a hoy:
    /// cerrar hacia atras desviaria del beneficiario judicial lo ya rebajado (cierre_retroactivo). El cierre con doble control
    /// (propuesta y aprobacion) queda pendiente: la spec asigna cerrar a planilla.calcular.
    /// </remarks>
    private static async Task<IResult> CerrarAsync(long id, CierreRebajo cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        IBitacoraServicio bitacora, IReloj dia, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (cuerpo.Hasta is null) return Error("hasta", "Indique la fecha de cierre.");
        var x = await db.RebajosPersona.AsTracking().FirstOrDefaultAsync(r => r.Id == id && r.InstitucionId == inst, ct);
        if (x is null) return Results.NotFound();
        if (x.Estado != EstadoPropuesta.Aprobado || x.VigenteHasta is not null)
            return Results.Conflict(new { codigo = "rebajo_no_cerrable", mensaje = "Solo se cierra una rebaja aprobada y con vigencia abierta." });
        if (actor.PersonaId is { } propia && propia == x.PersonaId)
            return Prohibido("datos_propios", "Debe cerrarla otra persona: la rebaja es sobre su propio salario.");
        if (cuerpo.Hasta.Value <= x.VigenteDesde) return Error("hasta", "El cierre debe ser posterior al inicio de la vigencia.");
        var clase = await db.Conceptos.AsNoTracking().Where(k => k.Id == x.ConceptoId && k.InstitucionId == inst).Select(k => k.ClaseRebajo).FirstAsync(ct);
        if (clase is ClaseRebajo.PensionAlimentaria or ClaseRebajo.Embargo && cuerpo.Hasta.Value < dia.HoyCR())
            return Results.BadRequest(new
            {
                codigo = "cierre_retroactivo",
                campo = "hasta",
                mensaje = "Una pensi\u00f3n o un embargo no se cierra con una fecha anterior a hoy.",
            });

        x.VigenteHasta = cuerpo.Hasta.Value;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new { codigo = "rebajo_no_cerrable", mensaje = "No se pudo cerrar la vigencia de la rebaja." });
        }
        var c = await db.Conceptos.AsNoTracking().Where(k => k.Id == x.ConceptoId && k.InstitucionId == inst).Select(k => new { k.Codigo, k.ClaseRebajo }).FirstAsync(ct);
        await RegistrarRebajo(bitacora, "rebajo_cerrado", x, ct);
        return Results.Ok(Mapear(x, c.Codigo, c.ClaseRebajo));
    }

    // ---------------------------------------------------------------- lotes por archivo

    private static IResult TamanoExcedido() =>
        Results.Json(new { codigo = "archivo_muy_grande", mensaje = "El archivo excede 5 MB o 5.000 filas." }, statusCode: StatusCodes.Status413PayloadTooLarge);

    private static async Task<IResult> CargarLoteAsync(HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (!http.Request.HasFormContentType)
            return Results.UnprocessableEntity(new { codigo = "archivo_requerido", mensaje = "La solicitud debe ser multipart/form-data con el campo archivo." });
        if (http.Request.ContentLength > LectorLoteRebajos.MaxBytes + 1024 * 1024) return TamanoExcedido();
        var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = LectorLoteRebajos.MaxBytes + 1024 * 1024;
        IFormCollection form;
        try { form = await http.Request.ReadFormAsync(ct); }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return TamanoExcedido(); }
        catch (InvalidDataException) { return TamanoExcedido(); }
        var archivo = form.Files.GetFile("archivo");
        if (archivo is null || archivo.Length == 0)
            return Results.UnprocessableEntity(new { codigo = "archivo_requerido", mensaje = "El archivo es obligatorio y no puede estar vac\u00edo." });
        if (archivo.Length > LectorLoteRebajos.MaxBytes) return TamanoExcedido();
        byte[] bytes;
        await using (var s = archivo.OpenReadStream())
        {
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }
        var nombreArchivo = Path.GetFileName(archivo.FileName ?? "lote");
        if (nombreArchivo.Length > 260) nombreArchivo = nombreArchivo[..260];
        var huella = Convert.ToHexStringLower(SHA256.HashData(bytes));

        // Lectura (sin base de datos): formato, tamano, encabezados.
        var lectura = LectorLoteRebajos.Leer(bytes, nombreArchivo);
        switch (lectura.Falla)
        {
            case LectorLoteRebajos.Falla.FormatoNoSoportado:
                return Results.Json(new { codigo = "formato_no_soportado", mensaje = "Use un archivo CSV o XLSX." }, statusCode: StatusCodes.Status415UnsupportedMediaType);
            case LectorLoteRebajos.Falla.ArchivoMuyGrande: return TamanoExcedido();
            case LectorLoteRebajos.Falla.EncabezadosInvalidos:
                return Results.BadRequest(new { codigo = "encabezados_invalidos", mensaje = "Los encabezados no coinciden con la plantilla." });
            case LectorLoteRebajos.Falla.ArchivoIlegible:
                return Results.BadRequest(new { codigo = "archivo_ilegible", mensaje = "No se pudo leer el archivo." });
        }
        if (lectura.Filas.Count == 0) return Results.BadRequest(new { codigo = "archivo_vacio", mensaje = "El archivo no trae filas." });

        // Gente 360 (otro contexto) se lee antes de tocar planilla: una conexion a la vez.
        var identificaciones = lectura.Filas.Select(f => f["identificacion"]).Where(i => i.Length > 0).Distinct().ToList();
        var personas = await general.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && identificaciones.Contains(p.NumeroIdentificacion))
            .Select(p => new { p.Id, p.NumeroIdentificacion }).ToListAsync(ct);
        var personaPorIdent = personas.GroupBy(p => p.NumeroIdentificacion).ToDictionary(g => g.Key, g => g.First().Id);

        if (await db.LotesRebajos.AsNoTracking().AnyAsync(l => l.InstitucionId == inst && l.Huella == huella && l.Estado != EstadoLote.Rechazado, ct)) return LoteRepetido();

        var codigos = lectura.Filas.Select(f => f["concepto"]).Where(c => c.Length > 0).Distinct().ToList();
        var conceptos = await db.Conceptos.AsNoTracking().Where(c => c.InstitucionId == inst && codigos.Contains(c.Codigo))
            .Select(c => new { c.Id, c.Codigo, c.Naturaleza, c.ClaseRebajo }).ToListAsync(ct);
        var conceptoPorCodigo = conceptos.ToDictionary(c => c.Codigo);
        var idsConcepto = conceptos.Select(c => c.Id).ToList();
        var aprobadas = (await db.ConceptoVersiones.AsNoTracking().Where(v => v.InstitucionId == inst && idsConcepto.Contains(v.ConceptoId) && v.Estado == EstadoPropuesta.Aprobado)
            .ToListAsync(ct)).ToLookup(v => v.ConceptoId);

        var ahora = AMicrosegundos(reloj.GetUtcNow());
        var respaldo = ("Lote de rebajas " + nombreArchivo);
        if (respaldo.Length > MaxRespaldo) respaldo = respaldo[..MaxRespaldo];
        var validas = new List<RebajoPersona>();
        var errores = new List<(int Fila, string Columna, string Codigo)>();
        var vistas = new HashSet<string>();
        foreach (var f in lectura.Filas)
        {
            if (!personaPorIdent.TryGetValue(f["identificacion"], out var personaId)) { errores.Add((f.Numero, "identificacion", "persona_no_encontrada")); continue; }
            if (!conceptoPorCodigo.TryGetValue(f["concepto"], out var c) || c is not { Naturaleza: NaturalezaConcepto.Rebajo, ClaseRebajo: { } clase })
            { errores.Add((f.Numero, "concepto", "concepto_no_rebajo")); continue; }

            var x = new RebajoPersona
            {
                InstitucionId = inst, PersonaId = personaId, ConceptoId = c.Id, Respaldo = respaldo, PropuestoPor = actor, PropuestoEn = ahora,
            };
            // Un fin de vigencia escrito pero ilegible no se toma por "sin fin".
            if (f["vigente_hasta"].Length > 0 && Fecha(f["vigente_hasta"]) is null) { errores.Add((f.Numero, "vigente_hasta", "fecha_invalida")); continue; }
            if (Validar(x, clase, f["forma"], f["monto"], f["tasa"], f["saldo_inicial"], f["beneficiario_nombre"], f["beneficiario_identificacion"], f["referencia"],
                    Fecha(f["recibido_en"]), Fecha(f["vigente_desde"]), Fecha(f["vigente_hasta"])) is { } e)
            {
                errores.Add((f.Numero, e.Columna, e.Codigo));
                continue;
            }
            if (ConceptoVersion.VigenteEn(aprobadas[c.Id], x.VigenteDesde) is null) { errores.Add((f.Numero, "concepto", "concepto_sin_version_aprobada")); continue; }
            // Dos filas identicas son una repeticion; la misma persona y concepto con otros datos son rebajas distintas.
            var llave = string.Join('|', personaId, c.Id, x.Forma, x.Monto, x.Tasa, x.SaldoInicial, x.BeneficiarioIdentificacion, x.Referencia, x.RecibidoEn, x.VigenteDesde, x.VigenteHasta);
            if (!vistas.Add(llave)) { errores.Add((f.Numero, "fila", "fila_duplicada")); continue; }
            validas.Add(x);
        }

        var lote = new LoteRebajos
        {
            InstitucionId = inst, NombreArchivo = nombreArchivo, Huella = huella, FilasLeidas = lectura.Filas.Count, FilasValidas = validas.Count,
            FilasError = errores.Count, CargadoPor = actor, CargadoEn = ahora,
        };
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.LotesRebajos.Add(lote);
            await db.SaveChangesAsync(ct);
            foreach (var x in validas) x.LoteId = lote.Id;
            db.RebajosPersona.AddRange(validas);
            db.ErroresLoteRebajos.AddRange(errores.Select(e => new LoteRebajosError
            {
                InstitucionId = inst, LoteId = lote.Id, Fila = e.Fila, Columna = e.Columna, Mensaje = e.Codigo,
            }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return LoteRepetido(); }

        await bitacora.Registrar("lote_rebajos_cargado", EntidadLote, lote.Id.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(new { loteId = lote.Id }), ct);
        return Results.Created($"/planillas/rebajos/lotes/{lote.Id}", Mapear(lote, errores.Select(e => new ErrorFila(e.Fila, e.Columna, e.Codigo)).ToList()));
    }

    private static IResult LoteRepetido() => Results.Conflict(new
    {
        codigo = "lote_repetido",
        mensaje = "Ese mismo archivo ya se carg\u00f3 y no fue rechazado.",
    });

    private static DateOnly? Fecha(string texto) =>
        DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static LoteDto Mapear(LoteRebajos l, IReadOnlyList<ErrorFila> errores) => new(l.Id, l.NombreArchivo, l.FilasLeidas, l.FilasValidas, l.FilasError,
        l.Estado.ToString(), l.CargadoPor, l.CargadoEn, l.ResueltoPor, l.ResueltoEn, l.MotivoRechazo, errores);

    private static async Task<IResult> ObtenerLoteAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var l = await db.LotesRebajos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (l is null) return Results.NotFound();
        var errores = await db.ErroresLoteRebajos.AsNoTracking().Where(e => e.LoteId == id && e.InstitucionId == inst).OrderBy(e => e.Fila).ThenBy(e => e.Id)
            .Select(e => new ErrorFila(e.Fila, e.Columna, e.Mensaje)).ToListAsync(ct);
        return Results.Ok(Mapear(l, errores));
    }

    /// <summary>Rebajas de un lote, completas y con la persona: con planilla.ver (todo el grupo), solo de la institucion activa.</summary>
    private static async Task<IResult> RebajosDelLoteAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (!await db.LotesRebajos.AsNoTracking().AnyAsync(x => x.Id == id && x.InstitucionId == inst, ct)) return Results.NotFound();
        var lista = await db.RebajosPersona.AsNoTracking().Where(x => x.InstitucionId == inst && x.LoteId == id).OrderBy(x => x.Id).ToListAsync(ct);
        var idsConcepto = lista.Select(x => x.ConceptoId).Distinct().ToList();
        var conceptos = await db.Conceptos.AsNoTracking().Where(c => c.InstitucionId == inst && idsConcepto.Contains(c.Id))
            .Select(c => new { c.Id, c.Codigo, c.ClaseRebajo }).ToDictionaryAsync(c => c.Id, ct);
        var idsPersona = lista.Select(x => x.PersonaId).Distinct().ToList();
        var personas = await general.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && idsPersona.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        return Results.Ok(lista.Select(x =>
        {
            var r = Mapear(x, conceptos[x.ConceptoId].Codigo, conceptos[x.ConceptoId].ClaseRebajo);
            var p = personas.GetValueOrDefault(x.PersonaId);
            return new RebajoLoteDto(r.Id, r.ConceptoId, r.CodigoConcepto, r.Clase, r.Forma, r.Monto, r.Tasa, r.SaldoInicial, r.BeneficiarioNombre,
                r.BeneficiarioIdentificacion, r.Referencia, r.RecibidoEn, r.Respaldo, r.VigenteDesde, r.VigenteHasta, r.Estado, r.PropuestoPor, r.PropuestoEn,
                r.MotivoRechazo, r.LoteId, x.PersonaId, p is null ? "" : string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(n => !string.IsNullOrWhiteSpace(n))),
                p?.NumeroIdentificacion ?? "");
        }).ToList());
    }

    private static async Task<IResult> ResolverLoteAsync(bool aprobar, long id, string? motivo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var texto = motivo?.Trim() ?? "";
        if (!aprobar && texto.Length is 0 or > 500) return Error("motivo", "El motivo del rechazo es obligatorio (m\u00e1ximo 500 caracteres).");

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var lote = (await db.LotesRebajos.FromSqlRaw("SELECT * FROM planilla.lote_rebajos WHERE id = {0} AND institucion_id = {1} FOR UPDATE", id, inst)
                .AsTracking().ToListAsync(ct)).SingleOrDefault();
            if (lote is null) return Results.NotFound();
            if (lote.Estado != EstadoLote.Cargado) return Results.Conflict(new { mensaje = "El lote ya fue resuelto." });
            if (lote.CargadoPor == actor.Id) return Prohibido("misma_persona", "Debe resolverlo otra persona: usted carg\u00f3 el lote.");

            var rebajos = await db.RebajosPersona.AsTracking()
                .Where(r => r.InstitucionId == inst && r.LoteId == id && r.Estado == EstadoPropuesta.Propuesto).ToListAsync(ct);
            if (actor.PersonaId is { } propia && rebajos.Any(r => r.PersonaId == propia))
                return Prohibido("datos_propios", "Debe resolverlo otra persona: el lote incluye rebajas sobre sus propios datos.");

            var ahora = reloj.GetUtcNow();
            foreach (var r in rebajos)
            {
                r.Estado = aprobar ? EstadoPropuesta.Aprobado : EstadoPropuesta.Rechazado;
                r.ResueltoPor = actor.Id;
                r.ResueltoEn = ahora;
                if (!aprobar) r.MotivoRechazo = texto;
            }
            lote.Estado = aprobar ? EstadoLote.Aprobado : EstadoLote.Rechazado;
            lote.ResueltoPor = actor.Id;
            lote.ResueltoEn = ahora;
            if (!aprobar) lote.MotivoRechazo = texto;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new { codigo = "lote_no_resuelto", mensaje = "No se pudo resolver el lote; no se cambi\u00f3 nada." });
        }

        await bitacora.Registrar(aprobar ? "lote_rebajos_aprobado" : "lote_rebajos_rechazado", EntidadLote, id.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { loteId = id }), ct);
        return Results.NoContent();
    }
}
