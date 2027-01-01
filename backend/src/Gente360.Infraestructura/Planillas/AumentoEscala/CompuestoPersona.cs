using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas.AumentoEscala;

/// <summary>
/// Suma de los pluses de una persona para decidir el traslado a salario global (Inc 38, diseño §7.2 y §12 «carrera»). Solo lectura,
/// una conexión a la vez. Componentes: los de <c>componente_persona</c> aprobados que rigen en A, sin los de plus tipo <c>Puntos</c>;
/// cada uno es su monto fijo o, si no tiene, el calculador del Inc 34 con los valores del plus en la plaza (con la base anterior y
/// con la nueva). Carrera: la última novedad recibida de cada reconocimiento con rige &lt;= A; una baja aporta 0 y las demás
/// <c>puntos × proporción × valor del punto en A</c>. Cada aporte se redondea a 2 decimales y luego se suma.
/// </summary>
internal sealed class CompuestoPersona(PlanillasDbContext planillas, IEstructuraSalarial estructura, IReglasCarrera reglas)
{
    /// <summary>(PlusesAnterior, PlusesProyectado) en A; null si algún componente o la carrera no se pueden calcular.</summary>
    public async Task<(decimal Anterior, decimal Proyectado)?> PlusesAsync(long inst, long personaId, long plazaId, DateOnly a,
        decimal baseAnterior, decimal baseNueva, CancellationToken ct)
    {
        var componentes = (await planillas.ComponentesPersona.AsNoTracking()
                .Where(c => c.InstitucionId == inst && c.PersonaId == personaId && c.Estado == EstadoPropuesta.Aprobado)
                .ToListAsync(ct))
            .Where(c => c.RigeEn(a))
            .ToList();
        var plusIds = componentes.Select(c => c.PlusId).Distinct().ToList();
        var tipos = plusIds.Count == 0
            ? new Dictionary<long, TipoPlus>()
            : await planillas.Pluses.AsNoTracking()
                .Where(p => p.InstitucionId == inst && plusIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Tipo, ct);
        componentes = [.. componentes.Where(c => tipos.TryGetValue(c.PlusId, out var t) && t != TipoPlus.Puntos)];

        decimal anterior = 0m, proyectado = 0m;
        Dictionary<long, IReadOnlyList<ValorColumna>>? valoresPorPlus = null;
        foreach (var c in componentes)
        {
            if (c.Monto is { } fijo)
            {
                anterior += R(fijo);
                proyectado += R(fijo);
                continue;
            }
            valoresPorPlus ??= await ValoresAsync(inst, plazaId, a, ct);
            var valores = valoresPorPlus.GetValueOrDefault(c.PlusId) ?? [];
            var tipo = tipos[c.PlusId];
            var ant = CalculadorPlusPuesto.Calcular(tipo, valores, baseAnterior, EsquemaSalarial.Compuesto, c.Cantidad);
            var proy = CalculadorPlusPuesto.Calcular(tipo, valores, baseNueva, EsquemaSalarial.Compuesto, c.Cantidad);
            if (ant is null || proy is null) return null;
            anterior += R(ant.Value);
            proyectado += R(proy.Value);
        }

        if (await CarreraAsync(inst, personaId, a, ct) is not { } carrera) return null;
        return (anterior + carrera, proyectado + carrera);
    }

    /// <summary>Valores vigentes en A de las columnas de cada plus asignado a la plaza (solo columnas con valor).</summary>
    private async Task<Dictionary<long, IReadOnlyList<ValorColumna>>> ValoresAsync(long inst, long plazaId, DateOnly a, CancellationToken ct)
    {
        var puestos = await estructura.PuestosAsync(inst, [plazaId], a, ct);
        var resultado = new Dictionary<long, IReadOnlyList<ValorColumna>>();
        if (!puestos.TryGetValue(plazaId, out var puesto)) return resultado;
        foreach (var p in puesto.Pluses)
            resultado[p.PlusId] = [.. p.Columnas.Where(c => c.Valor != null).Select(c => new ValorColumna(c.TipoDato, c.Valor!.Modo, c.Valor.Numero))];
        return resultado;
    }

    /// <summary>Aporte de carrera profesional vigente en A; null si no se puede calcular (detalle ilegible o sin valor del punto).</summary>
    private async Task<decimal?> CarreraAsync(long inst, long personaId, DateOnly a, CancellationToken ct)
    {
        var novedades = await planillas.Novedades.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PersonaId == personaId && n.Origen == OrigenNovedad.Carrera
                && n.Estado == EstadoNovedad.Recibida && n.AnuladaEn == null && n.FechaRige <= a)
            .Select(n => new { n.Id, n.OrigenId, n.Version, n.FechaRige, n.DetalleJson })
            .ToListAsync(ct);
        if (novedades.Count == 0) return 0m;

        var vigentes = new List<(decimal Puntos, decimal Proporcion)>();
        var leidas = new List<(string Llave, DateOnly Rige, int Version, long Id, bool Baja, decimal Puntos, decimal Proporcion)>();
        foreach (var n in novedades)
        {
            if (Leer(n.DetalleJson) is not { } d) return null;
            leidas.Add((d.Reconocimiento is { } r ? "r:" + r.ToString(CultureInfo.InvariantCulture) : "o:" + n.OrigenId, n.FechaRige, n.Version, n.Id,
                d.Baja, d.Puntos, d.Proporcion));
        }
        foreach (var g in leidas.GroupBy(x => x.Llave))
        {
            var ultima = g.OrderByDescending(x => x.Rige).ThenByDescending(x => x.Version).ThenByDescending(x => x.Id).First();
            if (!ultima.Baja) vigentes.Add((ultima.Puntos, ultima.Proporcion));
        }
        if (vigentes.Count == 0) return 0m;

        if (await reglas.ValorPuntoVigenteAsync(a, ct) is not { } valor) return null;
        return vigentes.Sum(v => R(v.Puntos * v.Proporcion * valor.Monto));
    }

    /// <summary>
    /// Detalle de una novedad de carrera tal como lo arma <see cref="SincronizadorNovedadesPlanilla"/>: <c>tipo</c> (Alta, Baja,
    /// Cambio), <c>puntos</c> y <c>proporcion</c> como texto invariante, <c>reconocimientoId</c> numérico o nulo.
    /// </summary>
    private static (bool Baja, decimal Puntos, decimal Proporcion, long? Reconocimiento)? Leer(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var raiz = doc.RootElement;
            if (!raiz.TryGetProperty("tipo", out var tipo) || tipo.ValueKind != JsonValueKind.String) return null;
            var baja = tipo.GetString() == "Baja";
            if (Numero(raiz, "puntos") is not { } puntos || Numero(raiz, "proporcion") is not { } proporcion) return null;
            long? reconocimiento = raiz.TryGetProperty("reconocimientoId", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt64() : null;
            return (baja, puntos, proporcion, reconocimiento);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? Numero(JsonElement raiz, string nombre)
    {
        if (!raiz.TryGetProperty(nombre, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDecimal(),
            JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }

    private static decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
