using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Valores de los pluses asignados a un puesto (Inc 34, diseño §5.2, §5.3, §5.6). Se montan DENTRO del grupo /planillas
/// (autenticacion -> modulo activo -> planilla.ver) y exigen ademas planilla.configurar, sin bypass de administracion. Cada valor
/// rige en [vigente_desde, vigente_hasta) (hasta EXCLUSIVO; hasta = desde = anulado). Una captura reemplaza el valor abierto de
/// cada columna enviada cerrandolo en el inicio del nuevo; lo omitido se conserva y lo identico no escribe nada.
/// Bloqueos (en este orden, sin reintento ante 40P01): plus FOR SHARE, plaza FOR UPDATE, filas abiertas afectadas (y los
/// cierres futuros que se adelantan) por id FOR UPDATE.
/// La plaza se lee por SQL en la MISMA conexion de PlanillasDbContext (una conexion a la vez). La bitacora va despues del commit
/// y lleva solo ids, nunca los valores.
/// </summary>
public static class PlanillasValoresPuestoEndpoints
{
    public sealed record ValorEntrada(long? ColumnaId, string? Modo, string? Numero, string? Texto);
    public sealed record ValoresEntrada(DateOnly? VigenteDesde, IReadOnlyList<ValorEntrada>? Valores);

    /// <summary><c>Hasta</c> es EXCLUSIVO (como CierreComponente): el primer dia en que el valor ya no rige.</summary>
    public sealed record CierreEntrada(DateOnly? Hasta);

    private const int MaxValores = 50;
    private const int MaxTexto = 200;
    private const decimal MaxNumero = 99999999999999.99m;

    private const string ColumnaNoVigente = "columna_no_vigente";
    private const string ValorInvalido = "valor_invalido";
    private const string FechaInvalida = "fecha_invalida";

    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    public static void MapPlanillasValoresPuesto(this RouteGroupBuilder planillas)
    {
        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPut("/puestos/{plazaId:long}/pluses/{plusId:long}/valores", CapturarAsync);
        configurar.MapPost("/puestos/{plazaId:long}/pluses/{plusId:long}/valores/{valorId:long}/cerrar", CerrarAsync);
    }

