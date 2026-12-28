using System.Globalization;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Comun;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>
/// Ausencias del titular en propiedad de una plaza (Inc 30 §6.4, §12.1, §12.5). Cada operación bloquea la fila de la plaza
/// (<c>FOR UPDATE</c>) dentro de su transacción antes de evaluar reglas, igual que las altas de nombramiento: así una
/// ausencia, un reintegro y un alta sobre la misma plaza se serializan. La bitácora se escribe dentro de la misma
/// transacción (patrón de <c>PlazaRepositorio</c>) y lleva solo ids y fechas. Si ya hay una transacción abierta (enganche
/// futuro desde la aplicación de acciones, 08-33) se une a ella y no hace commit.
/// <para>
/// Convención de fechas: <c>Desde</c> y <c>Hasta</c> son inclusivos (<c>Hasta</c> = último día ausente). Una ausencia está
/// activa en F si <c>Desde &lt;= F</c> y (<c>Hasta</c> nulo o <c>F &lt;= Hasta</c>) y la persona aún tiene su nombramiento
/// ordinario vigente en F sobre la plaza. El reintegro recibe el PRIMER día de regreso y guarda <c>Hasta = fecha - 1</c>.
/// </para>
/// </summary>
public sealed class AusenciaTitular(Gente360DbContext db, IReloj? reloj = null) : IAusenciaTitular
{
    private const int MotivoMax = 120;
    private const int ObservacionMax = 1000;
    private readonly IReloj reloj = reloj ?? new RelojCR(TimeProvider.System);

    public async Task<(ResultadoAusencia, AusenciaTitularPlaza?)> RegistrarAsync(long inst, long? usuarioId, long plazaId,
        DateOnly desde, string motivo, string? observacion, CancellationToken ct = default)
    {
        var m = Motivo(motivo);
        var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            if (!await ReglaSustitucion.BloquearPlazaAsync(db, inst, plazaId, ct)) return (ResultadoAusencia.PlazaInexistente, null);

            var hoy = reloj.HoyCR();
            // Ordinarios de la plaza (pocos por plaza): se resuelven en memoria titular, vigencia actual y cierres.
            var ordinarios = await db.Nombramientos.AsNoTracking()
                .Where(n => n.InstitucionId == inst && n.PlazaId == plazaId && !n.EsSustitucion)
                .Select(n => new { n.PersonaId, n.Condicion, n.VigenciaDesde, n.VigenciaHasta })
                .ToListAsync(ct);
            // Sigue siendo titular hoy: tiene un ordinario en Propiedad sobre la plaza que no ha terminado (abierto o con fin
            // posterior a hoy). Un 'desde' anterior al inicio del titular actual cae sobre un titular anterior y se rechaza.
            bool TitularHoy(long persona) => ordinarios.Any(n => n.PersonaId == persona && n.Condicion == Condicion.Propiedad
                && (n.VigenciaHasta == null || n.VigenciaHasta > hoy));

            // Titular = ordinario vigente en 'desde' con condicion Propiedad, que ademas siga siendo el titular hoy.
            var titular = ordinarios.Where(n => n.Condicion == Condicion.Propiedad && n.VigenciaDesde <= desde
                    && (n.VigenciaHasta == null || n.VigenciaHasta > desde))
                .Select(n => (long?)n.PersonaId).FirstOrDefault();
            if (titular is not { } personaId || !TitularHoy(personaId)) return (ResultadoAusencia.SinTitularEnPropiedad, null);

            // Ausencias abiertas de quien ya no es titular (cese o traslado sin reintegro): se cierran el ultimo dia de su
            // ultimo nombramiento ordinario en la plaza (VigenciaHasta es exclusiva), nunca antes de su inicio. Asi una
            // ausencia huerfana no bloquea la plaza para siempre.
            var ahora = DateTimeOffset.UtcNow;
            var abiertas = await db.AusenciasTitularPlaza
                .Where(a => a.InstitucionId == inst && a.PlazaId == plazaId && a.Hasta == null).ToListAsync(ct);
            var huerfanas = abiertas.Where(a => !ordinarios.Any(n => n.PersonaId == a.PersonaId && (n.VigenciaHasta == null || n.VigenciaHasta > hoy))).ToList();
            foreach (var h in huerfanas)
            {
                var ultimoFin = ordinarios.Where(n => n.PersonaId == h.PersonaId && n.VigenciaHasta != null)
                    .Select(n => n.VigenciaHasta!.Value).DefaultIfEmpty(h.Desde.AddDays(1)).Max();
                var fin = ultimoFin.AddDays(-1);
                h.Hasta = fin < h.Desde ? h.Desde : fin;
                h.CerradaPor = usuarioId;
                h.FechaCierre = ahora;
                db.Bitacora.Add(Auditoria(inst, usuarioId, "plaza_ausencia_cerrada_por_cese", plazaId, h));
            }
            if (huerfanas.Count > 0) await db.SaveChangesAsync(ct); // antes del alta: el indice unico es por plaza

            // Solo bloquea la ausencia abierta del titular actual.
            if (abiertas.Any(a => a.PersonaId == personaId && a.Hasta == null)) return (ResultadoAusencia.YaHayAusenciaAbierta, null);

            // Sin traslapes con ausencias anteriores de la misma persona en la plaza: 'desde' debe ser posterior a su Hasta.
            if (await db.AusenciasTitularPlaza.AnyAsync(a => a.InstitucionId == inst && a.PlazaId == plazaId && a.PersonaId == personaId
                    && a.Hasta != null && desde <= a.Hasta, ct))
                return (ResultadoAusencia.FechaInvalida, null);

            var ausencia = new AusenciaTitularPlaza
            {
                InstitucionId = inst, PlazaId = plazaId, PersonaId = personaId, Desde = desde, Motivo = m,
                Observacion = Observacion(observacion), RegistradaPor = usuarioId, FechaRegistro = DateTimeOffset.UtcNow,
            };
            db.AusenciasTitularPlaza.Add(ausencia);
            await db.SaveChangesAsync(ct); // el indice unico parcial (una abierta por plaza) es la barrera dura
            db.Bitacora.Add(Auditoria(inst, usuarioId, "plaza_ausencia_registrada", plazaId, ausencia));
            await db.SaveChangesAsync(ct);
            if (propia is not null) await propia.CommitAsync(ct);
            return (ResultadoAusencia.Ok, ausencia);
        }
        // Solo con transaccion propia (que se revierte al disponerla) se traduce el 23505. Unida a la transaccion de un llamador
        // se relanza: esa transaccion ya quedo abortada en Postgres y el llamador debe revertirla, no seguir como si nada.
        catch (Exception ex) when (propia is not null && Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // La fila rechazada no debe quedar en el tracker del contexto (scoped) para un SaveChanges posterior.
            foreach (var e in db.ChangeTracker.Entries<AusenciaTitularPlaza>().Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
            return (ResultadoAusencia.YaHayAusenciaAbierta, null);
        }
        finally
        {
            if (propia is not null) await propia.DisposeAsync();
        }
    }

