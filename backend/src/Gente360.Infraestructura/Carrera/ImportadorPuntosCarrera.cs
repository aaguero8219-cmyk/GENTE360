using System.Globalization;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Clasificacion;
using Gente360.Infraestructura.Clasificacion;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Resultado por fila de la migracion. Resultado: Valida | PorValidar | Existente | Error. La migracion NUNCA genera novedad a planilla (planilla ya paga esos puntos).</summary>
public sealed record FilaMigracion(int Fila, string Resultado, string? Mensaje, bool Historico, bool PostLey9635, bool GeneraNovedad = false);

public sealed record AlertaMigracion(int Fila, string Mensaje);

/// <summary>Validas = filas que se pueden crear; Creados = filas efectivamente guardadas (0 en dry-run).</summary>
public sealed record ResultadoMigracionPuntos(int Validas, int Creados, int PorValidar, int Existentes, int Omitidos, int Historicos,
    IReadOnlyList<ErrorImportacion> Errores, IReadOnlyList<FilaMigracion> Filas, IReadOnlyList<AlertaMigracion> Alertas);

public sealed record DiferenciaPuntos(string Cedula, decimal PuntosGente360, decimal PuntosPlanilla, decimal Diferencia);

public sealed record ResultadoConciliacion(IReadOnlyList<DiferenciaPuntos> Diferencias, IReadOnlyList<ErrorImportacion> Errores);

/// <summary>
/// Migracion de puntos de carrera por CSV (HU-CAR-29). Gente 360 define el formato; la PRIMERA fila son los encabezados, ubicados por
/// nombre (sin distinguir mayusculas, tildes ni espacios/guiones). Columnas:
///   cedula (obligatoria; numero de identificacion de la persona), descripcion (obligatoria; texto del atestado, max 200; con la cedula
///   es la clave de idempotencia), tipo_atestado (obligatoria; modalidad de curso o nivel de grado, para ubicar la regla vigente al rige),
///   puntos (obligatoria, &gt; 0, punto decimal), rige (yyyy-MM-dd), ultimo_dia_pago (yyyy-MM-dd, opcional: si falta = rige + anios de la regla - 1 dia),
///   sin_vencimiento (si|no, default no; hoy se rechaza porque exige documento de sustento digital), resolucion (norma/resolucion),
///   planilla_paga (si|no: si planilla aun paga el punto), origen (Migrado | OtraInstitucion, default Migrado).
/// Sin <c>rige</c> o sin <c>resolucion</c> la fila queda POR VALIDAR: se reporta, no se guarda y no genera novedad. Un punto cuyo ultimo dia de pago ya
/// paso entra como Historico (cierre por Vencimiento) y, si planilla_paga=si, levanta una alerta. Guarda anti-inyeccion: toda celda que empiece por
/// = + - @ (tras recortar) rechaza la fila. Idempotente por (persona, descripcion). Una fila mala no aborta el lote.
/// </summary>
public sealed class ImportadorPuntosCarrera(Gente360DbContext db, IReconocimientoRepositorio repo)
{
    private sealed class ErrorFila(string mensaje) : Exception(mensaje);

    private sealed record Plan(ReconocimientoCarrera? Reconocimiento, FilaMigracion Fila, AlertaMigracion? Alerta);

    public async Task<ResultadoMigracionPuntos> ProcesarAsync(long inst, string csv, DateOnly hoy, bool aplicar, CancellationToken ct = default)
    {
        var filas = LectorCsv.Leer(csv).ToList();
        if (filas.Count == 0)
            return new(0, 0, 0, 0, 0, 0, [new(1, "El archivo est\u00e1 vac\u00edo.")], [], []);
        var cab = filas[0].Select(Normalizar).ToArray();
        var corte = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => (DateOnly?)p.FechaCorteLey9635).FirstOrDefaultAsync(ct)
            ?? new ParametrosCarrera().FechaCorteLey9635;

        var errores = new List<ErrorImportacion>();
        var detalle = new List<FilaMigracion>();
        var alertas = new List<AlertaMigracion>();
        var vistos = new HashSet<(long, string)>();
        int validas = 0, creados = 0, porValidar = 0, existentes = 0, omitidos = 0, historicos = 0;