    private static async Task<IResult> CapturarAsync(long plazaId, long plusId, ValoresEntrada? cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        // 1) Forma del cuerpo, antes de abrir la transaccion.
        var errores = new Errores();
        if (cuerpo?.VigenteDesde is null) errores.Agregar(FechaInvalida, "vigenteDesde", "Indique desde cu\u00e1ndo rigen los valores.");
        var valores = cuerpo?.Valores ?? [];
        if (valores.Count == 0)
            errores.Agregar(ValorInvalido, "valores", "Indique al menos un valor.");
        else if (valores.Count > MaxValores)
            errores.Agregar(ValorInvalido, "valores", $"Se admiten como m\u00e1ximo {MaxValores} valores por captura.");
        else
        {
            var vistos = new HashSet<long>();
            for (var i = 0; i < valores.Count; i++)
            {
                if (valores[i]?.ColumnaId is not { } columnaId) errores.Agregar(ValorInvalido, $"valores[{i}]", "Indique la columna.");
                else if (!vistos.Add(columnaId)) errores.Agregar(ValorInvalido, $"valores[{i}]", "La columna est\u00e1 repetida en la captura.");
            }
        }
        if (errores.Hay) return errores.Resultado();
        var desde = cuerpo!.VigenteDesde!.Value;

        List<long> creados;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // 2) Bloqueos: el plus (comparte con otras capturas; excluye el guardado de la estructura), luego la plaza.
            var plus = (await db.Pluses
                .FromSql($"SELECT * FROM planilla.plus_salarial WHERE id = {plusId} AND institucion_id = {inst} FOR SHARE")
                .AsNoTracking().ToListAsync(ct)).SingleOrDefault();
            if (plus is null) return Results.NotFound();
            if (!await BloquearPlazaAsync(db, inst, plazaId, ct)) return Results.NotFound();

            // 3) y 4) Los puntos llegan de la carrera profesional; el plus debe estar asignado al puesto.
            if (plus.Tipo == TipoPlus.Puntos)
                return Results.BadRequest(new
                {
                    codigo = "plus_puntos_desde_carrera",
                    mensaje = "Los pluses por puntos se calculan desde la carrera profesional; no llevan valores en el puesto.",
                });
            var asignacion = await db.PlusesPuesto.AsNoTracking()
                .Where(x => x.InstitucionId == inst && x.PlazaId == plazaId && x.PlusId == plusId && x.RetiradoEn == null)
                .FirstOrDefaultAsync(ct);
            if (asignacion is null)
                return Results.Conflict(new { codigo = "plus_no_asignado", mensaje = "El plus no est\u00e1 asignado al puesto." });

            // 5) y 6) Columna vigente del plus y valor segun su tipo de dato.
            var columnas = await db.ColumnasEstructuraPlus.AsNoTracking()
                .Where(c => c.InstitucionId == inst && c.PlusId == plusId && c.RetiradaEn == null)
                .ToDictionaryAsync(c => c.Id, ct);
            var leidos = new List<(int Indice, long ColumnaId, ModoValor? Modo, decimal? Numero, string? Texto)>(valores.Count);
            for (var i = 0; i < valores.Count; i++)
            {
                var v = valores[i];
                if (!columnas.TryGetValue(v.ColumnaId!.Value, out var columna))
                {
                    errores.Agregar(ColumnaNoVigente, $"valores[{i}]", "La columna no forma parte de la estructura vigente de este plus.");
                    continue;
                }
                if (LeerValor(columna.TipoDato, v) is not { } leido)
                {
                    errores.Agregar(ValorInvalido, $"valores[{i}]", MensajeTipo(columna.TipoDato));
                    continue;
                }
                leidos.Add((i, columna.Id, leido.Modo, leido.Numero, leido.Texto));
            }

            // 7) Fechas: no antes de la asignacion; contra la fila abierta de cada columna (bloqueada antes de leerla).
            if (desde < FechaCR(asignacion.AsignadoEn))
                errores.Agregar(FechaInvalida, "vigenteDesde", "Los valores no pueden regir antes de la asignaci\u00f3n del plus al puesto.");

            // Se bloquean, en la misma sentencia y por id, las filas abiertas y, de cada columna SIN fila abierta, la cerrada de
            // mayor fin si ese fin aun no llega (posterior a hoy) y choca con el nuevo inicio: un cierre futuro mal digitado se
            // adelanta al nuevo inicio en lugar de bloquear la captura. Lo que ya rigio no se toca.
            var ahora = reloj.GetUtcNow();
            var hoy = FechaCR(ahora);
            var idsColumnas = leidos.Select(x => x.ColumnaId).ToArray();
            var idsBloqueadas = await db.Database
                .SqlQuery<long>($@"SELECT id AS ""Value"" FROM planilla.valor_plus_puesto
WHERE institucion_id = {inst} AND plus_puesto_id = {asignacion.Id} AND columna_id = ANY({idsColumnas})
  AND (vigente_hasta IS NULL OR id = ANY(ARRAY(
    SELECT DISTINCT ON (c.columna_id) c.id FROM planilla.valor_plus_puesto c
    WHERE c.institucion_id = {inst} AND c.plus_puesto_id = {asignacion.Id} AND c.columna_id = ANY({idsColumnas})
      AND c.vigente_hasta IS NOT NULL AND c.vigente_hasta > c.vigente_desde AND c.vigente_hasta > {hoy} AND c.vigente_hasta > {desde}
      AND NOT EXISTS (SELECT 1 FROM planilla.valor_plus_puesto a WHERE a.institucion_id = c.institucion_id
        AND a.plus_puesto_id = c.plus_puesto_id AND a.columna_id = c.columna_id AND a.vigente_hasta IS NULL)
    ORDER BY c.columna_id, c.vigente_hasta DESC, c.id DESC)))
ORDER BY id FOR UPDATE")
                .ToListAsync(ct);
            var bloqueadas = await db.ValoresPlusPuesto.AsNoTracking()
                .Where(v => v.InstitucionId == inst && idsBloqueadas.Contains(v.Id))
                .ToListAsync(ct);
            var abiertas = bloqueadas.Where(v => v.VigenteHasta == null).ToDictionary(v => v.ColumnaId);
            var cierresFuturos = bloqueadas
                .Where(v => v.VigenteHasta is { } h && h > hoy && h > desde && !abiertas.ContainsKey(v.ColumnaId))
                .GroupBy(v => v.ColumnaId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.VigenteHasta).ThenByDescending(v => v.Id).First());

            var cerrar = new List<long>();
            var adelantar = new List<(long Id, DateOnly HastaActual)>();
            var nuevos = new List<ValorPlusPuesto>();
            foreach (var (indice, columnaId, modo, numero, texto) in leidos)
            {
                if (abiertas.TryGetValue(columnaId, out var abierta))
                {
                    if (abierta.Modo == modo && abierta.ValorNumero == numero && abierta.ValorTexto == texto) continue;
                    if (desde <= abierta.VigenteDesde)
                    {
                        errores.Agregar(FechaInvalida, $"valores[{indice}]",
                            $"El valor vigente de esta columna rige desde {abierta.VigenteDesde:yyyy-MM-dd}; el nuevo debe empezar despu\u00e9s.");
                        continue;
                    }
                    cerrar.Add(abierta.Id);
                }
                else if (cierresFuturos.TryGetValue(columnaId, out var cerrada))
                {
                    if (desde <= cerrada.VigenteDesde)
                    {
                        errores.Agregar(FechaInvalida, $"valores[{indice}]",
                            $"El valor anterior de esta columna rige desde {cerrada.VigenteDesde:yyyy-MM-dd}; el nuevo debe empezar despu\u00e9s.");
                        continue;
                    }
                    adelantar.Add((cerrada.Id, cerrada.VigenteHasta!.Value));
                }
                nuevos.Add(new ValorPlusPuesto
                {
                    InstitucionId = inst, PlusPuestoId = asignacion.Id, ColumnaId = columnaId, Modo = modo, ValorNumero = numero,
                    ValorTexto = texto, VigenteDesde = desde, RegistradoPor = actor, RegistradoEn = ahora,
                });
            }
            if (errores.Hay) return errores.Resultado();

            // 8) Primero los cierres (fin exclusivo = inicio del nuevo) y despues las altas: al reves, el EXCLUDE las rechazaria.
            if (cerrar.Count > 0)
                await db.ValoresPlusPuesto
                    .Where(v => v.InstitucionId == inst && cerrar.Contains(v.Id) && v.VigenteHasta == null)
                    .ExecuteUpdateAsync(u => u
                        .SetProperty(v => v.VigenteHasta, (DateOnly?)desde)
                        .SetProperty(v => v.CerradoPor, (long?)actor)
                        .SetProperty(v => v.CerradoEn, (DateTimeOffset?)ahora), ct);
            // Cierres futuros que se adelantan al nuevo inicio (filas ya bloqueadas; condicionado al fin leido).
            foreach (var (idCerrada, hastaActual) in adelantar)
                await db.ValoresPlusPuesto
                    .Where(v => v.InstitucionId == inst && v.Id == idCerrada && v.VigenteHasta == hastaActual)
                    .ExecuteUpdateAsync(u => u
                        .SetProperty(v => v.VigenteHasta, (DateOnly?)desde)
                        .SetProperty(v => v.CerradoPor, (long?)actor)
                        .SetProperty(v => v.CerradoEn, (DateTimeOffset?)ahora), ct);
            db.ValoresPlusPuesto.AddRange(nuevos);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            creados = [.. nuevos.Select(x => x.Id)];
        }
        catch (Exception ex) when (EsTraslape(ex))
        {
            return new Errores().Agregar(FechaInvalida, "vigenteDesde",
                "La vigencia se traslapa con otro valor de la misma columna; revise las fechas e intente de nuevo.").Resultado();
        }

