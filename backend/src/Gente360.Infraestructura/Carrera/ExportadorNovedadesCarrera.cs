using System.Globalization;
using System.Text;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Clasificacion;
using Gente360.Infraestructura.Clasificacion;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Renglon de novedad tal como sale en el CSV, mas su estado de entrega.</summary>
public sealed record FilaNovedadCarrera(long Id, string Cedula, string Nombre, string Tipo, decimal Puntos, decimal ValorPunto, decimal Proporcion, decimal Monto, DateOnly FechaEfectiva,
    bool Retroactivo, string EstadoEntrega, DateOnly? FechaEntrega);

public sealed record ResultadoExportNovedades(string Csv, int Filas);

public sealed record DiferenciaPagoPlanilla(string Cedula, decimal PuntosEsperados, decimal PuntosPagados, decimal Diferencia);

public sealed record ResultadoConciliacionPlanilla(IReadOnlyList<DiferenciaPagoPlanilla> Diferencias, IReadOnlyList<ErrorImportacion> Errores);

/// <summary>
/// Export de novedades de carrera a planilla (HU-CAR-26). Gente 360 define el CSV (encabezado fijo, punto decimal, UTF-8):
///   cedula, nombre, tipo (Alta|Baja|Cambio), puntos, valor_punto, proporcion, monto, fecha_efectiva (yyyy-MM-dd), retroactivo (si|no).
/// <c>valor</c> de la novedad es el monto mensual ya calculado (puntos x valor del punto vigente); valor_punto = valor / puntos y
/// monto = valor x proporcion. Retroactivo = Alta cuya fecha efectiva es posterior al rige del reconocimiento (planilla debe pagar el retroactivo).
/// Por defecto solo exporta Pendientes y las marca Entregada (solo UPDATE de estado/fecha); con incluirEntregadas re-exporta sin cambiar estado.
/// </summary>
public sealed class ExportadorNovedadesCarrera(Gente360DbContext db)
{
    public const string Encabezado = "cedula,nombre,tipo,puntos,valor_punto,proporcion,monto,fecha_efectiva,retroactivo";