        for (var i = 1; i < filas.Count; i++)
        {
            var celdas = filas[i];
            if (celdas.All(string.IsNullOrWhiteSpace)) { omitidos++; continue; }
            try
            {
                var valores = new Dictionary<string, string>();
                for (var j = 0; j < cab.Length && j < celdas.Length; j++)
                {
                    var c = celdas[j].Trim();
                    if (c.Length > 0 && "=+-@".Contains(c[0]))
                        throw new ErrorFila($"La columna '{cab[j]}' empieza con un car\u00e1cter de f\u00f3rmula (= + - @) y se rechaz\u00f3.");
                    if (c.Length > 0) valores[cab[j]] = c;
                }
                var plan = await AnalizarAsync(inst, i, valores, hoy, corte, vistos, ct);
                detalle.Add(plan.Fila);
                switch (plan.Fila.Resultado)
                {
                    case "PorValidar": porValidar++; break;
                    case "Existente": existentes++; break;
                    default:
                        validas++;
                        if (plan.Fila.Historico) historicos++;
                        if (plan.Alerta is not null) alertas.Add(plan.Alerta);
                        if (aplicar)
                        {
                            await repo.CrearAsync(plan.Reconocimiento!, ct);
                            creados++;
                        }
                        break;
                }
            }
            catch (ErrorFila ex) { db.ChangeTracker.Clear(); errores.Add(new(i, ex.Message)); detalle.Add(new(i, "Error", ex.Message, false, false)); }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); errores.Add(new(i, "No se pudo guardar la fila (dato duplicado o referencia inv\u00e1lida).")); detalle.Add(new(i, "Error", "No se pudo guardar la fila.", false, false)); validas--; }
        }
        return new(validas, creados, porValidar, existentes, omitidos, historicos, errores, detalle, alertas);
    }

    private async Task<Plan> AnalizarAsync(long inst, int n, Dictionary<string, string> v, DateOnly hoy, DateOnly corte, HashSet<(long, string)> vistos, CancellationToken ct)
    {
        string? Get(string k) => v.TryGetValue(k, out var s) ? s : null;
        var cedula = Get("cedula") ?? throw new ErrorFila("La c\u00e9dula es obligatoria.");
        var desc = Get("descripcion") ?? throw new ErrorFila("La descripci\u00f3n del atestado es obligatoria.");
        if (desc.Length > 200) throw new ErrorFila("La descripci\u00f3n excede 200 caracteres.");
        var tipo = Get("tipo_atestado") ?? throw new ErrorFila("El tipo de atestado es obligatorio.");
        if (!decimal.TryParse(Get("puntos"), NumberStyles.Number, CultureInfo.InvariantCulture, out var puntos) || puntos <= 0 || puntos > 9999.99m)
            throw new ErrorFila("Los puntos deben ser un n\u00famero mayor que cero (use punto decimal).");
        var origen = OrigenReconocimiento.Migrado;
        if (Get("origen") is { } o && (long.TryParse(o, out _) || !Enum.TryParse(o, true, out origen) || origen == OrigenReconocimiento.Local || !Enum.IsDefined(origen)))
            throw new ErrorFila("El origen debe ser Migrado u OtraInstitucion.");
        var sinVenc = Bool(Get("sin_vencimiento"), "sin_vencimiento");
        var planillaPaga = Bool(Get("planilla_paga"), "planilla_paga");
        var rige = Fecha(Get("rige"), "rige");
        var ultimo = Fecha(Get("ultimo_dia_pago"), "ultimo_dia_pago");
        var resolucion = Get("resolucion");
        if (resolucion is { Length: > 300 }) throw new ErrorFila("La resoluci\u00f3n excede 300 caracteres.");

        var personaId = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && p.NumeroIdentificacion == cedula)
            .Select(p => (long?)p.Id).FirstOrDefaultAsync(ct) ?? throw new ErrorFila($"No existe una persona con la c\u00e9dula '{cedula}'.");

        if (rige is null || resolucion is null)
            return new(null, new(n, "PorValidar", "Falta " + (rige is null ? "rige" : "resoluci\u00f3n") + ": queda por validar, sin novedad a planilla.", false, false), null);
        if (sinVenc) throw new ErrorFila("Un punto sin vencimiento exige documento de sustento digital; reg\u00edstrelo desde el expediente.");

        if (!vistos.Add((personaId, desc)) || await db.Reconocimientos.AsNoTracking().AnyAsync(r => r.PersonaId == personaId && r.ReferenciaAtestadoExterno == desc, ct))
            return new(null, new(n, "Existente", "Ya existe un reconocimiento migrado con esa persona y descripci\u00f3n.", false, false), null);

        var regla = await db.ReglasCarrera.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.TipoAtestado == tipo && r.VigenteDesde <= rige && (r.VigenteHasta == null || r.VigenteHasta >= rige))
            .OrderByDescending(r => r.VigenteDesde).FirstOrDefaultAsync(ct)
            ?? throw new ErrorFila($"No hay una regla de puntaje vigente para '{tipo}' al {rige:yyyy-MM-dd}.");
        var valor = await db.ValoresPuntoCarrera.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.VigenteDesde <= rige && (x.VigenteHasta == null || x.VigenteHasta >= rige))
            .OrderByDescending(x => x.VigenteDesde).FirstOrDefaultAsync(ct)
            ?? throw new ErrorFila($"No hay un valor del punto vigente al {rige:yyyy-MM-dd}.");

        var fin = ultimo ?? CalculadoraFechasCarrera.UltimoDiaPago(rige.Value, regla.AniosVigencia);
        if (fin < rige) throw new ErrorFila("El \u00faltimo d\u00eda de pago no puede ser anterior al rige.");
        var historico = fin < hoy;
        var rec = new ReconocimientoCarrera
        {
            InstitucionId = inst, PersonaId = personaId, Origen = origen, ReferenciaAtestadoExterno = desc, Puntos = puntos, Rige = rige.Value,
            UltimoDiaPago = fin, SinVencimiento = false, ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = valor.Monto, NormaSustento = resolucion,
            Estado = historico ? EstadoReconocimiento.Historico : EstadoReconocimiento.Vigente,
            CausaCierre = historico ? CausaCierre.Vencimiento : null,
        };
        var alerta = historico && planillaPaga
            ? new AlertaMigracion(n, $"El punto '{desc}' venci\u00f3 el {fin:yyyy-MM-dd} y planilla a\u00fan lo paga: suspender el pago.")
            : null;
        return new(rec, new(n, "Valida", null, historico, rige > corte), alerta);
    }

    /// <summary>Conciliacion (HU-CAR-29): total de puntos Vigentes por persona vs el archivo de planilla (cedula, puntos_planilla). Lista solo las diferencias.</summary>
    public async Task<ResultadoConciliacion> ConciliarAsync(long inst, string csvPlanilla, CancellationToken ct = default)
    {
        var filas = LectorCsv.Leer(csvPlanilla).ToList();
        if (filas.Count == 0) return new([], [new(1, "El archivo est\u00e1 vac\u00edo.")]);
        var cab = filas[0].Select(Normalizar).ToArray();
        var iCed = Array.IndexOf(cab, "cedula");
        var iPts = Array.IndexOf(cab, "puntos_planilla");
        if (iCed < 0 || iPts < 0) return new([], [new(1, "El archivo debe traer las columnas cedula y puntos_planilla.")]);

        var errores = new List<ErrorImportacion>();
        var planilla = new Dictionary<string, decimal>();
        for (var i = 1; i < filas.Count; i++)
        {
            var c = filas[i];
            if (c.All(string.IsNullOrWhiteSpace)) continue;
            var ced = (iCed < c.Length ? c[iCed] : "").Trim();
            var txt = (iPts < c.Length ? c[iPts] : "").Trim();
            if (ced.Length == 0 || "=+-@".Contains(ced[0])) { errores.Add(new(i, "C\u00e9dula vac\u00eda o con car\u00e1cter de f\u00f3rmula.")); continue; }
            if (!decimal.TryParse(txt, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) || p < 0)
            { errores.Add(new(i, "Los puntos de planilla no son v\u00e1lidos.")); continue; }
            planilla[ced] = planilla.GetValueOrDefault(ced) + p;
        }

        var propios = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.Estado == EstadoReconocimiento.Vigente)
            .Join(db.Personas.Where(p => p.InstitucionId == inst), r => r.PersonaId, p => p.Id, (r, p) => new { p.NumeroIdentificacion, r.Puntos })
            .GroupBy(x => x.NumeroIdentificacion).Select(g => new { Cedula = g.Key, Total = g.Sum(x => x.Puntos) }).ToListAsync(ct);
        var mios = propios.ToDictionary(x => x.Cedula, x => x.Total);

        var difs = new List<DiferenciaPuntos>();
        foreach (var ced in mios.Keys.Union(planilla.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            var g = mios.GetValueOrDefault(ced);
            var p = planilla.GetValueOrDefault(ced);
            if (g != p) difs.Add(new(ced, g, p, g - p));
        }
        return new(difs, errores);
    }

    private static bool Bool(string? s, string col) => s is null ? false
        : s.ToLowerInvariant() switch
        {
            "si" or "s\u00ed" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => throw new ErrorFila($"La columna '{col}' debe ser si o no."),
        };

    private static DateOnly? Fecha(string? s, string col) => s is null ? null
        : DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
        : throw new ErrorFila($"La columna '{col}' debe tener formato yyyy-MM-dd.");

    internal static string Normalizar(string s)
    {
        var d = s.Trim().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch is ' ' or '-' ? '_' : char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }
}
