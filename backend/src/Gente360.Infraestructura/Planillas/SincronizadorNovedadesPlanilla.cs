using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>Conteos de una corrida de sincronizacion (van a la bitacora; nunca montos).</summary>
public sealed record ResultadoSincronizacion(int Nuevas, int Versionadas, int SinCambio, int ConError);

/// <summary>Fila de Gente 360 ya armada para planilla: datos (detalle) y su huella SHA-256 hex.</summary>
public sealed record FilaOrigen(OrigenNovedad Origen, string OrigenId, long PersonaId, TipoNovedadPlanilla Tipo, DateOnly FechaRige,
    string DetalleJson, string Huella);

/// <summary>
/// Sincroniza a planilla las novedades de Gente 360 de UNA institucion (HU-PLA-07, R13): nombramientos (el primero de la persona
/// es Ingreso; los demas, Movimiento), ceses y novedades de carrera profesional. Lee primero Gente 360 (sin transaccion) y
/// despues escribe en el esquema planilla (una conexion a la vez); nunca escribe en public ni cambia el estado de entrega de
/// la novedad de carrera (R7). Llave (institucion, origen, origen_id, version): misma huella no inserta nada; huella distinta
/// crea la version siguiente y la anterior pasa a Sustituida. Una fila que no se puede armar o validar queda en Error con su
/// mensaje y la corrida sigue; la siguiente corrida la reintenta. Las corridas de una institucion se serializan con un candado
/// de transaccion.
/// </summary>
public class SincronizadorNovedadesPlanilla(Gente360DbContext general, PlanillasDbContext planillas, TimeProvider reloj)
{
    private const int MensajeMax = 500;

    /// <summary>Datos minimos de una fila origen (siempre disponibles, aun si armarla falla).</summary>
    private sealed record Base(OrigenNovedad Origen, string OrigenId, long PersonaId, TipoNovedadPlanilla Tipo, DateOnly FechaRige, Func<FilaOrigen> Armar);

    public async Task<ResultadoSincronizacion> SincronizarAsync(long inst, CancellationToken ct)
    {
        // 1) Gente 360: solo lectura y sin transaccion.
        var filas = await LeerOrigenAsync(inst, ct);

        // 2) Planilla: candado por institucion, estado actual y escritura en una sola transaccion.
        await using var tx = await planillas.Database.BeginTransactionAsync(ct);
        await planillas.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('planilla.novedades.sincronizar', {inst}))", ct);