    /// <summary>Consulta sin efectos: lo mismo que saldria en el CSV. No marca nada como entregado.</summary>
    /// <param name="hasta">Si se indica, solo novedades con fecha efectiva &lt;= hasta (fin del periodo).</param>
    public async Task<IReadOnlyList<FilaNovedadCarrera>> ConsultarAsync(long inst, DateOnly? hasta, bool incluirEntregadas, CancellationToken ct = default)
    {
        var q = db.Novedades.AsNoTracking().Where(n => n.InstitucionId == inst);
        if (!incluirEntregadas) q = q.Where(n => n.EstadoEntrega == EstadoEntrega.Pendiente);
        if (hasta is { } h) q = q.Where(n => n.FechaEfectiva <= h);

        var filas = await (from n in q
                           join p in db.Personas.AsNoTracking().Where(x => x.InstitucionId == inst) on n.PersonaId equals p.Id
                           join r in db.Reconocimientos.AsNoTracking().Where(x => x.InstitucionId == inst) on n.ReconocimientoId equals (long?)r.Id into rr
                           from r in rr.DefaultIfEmpty()
                           orderby p.NumeroIdentificacion, n.FechaEfectiva, n.Id
                           select new { n.Id, p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido, n.Tipo, n.Puntos, n.Valor, n.Proporcion, n.FechaEfectiva, n.EstadoEntrega, n.FechaEntrega, Rige = (DateOnly?)r.Rige })
            .ToListAsync(ct);
        return filas.Select(f => new FilaNovedadCarrera(f.Id, f.NumeroIdentificacion,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s))), f.Tipo.ToString(), f.Puntos,
            f.Puntos == 0 ? 0m : f.Valor / f.Puntos, f.Proporcion, f.Valor * f.Proporcion, f.FechaEfectiva, f.Tipo == TipoNovedad.Alta && f.Rige is { } rige && f.FechaEfectiva > rige,
            f.EstadoEntrega.ToString(), f.FechaEntrega)).ToList();
    }

    /// <param name="hasta">Si se indica, solo novedades con fecha efectiva &lt;= hasta (fin del periodo).</param>
    public async Task<ResultadoExportNovedades> ExportarAsync(long inst, DateOnly? hasta, bool incluirEntregadas, DateOnly hoy, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Una exportacion a la vez por institucion: dos simultaneas entregarian (y planilla pagaria) lo mismo dos veces.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('carrera_novedades'), {(int)(inst % int.MaxValue)})", ct);
        var filas = await ConsultarAsync(inst, hasta, incluirEntregadas, ct);
        var sb = new StringBuilder(Encabezado).Append("\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var f in filas)
            sb.Append(Celda(f.Cedula)).Append(',').Append(Celda(f.Nombre)).Append(',').Append(f.Tipo).Append(',')
              .Append(f.Puntos.ToString("0.00", inv)).Append(',').Append(f.ValorPunto.ToString("0.00", inv)).Append(',')
              .Append(f.Proporcion.ToString("0.0000", inv)).Append(',').Append(f.Monto.ToString("0.00", inv)).Append(',')
              .Append(f.FechaEfectiva.ToString("yyyy-MM-dd", inv)).Append(',').Append(f.Retroactivo ? "si" : "no").Append("\r\n");

        var ids = filas.Where(f => f.EstadoEntrega == nameof(EstadoEntrega.Pendiente)).Select(f => f.Id).ToList();
        if (ids.Count > 0)
            await db.Novedades.Where(n => ids.Contains(n.Id) && n.EstadoEntrega == EstadoEntrega.Pendiente)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.EstadoEntrega, EstadoEntrega.Entregada).SetProperty(n => n.FechaEntrega, (DateOnly?)hoy), ct);
        await tx.CommitAsync(ct);
        return new(sb.ToString(), filas.Count);
    }

    /// <summary>
    /// Conciliacion con planilla (HU-CAR-26): CSV con columnas cedula y puntos_pagados (puntos que planilla pago por persona). Compara contra los puntos
    /// esperados = suma de novedades ENTREGADAS (Alta suma, Baja resta; Cambio es un restatement de proporcion y no altera los puntos). Lista solo las diferencias. Guarda anti-inyeccion (= + - @).
    /// La cedula se compara sin guiones ni espacios: planilla suele enviarla sin ellos. En el resultado se muestra como esta en el expediente.
    /// </summary>
    public async Task<ResultadoConciliacionPlanilla> ConciliarAsync(long inst, string csv, CancellationToken ct = default)
    {
        var filas = LectorCsv.Leer(csv).ToList();
        if (filas.Count == 0) return new([], [new(1, "El archivo est\u00e1 vac\u00edo.")]);
        var cab = filas[0].Select(ImportadorPuntosCarrera.Normalizar).ToArray();
        var iCed = Array.IndexOf(cab, "cedula");
        var iPts = Array.IndexOf(cab, "puntos_pagados");
        if (iCed < 0 || iPts < 0) return new([], [new(1, "El archivo debe traer las columnas cedula y puntos_pagados.")]);

        var errores = new List<ErrorImportacion>();
        var pagado = new Dictionary<string, decimal>();
        var escrita = new Dictionary<string, string>(); // clave normalizada -> como se muestra
        for (var i = 1; i < filas.Count; i++)
        {
            try
            {
                var c = filas[i];
                if (c.All(string.IsNullOrWhiteSpace)) continue;
                var ced = (iCed < c.Length ? c[iCed] : "").Trim();
                var txt = (iPts < c.Length ? c[iPts] : "").Trim();
                if (ced.Length == 0 || "=+-@".Contains(ced[0])) { errores.Add(new(i, "C\u00e9dula vac\u00eda o con car\u00e1cter de f\u00f3rmula.")); continue; }
                if (!decimal.TryParse(txt, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) || p < 0)
                { errores.Add(new(i, "Los puntos pagados no son v\u00e1lidos.")); continue; }
                var clave = Clave(ced);
                escrita.TryAdd(clave, ced);
                pagado[clave] = pagado.GetValueOrDefault(clave) + p;
            }
            catch (Exception ex) when (ex is FormatException or OverflowException) { errores.Add(new(i, "Fila no v\u00e1lida.")); }
        }

        var entregadas = await db.Novedades.AsNoTracking()
                .Where(n => n.InstitucionId == inst && n.EstadoEntrega == EstadoEntrega.Entregada)
                .Join(db.Personas.Where(p => p.InstitucionId == inst), n => n.PersonaId, p => p.Id, (n, p) => new { p.NumeroIdentificacion, n.Tipo, n.Puntos })
                .ToListAsync(ct);
        foreach (var x in entregadas) escrita[Clave(x.NumeroIdentificacion)] = x.NumeroIdentificacion;
        var esperado = entregadas.GroupBy(x => Clave(x.NumeroIdentificacion))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Tipo == TipoNovedad.Baja ? -x.Puntos : x.Tipo == TipoNovedad.Cambio ? 0m : x.Puntos));

        var difs = new List<DiferenciaPagoPlanilla>();
        foreach (var ced in esperado.Keys.Union(pagado.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            var e = esperado.GetValueOrDefault(ced);
            var p = pagado.GetValueOrDefault(ced);
            if (e != p) difs.Add(new(escrita[ced], e, p, e - p));
        }
        return new(difs, errores);
    }

    private static string Clave(string cedula) => new string(cedula.Where(c => c != '-' && !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>Escapa para CSV y neutraliza inyeccion de formulas en valores de texto.</summary>
    private static string Celda(string s)
    {
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