        // 9) Bitacora despues del commit, solo si se creo alguna fila; solo ids.
        if (creados.Count > 0)
            await bitacora.Registrar("puesto_plus_valor_registrado", "plaza", Id(plazaId),
                JsonSerializer.Serialize(new { plazaId, plusId, valorIds = creados }), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Cierra un valor: <c>hasta</c> EXCLUSIVO, obligatorio y no anterior al inicio; igual al inicio lo anula. Puede ser futura.
    /// Sobre un valor ya cerrado cuyo fin aun no llega, un <c>hasta</c> anterior a ese fin (y no anterior al inicio) lo corrige
    /// adelantandolo; cualquier otro caso sobre un valor cerrado es 409 valor_cerrado.
    /// </summary>
    private static async Task<IResult> CerrarAsync(long plazaId, long plusId, long valorId, CierreEntrada? cuerpo, IContextoInstitucion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var valor = await (from v in db.ValoresPlusPuesto.AsNoTracking()
                           join pp in db.PlusesPuesto.AsNoTracking() on new { Id = v.PlusPuestoId, v.InstitucionId } equals new { pp.Id, pp.InstitucionId }
                           where v.Id == valorId && v.InstitucionId == inst && pp.PlazaId == plazaId && pp.PlusId == plusId
                           select v).FirstOrDefaultAsync(ct);
        if (valor is null) return Results.NotFound();
        var ahora = reloj.GetUtcNow();
        if (valor.VigenteHasta is { } hastaActual)
        {
            // Ya cerrado: solo se admite ADELANTAR un cierre cuya fecha aun no llega; lo que ya rigio no se reescribe.
            if (hastaActual <= FechaCR(ahora) || cuerpo?.Hasta is not { } nuevoHasta
                || nuevoHasta >= hastaActual || nuevoHasta < valor.VigenteDesde)
                return Cerrado();
            // Condicionado al fin leido: si otro lo cambio entre la lectura y aqui, no se toca.
            var corregidas = await db.ValoresPlusPuesto
                .Where(v => v.Id == valorId && v.InstitucionId == inst && v.VigenteHasta == hastaActual)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(v => v.VigenteHasta, (DateOnly?)nuevoHasta)
                    .SetProperty(v => v.CerradoPor, (long?)actor)
                    .SetProperty(v => v.CerradoEn, (DateTimeOffset?)ahora), ct);
            if (corregidas == 0) return Cerrado();
        }
        else
        {
            if (cuerpo?.Hasta is not { } hasta)
                return new Errores().Agregar(FechaInvalida, "hasta", "Indique el primer d\u00eda en que el valor ya no rige.").Resultado();
            if (hasta < valor.VigenteDesde)
                return new Errores().Agregar(FechaInvalida, "hasta", "El cierre no puede ser anterior al inicio de la vigencia.").Resultado();

            // Condicionado a que siga abierta: si otro la cerro entre la lectura y aqui, no se toca (y el trigger no salta).
            var cambiadas = await db.ValoresPlusPuesto
                .Where(v => v.Id == valorId && v.InstitucionId == inst && v.VigenteHasta == null)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(v => v.VigenteHasta, (DateOnly?)hasta)
                    .SetProperty(v => v.CerradoPor, (long?)actor)
                    .SetProperty(v => v.CerradoEn, (DateTimeOffset?)ahora), ct);
            if (cambiadas == 0) return Cerrado();
        }