    public async Task<ResultadoAusencia> EditarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        string motivo, string? observacion, CancellationToken ct = default)
    {
        var m = Motivo(motivo);
        var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            if (!await ReglaSustitucion.BloquearPlazaAsync(db, inst, plazaId, ct)) return ResultadoAusencia.PlazaInexistente;
            var ausencia = await db.AusenciasTitularPlaza
                .FirstOrDefaultAsync(a => a.Id == ausenciaId && a.InstitucionId == inst && a.PlazaId == plazaId, ct);
            if (ausencia is null) return ResultadoAusencia.AusenciaInexistente;
            if (ausencia.Hasta is not null) return ResultadoAusencia.AusenciaCerrada;

            ausencia.Motivo = m;
            ausencia.Observacion = Observacion(observacion);
            db.Bitacora.Add(Auditoria(inst, usuarioId, "plaza_ausencia_editada", plazaId, ausencia));
            await db.SaveChangesAsync(ct);
            if (propia is not null) await propia.CommitAsync(ct);
            return ResultadoAusencia.Ok;
        }
        finally
        {
            if (propia is not null) await propia.DisposeAsync();
        }
    }

    public async Task<ResultadoAusencia> ReintegrarAsync(long inst, long? usuarioId, long plazaId, long ausenciaId,
        DateOnly fecha, CancellationToken ct = default)
    {
        var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            if (!await ReglaSustitucion.BloquearPlazaAsync(db, inst, plazaId, ct)) return ResultadoAusencia.PlazaInexistente;
            var ausencia = await db.AusenciasTitularPlaza
                .FirstOrDefaultAsync(a => a.Id == ausenciaId && a.InstitucionId == inst && a.PlazaId == plazaId, ct);
            if (ausencia is null) return ResultadoAusencia.AusenciaInexistente;
            if (ausencia.Hasta is not null) return ResultadoAusencia.AusenciaCerrada;
            // 'fecha' es el primer dia de regreso: debe haber al menos un dia ausente (fecha > Desde).
            if (fecha <= ausencia.Desde) return ResultadoAusencia.FechaInvalida;

            // Un sustituto cuya vigencia pasa del dia de regreso bloquea: primero se cierra al interino. Con la vigencia
            // semiabierta, un sustituto con VigenciaHasta = fecha trabaja hasta el ultimo dia ausente y no bloquea.
            if (await db.Nombramientos.AnyAsync(n => n.InstitucionId == inst && n.PlazaId == plazaId && n.EsSustitucion
                    && (n.VigenciaHasta == null || n.VigenciaHasta > fecha), ct))
                return ResultadoAusencia.SustitutoVigente;

            ausencia.Hasta = fecha.AddDays(-1); // ultimo dia ausente (inclusivo)
            ausencia.CerradaPor = usuarioId;
            ausencia.FechaCierre = DateTimeOffset.UtcNow;
            db.Bitacora.Add(Auditoria(inst, usuarioId, "plaza_reintegro_registrado", plazaId, ausencia));
            await db.SaveChangesAsync(ct);
            if (propia is not null) await propia.CommitAsync(ct);
            return ResultadoAusencia.Ok;
        }
        finally
        {
            if (propia is not null) await propia.DisposeAsync();
        }
    }

    private static string Motivo(string motivo)
    {
        var m = motivo?.Trim() ?? "";
        if (m.Length is 0 or > MotivoMax)
            throw new ArgumentException($"El motivo es obligatorio (1 a {MotivoMax} caracteres).", nameof(motivo));
        return m;
    }

    private static string? Observacion(string? observacion)
    {
        var o = observacion?.Trim();
        if (string.IsNullOrEmpty(o)) return null;
        if (o.Length > ObservacionMax)
            throw new ArgumentException($"La observaci\u00f3n admite a lo sumo {ObservacionMax} caracteres.", nameof(observacion));
        return o;
    }

    private static Bitacora Auditoria(long inst, long? usuarioId, string accion, long plazaId, AusenciaTitularPlaza a) => new()
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = "Plaza",
        EntidadId = plazaId.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = string.Create(CultureInfo.InvariantCulture,
            $"{{\"plazaId\":{plazaId},\"ausenciaId\":{a.Id},\"desde\":\"{a.Desde:yyyy-MM-dd}\",\"hasta\":{(a.Hasta is { } h ? $"\"{h:yyyy-MM-dd}\"" : "null")}}}"),
        Fecha = DateTimeOffset.UtcNow,
    };

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