        var existentes = await planillas.Novedades.AsTracking()
            .Where(x => x.InstitucionId == inst && x.Origen != OrigenNovedad.Manual)
            .ToListAsync(ct);
        var porLlave = existentes.GroupBy(x => (x.Origen, x.OrigenId)).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Version).ToList());

        var ahora = reloj.GetUtcNow();
        int nuevas = 0, versionadas = 0, sinCambio = 0, conError = 0;
        foreach (var b in filas)
        {
            porLlave.TryGetValue((b.Origen, b.OrigenId), out var versiones);
            var ultima = versiones?[^1];
            var recibida = versiones?.LastOrDefault(x => x.Estado == EstadoNovedad.Recibida);

            FilaOrigen? fila = null;
            string? error = null;
            try
            {
                fila = b.Armar();
                // Lo ya recibido con la misma huella no se vuelve a validar ni a tocar.
                if (ultima is { Estado: EstadoNovedad.Recibida } && ultima.Huella == fila.Huella)
                {
                    sinCambio++;
                    continue;
                }
                Validar(fila);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                error = Recortar(ex.Message);
            }

            if (error is not null)
            {
                conError++;
                if (ultima is { Estado: EstadoNovedad.Error })
                {
                    ultima.Mensaje = error;
                    if (fila is not null) Copiar(ultima, fila);
                }
                else
                {
                    planillas.Novedades.Add(Nueva(inst, b, fila, (ultima?.Version ?? 0) + 1, EstadoNovedad.Error, error, ahora));
                }
                continue;
            }

            if (ultima is { Estado: EstadoNovedad.Error })
            {
                // Reintento exitoso: la misma fila pasa a Recibida y sustituye a la recibida anterior, si la hay.
                Copiar(ultima, fila!);
                ultima.Estado = EstadoNovedad.Recibida;
                ultima.Mensaje = null;
                if (recibida is not null) recibida.Estado = EstadoNovedad.Sustituida;
                if (ultima.Version == 1) nuevas++; else versionadas++;
                continue;
            }

            if (ultima is null)
            {
                planillas.Novedades.Add(Nueva(inst, b, fila, 1, EstadoNovedad.Recibida, null, ahora));
                nuevas++;
                continue;
            }

            // Huella distinta: version siguiente; la recibida anterior queda Sustituida.
            if (recibida is not null) recibida.Estado = EstadoNovedad.Sustituida;
            planillas.Novedades.Add(Nueva(inst, b, fila, ultima.Version + 1, EstadoNovedad.Recibida, null, ahora));
            versionadas++;
        }

        await planillas.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        planillas.ChangeTracker.Clear();
        return new ResultadoSincronizacion(nuevas, versionadas, sinCambio, conError);
    }

    /// <summary>
    /// Validacion de una fila ya armada; lanzar deja la fila en Error con el mensaje de la excepcion. Por defecto rechaza una
    /// fecha de rige vacia o fuera de rango.
    /// </summary>
    protected virtual void Validar(FilaOrigen fila)
    {
        if (fila.FechaRige.Year is < 1900 or > 2999)
            throw new InvalidOperationException($"La fila {fila.Origen} {fila.OrigenId} no tiene una fecha de rige v\u00e1lida.");
    }

    private static void Copiar(NovedadPlanilla n, FilaOrigen f)
    {
        n.DetalleJson = f.DetalleJson;
        n.Huella = f.Huella;
        n.Tipo = f.Tipo;
        n.FechaRige = f.FechaRige;
    }

    private static NovedadPlanilla Nueva(long inst, Base b, FilaOrigen? f, int version, EstadoNovedad estado, string? mensaje, DateTimeOffset ahora) => new()
    {
        InstitucionId = inst, PersonaId = b.PersonaId, Origen = b.Origen, OrigenId = b.OrigenId, Version = version,
        Huella = f?.Huella ?? "", Tipo = f?.Tipo ?? b.Tipo, FechaRige = f?.FechaRige ?? b.FechaRige, DetalleJson = f?.DetalleJson ?? "{}",
        Estado = estado, Mensaje = mensaje, RegistradoEn = ahora,
    };

    private static string Recortar(string mensaje) => mensaje.Length <= MensajeMax ? mensaje : mensaje[..MensajeMax];

    private static string Texto(long id) => id.ToString(CultureInfo.InvariantCulture);

    private async Task<List<Base>> LeerOrigenAsync(long inst, CancellationToken ct)
    {
        var nombramientos = await general.Nombramientos.AsNoTracking().Where(x => x.InstitucionId == inst)
            .OrderBy(x => x.PersonaId).ThenBy(x => x.VigenciaDesde).ThenBy(x => x.Id).ToListAsync(ct);
        var ceses = await general.Ceses.AsNoTracking().Where(x => x.InstitucionId == inst).OrderBy(x => x.Id).ToListAsync(ct);
        var carrera = await general.Novedades.AsNoTracking().Where(x => x.InstitucionId == inst).OrderBy(x => x.Id).ToListAsync(ct);

        var filas = new List<Base>(nombramientos.Count + ceses.Count + carrera.Count);
        var primeros = nombramientos.GroupBy(x => x.PersonaId).Select(g => g.First().Id).ToHashSet();
        foreach (var n in nombramientos)
        {
            var tipo = primeros.Contains(n.Id) ? TipoNovedadPlanilla.Ingreso : TipoNovedadPlanilla.Movimiento;
            filas.Add(new Base(OrigenNovedad.Nombramiento, Texto(n.Id), n.PersonaId, tipo, n.VigenciaDesde, () => Fila(OrigenNovedad.Nombramiento,
                Texto(n.Id), n.PersonaId, tipo, n.VigenciaDesde, new
                {
                    puesto = n.Puesto, clase = n.Clase, especialidad = n.Especialidad, unidadId = n.UnidadId,
                    jornada = n.Jornada, jornadaId = n.JornadaId, condicion = n.Condicion.ToString(), plazaId = n.PlazaId,
                    vigenciaDesde = n.VigenciaDesde, vigenciaHasta = n.VigenciaHasta,
                })));
        }
        foreach (var c in ceses)
            filas.Add(new Base(OrigenNovedad.Cese, Texto(c.Id), c.PersonaId, TipoNovedadPlanilla.Cese, c.Fecha, () => Fila(OrigenNovedad.Cese,
                Texto(c.Id), c.PersonaId, TipoNovedadPlanilla.Cese, c.Fecha, new
                {
                    motivo = c.Motivo, fecha = c.Fecha, nombramientoId = c.NombramientoId,
                })));
        foreach (var k in carrera)
        {
            var tipo = k.Tipo switch
            {
                TipoNovedad.Alta => TipoNovedadPlanilla.CarreraAlta,
                TipoNovedad.Baja => TipoNovedadPlanilla.CarreraBaja,
                _ => TipoNovedadPlanilla.CarreraCambio,
            };
            // Sin el valor en colones: planilla calcula el monto con su propio concepto de carrera.
            filas.Add(new Base(OrigenNovedad.Carrera, Texto(k.Id), k.PersonaId, tipo, k.FechaEfectiva, () => Fila(OrigenNovedad.Carrera,
                Texto(k.Id), k.PersonaId, tipo, k.FechaEfectiva, new
                {
                    tipo = k.Tipo.ToString(), puntos = k.Puntos.ToString("0.####", CultureInfo.InvariantCulture),
                    proporcion = k.Proporcion.ToString("0.####", CultureInfo.InvariantCulture), fechaEfectiva = k.FechaEfectiva,
                    reconocimientoId = k.ReconocimientoId,
                })));
        }
        return filas;
    }

    /// <summary>Detalle en JSON con el orden fijo de los campos; la huella es el SHA-256 hex (minusculas) de ese JSON.</summary>
    private static FilaOrigen Fila(OrigenNovedad origen, string origenId, long personaId, TipoNovedadPlanilla tipo, DateOnly fechaRige,
        object campos)
    {
        var detalle = JsonSerializer.Serialize(campos);
        var huella = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(detalle)));
        return new FilaOrigen(origen, origenId, personaId, tipo, fechaRige, detalle, huella);
    }
}