        await bitacora.Registrar("puesto_plus_valor_cerrado", "plaza", Id(plazaId),
            JsonSerializer.Serialize(new { plazaId, plusId, valorId }), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Cierre automatico (al quitar el plus del puesto o al retirar columnas de la estructura), dentro de la transaccion del
    /// llamador y despues de su propio bloqueo: bloquea por id las filas abiertas de esas asignaciones o columnas y las cierra en
    /// max(hoy, vigente_desde): lo que regia deja de regir hoy y lo que aun no regia queda anulado. No escribe bitacora.
    /// </summary>
    internal static async Task CerrarAbiertosAsync(PlanillasDbContext db, long inst, long[]? plusPuestoIds, long[]? columnaIds,
        long actor, DateTimeOffset ahora, DateOnly hoy, CancellationToken ct)
    {
        List<long> ids;
        if (plusPuestoIds is { Length: > 0 })
            ids = await db.Database
                .SqlQuery<long>($"SELECT id AS \"Value\" FROM planilla.valor_plus_puesto WHERE institucion_id = {inst} AND plus_puesto_id = ANY({plusPuestoIds}) AND vigente_hasta IS NULL ORDER BY id FOR UPDATE")
                .ToListAsync(ct);
        else if (columnaIds is { Length: > 0 })
            ids = await db.Database
                .SqlQuery<long>($"SELECT id AS \"Value\" FROM planilla.valor_plus_puesto WHERE institucion_id = {inst} AND columna_id = ANY({columnaIds}) AND vigente_hasta IS NULL ORDER BY id FOR UPDATE")
                .ToListAsync(ct);
        else return;
        if (ids.Count == 0) return;

        await db.ValoresPlusPuesto
            .Where(v => v.InstitucionId == inst && ids.Contains(v.Id) && v.VigenteHasta == null)
            .ExecuteUpdateAsync(u => u
                .SetProperty(v => v.VigenteHasta, v => (DateOnly?)(v.VigenteDesde > hoy ? v.VigenteDesde : hoy))
                .SetProperty(v => v.CerradoPor, (long?)actor)
                .SetProperty(v => v.CerradoEn, (DateTimeOffset?)ahora), ct);
    }

    /// <summary>Misma sentencia que ManualPuestosResolucionesEndpoints: solo plazas con clase y no eliminadas son un puesto.</summary>
    private static async Task<bool> BloquearPlazaAsync(PlanillasDbContext db, long inst, long plazaId, CancellationToken ct) =>
        (await db.Database
            .SqlQuery<long>($"SELECT id AS \"Value\" FROM public.plaza WHERE id = {plazaId} AND institucion_id = {inst} AND clase_de_puesto_id IS NOT NULL AND estado <> 'Eliminada' FOR UPDATE")
            .ToListAsync(ct)).Count > 0;

    private static (ModoValor? Modo, decimal? Numero, string? Texto)? LeerValor(TipoDatoColumna tipo, ValorEntrada v)
    {
        switch (tipo)
        {
            case TipoDatoColumna.Monetario:
                if (v.Modo is not null || v.Texto is not null) return null;
                return PlanillasComponentesEndpoints.TryDecimal2(v.Numero, MaxNumero, out var monto) && monto > 0 ? (null, monto, null) : null;

            case TipoDatoColumna.MontoOPorcentaje or TipoDatoColumna.CantidadDeMontoOPorcentaje:
                if (v.Texto is not null) return null;
                if (v.Modo == nameof(ModoValor.Monto))
                    return PlanillasComponentesEndpoints.TryDecimal2(v.Numero, MaxNumero, out var m) && m > 0 ? (ModoValor.Monto, m, null) : null;
                if (v.Modo == nameof(ModoValor.Porcentaje))
                    return TryDecimal4(v.Numero, out var p) && p > 0 && p <= 100 ? (ModoValor.Porcentaje, p, null) : null;
                return null;

            case TipoDatoColumna.Numerico:
                if (v.Modo is not null || v.Texto is not null) return null;
                return TryDecimal4(v.Numero, out var n) ? (null, n, null) : null;

            case TipoDatoColumna.Texto:
                if (v.Modo is not null || v.Numero is not null) return null;
                var texto = v.Texto?.Trim() ?? "";
                return texto.Length is >= 1 and <= MaxTexto ? (null, null, texto) : null;

            default:
                return null;
        }
    }

    private static string MensajeTipo(TipoDatoColumna tipo) => tipo switch
    {
        TipoDatoColumna.Monetario => "Indique un monto mayor que cero, con punto decimal y hasta dos decimales (sin modo ni texto).",
        TipoDatoColumna.MontoOPorcentaje or TipoDatoColumna.CantidadDeMontoOPorcentaje =>
            "Indique el modo (Monto o Porcentaje) y un n\u00famero mayor que cero con punto decimal: un monto con hasta dos decimales o un porcentaje de hasta 100 con hasta cuatro decimales (sin texto).",
        TipoDatoColumna.Numerico => "Indique un n\u00famero con punto decimal y hasta cuatro decimales (sin modo ni texto).",
        _ => $"Indique un texto de 1 a {MaxTexto} caracteres (sin modo ni n\u00famero).",
    };

    /// <summary>Como <see cref="PlanillasComponentesEndpoints.TryDecimal2"/> pero con hasta cuatro decimales.</summary>
    private static bool TryDecimal4(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        if (!decimal.TryParse(texto.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor))
            return false;
        return valor == Math.Round(valor, 4) && Math.Abs(valor) <= MaxNumero;
    }

    private static DateOnly FechaCR(DateTimeOffset t) => DateOnly.FromDateTime(t.UtcDateTime.Add(OffsetCR));

    private static bool EsTraslape(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.ExclusionViolation };

    private static IResult Cerrado() =>
        Results.Conflict(new { codigo = "valor_cerrado", mensaje = "El valor ya est\u00e1 cerrado." });

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Acumula todos los problemas; el codigo es el primero presente de columna_no_vigente, valor_invalido, fecha_invalida.</summary>
    private sealed class Errores
    {
        private static readonly string[] Prioridad = [ColumnaNoVigente, ValorInvalido, FechaInvalida];

        private readonly Dictionary<string, string[]> _errores = new();
        private readonly HashSet<string> _codigos = [];

        public bool Hay => _errores.Count > 0;

        public Errores Agregar(string codigo, string clave, string mensaje)
        {
            _codigos.Add(codigo);
            _errores[clave] = _errores.TryGetValue(clave, out var previos) ? [.. previos, mensaje] : [mensaje];
            return this;
        }

        public IResult Resultado()
        {
            var codigo = Prioridad.First(_codigos.Contains);
            var mensaje = codigo switch
            {
                ColumnaNoVigente => "Una de las columnas ya no forma parte de la estructura vigente de este plus. Recargue e intente de nuevo.",
                ValorInvalido => "Hay valores que no corresponden al tipo de dato de su columna.",
                _ => "Las fechas de vigencia no son v\u00e1lidas.",
            };
            return Results.BadRequest(new { codigo, mensaje, errores = _errores });
        }
    }
}
