using System.Globalization;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Clasificacion;
using Gente360.Infraestructura.Clasificacion;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Creados = filas guardadas; Existentes = evaluaciones ya cargadas con igual calificacion (idempotente).</summary>
public sealed record ResultadoCargaCsv(int Creados, int Existentes, int Omitidos, IReadOnlyList<ErrorImportacion> Errores);

/// <summary>
/// Carga por CSV de la evaluacion anual (HU-CAR-08) y del salario de referencia (planilla). Misma forma que ImportadorPuntosCarrera: primera fila =
/// encabezados normalizados, guarda anti-inyeccion (= + - @), error por fila sin abortar el lote.
///   Evaluacion: cedula, anio, calificacion (Deficiente|Regular|Bueno|Muy Bueno|Excelente), fuente (opc.), justificacion_excepcion (opc.).
///     Solo insercion: repetir (persona, anio) con la misma calificacion es Existente; con otra distinta es error (no se modifica).
///   Salario: cedula, salario_compuesto_total (&gt; 0, punto decimal), fecha_corte (yyyy-MM-dd, no futura), fuente (opc.). Cada carga agrega un registro; vale el de mayor fecha_corte.
/// </summary>
public sealed class ImportadorEvaluacionSalario(Gente360DbContext db)
{
    private sealed class ErrorFila(string mensaje) : Exception(mensaje);

    public Task<ResultadoCargaCsv> CargarEvaluacionesAsync(long inst, string csv, CancellationToken ct = default) =>
        Procesar(inst, csv, async (v, personaId) =>
        {
            if (!int.TryParse(v.GetValueOrDefault("anio"), NumberStyles.None, CultureInfo.InvariantCulture, out var anio) || anio < 1990 || anio > 2200)
                throw new ErrorFila("El a\u00f1o no es v\u00e1lido.");
            var cal = ParsearCalificacion(v.GetValueOrDefault("calificacion"));
            var fuente = v.GetValueOrDefault("fuente") ?? "CSV";
            if (fuente.Length > 100) throw new ErrorFila("La fuente excede 100 caracteres.");
            var just = v.GetValueOrDefault("justificacion_excepcion");
            if (just is { Length: > 500 }) throw new ErrorFila("La justificaci\u00f3n excede 500 caracteres.");
            var previa = await db.EvaluacionesAnuales.AsNoTracking().FirstOrDefaultAsync(e => e.InstitucionId == inst && e.PersonaId == personaId && e.Anio == anio);
            if (previa is not null)
                return previa.Calificacion == cal ? false
                    : throw new ErrorFila($"Ya existe una evaluaci\u00f3n {anio} con otra calificaci\u00f3n; no se modifica.");
            db.EvaluacionesAnuales.Add(new EvaluacionAnual { InstitucionId = inst, PersonaId = personaId, Anio = anio, Calificacion = cal, Fuente = fuente, JustificacionExcepcion = just });
            return true;
        }, ct);

    public Task<ResultadoCargaCsv> CargarSalariosAsync(long inst, string csv, DateOnly hoy, CancellationToken ct = default) =>
        Procesar(inst, csv, (v, personaId) =>
        {
            if (!decimal.TryParse(v.GetValueOrDefault("salario_compuesto_total"), NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) || monto <= 0 || monto > 999999999999m)
                throw new ErrorFila("El salario compuesto total debe ser un n\u00famero mayor que cero (use punto decimal).");
            if (!DateOnly.TryParseExact(v.GetValueOrDefault("fecha_corte"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var corte))
                throw new ErrorFila("La fecha de corte debe tener formato yyyy-MM-dd.");
            if (corte > hoy) throw new ErrorFila("La fecha de corte no puede ser futura.");
            var fuente = v.GetValueOrDefault("fuente") ?? "CSV";
            if (fuente.Length > 100) throw new ErrorFila("La fuente excede 100 caracteres.");
            db.SalariosReferencia.Add(new SalarioReferencia { InstitucionId = inst, PersonaId = personaId, SalarioCompuestoTotal = monto, FechaCorte = corte, Fuente = fuente });
            return Task.FromResult(true);
        }, ct);

    private async Task<ResultadoCargaCsv> Procesar(long inst, string csv, Func<Dictionary<string, string>, long, Task<bool>> fila, CancellationToken ct)
    {
        var filas = LectorCsv.Leer(csv).ToList();
        if (filas.Count == 0) return new(0, 0, 0, [new(1, "El archivo est\u00e1 vac\u00edo.")]);
        var cab = filas[0].Select(ImportadorPuntosCarrera.Normalizar).ToArray();
        var errores = new List<ErrorImportacion>();
        int creados = 0, existentes = 0, omitidos = 0;
        for (var i = 1; i < filas.Count; i++)
        {
            var celdas = filas[i];
            if (celdas.All(string.IsNullOrWhiteSpace)) { omitidos++; continue; }
            try
            {
                var v = new Dictionary<string, string>();
                for (var j = 0; j < cab.Length && j < celdas.Length; j++)
                {
                    var c = celdas[j].Trim();
                    if (c.Length > 0 && "=+-@".Contains(c[0]))
                        throw new ErrorFila($"La columna '{cab[j]}' empieza con un car\u00e1cter de f\u00f3rmula (= + - @) y se rechaz\u00f3.");
                    if (c.Length > 0) v[cab[j]] = c;
                }
                var cedula = v.GetValueOrDefault("cedula") ?? throw new ErrorFila("La c\u00e9dula es obligatoria.");
                var personaId = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && p.NumeroIdentificacion == cedula)
                    .Select(p => (long?)p.Id).FirstOrDefaultAsync(ct) ?? throw new ErrorFila($"No existe una persona con la c\u00e9dula '{cedula}'.");
                if (await fila(v, personaId)) { await db.SaveChangesAsync(ct); creados++; } else existentes++;
            }
            catch (ErrorFila ex) { db.ChangeTracker.Clear(); errores.Add(new(i, ex.Message)); }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); errores.Add(new(i, "No se pudo guardar la fila (dato duplicado o referencia inv\u00e1lida).")); }
        }
        return new(creados, existentes, omitidos, errores);
    }

    private static CalificacionEvaluacion ParsearCalificacion(string? s)
    {
        var n = ImportadorPuntosCarrera.Normalizar(s ?? "").Replace("_", "");
        return n switch
        {
            "deficiente" => CalificacionEvaluacion.Deficiente,
            "regular" => CalificacionEvaluacion.Regular,
            "bueno" => CalificacionEvaluacion.Bueno,
            "muybueno" => CalificacionEvaluacion.MuyBueno,
            "excelente" => CalificacionEvaluacion.Excelente,
            _ => throw new ErrorFila("La calificaci\u00f3n debe ser Deficiente, Regular, Bueno, Muy Bueno o Excelente."),
        };
    }
}
