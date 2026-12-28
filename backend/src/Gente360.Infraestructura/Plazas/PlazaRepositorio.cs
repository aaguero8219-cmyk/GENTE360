using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Plazas;

/// <summary>
/// Repositorio transaccional de plazas presupuestadas. REGLA: toda consulta filtra explicitamente por
/// <c>InstitucionId == inst</c> ademas de la RLS (doble barrera multi-institucion). Cada escritura carga la
/// plaza, evalua <see cref="ReglasPlaza.PuedeMover"/> con la ocupacion al corte, muta la fila, inserta un
/// <see cref="MovimientoPlaza"/> (snapshot posterior a la mutacion) y una <see cref="Bitacora"/> en UNA
/// transaccion. La tabla movimiento_plaza es append-only (solo SELECT/INSERT para el rol de la app).
/// </summary>
public sealed class PlazaRepositorio(Gente360DbContext db) : IPlazaRepositorio
{
    private const string SinUnidad = "(sin unidad)";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ Alta

    public async Task<(ResultadoPlaza, Plaza?)> CrearAsync(long inst, long? usuarioId, PlazaAltaDatos datos, CancellationToken ct = default)
    {
        // Validacion previa del numero duplicado (el indice unico (institucion_id, numero) es la barrera dura).
        if (await db.Plazas.AnyAsync(p => p.InstitucionId == inst && p.Numero == datos.Numero, ct))
            return (ResultadoPlaza.NumeroDuplicado, null);
        // La unidad debe ser de la misma institucion (la FK compuesta no respeta RLS): unidad ajena / inexistente -> UnidadInvalida.
        if (datos.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == inst, ct))
            return (ResultadoPlaza.UnidadInvalida, null);
        if (datos.Clasificacion is { } cl && !await ClasificacionValidaAsync(inst, cl, ct))
            return (ResultadoPlaza.ClasificacionInvalida, null);
        if (!await JornadaValidaAsync(inst, datos.JornadaId, ct)) return (ResultadoPlaza.JornadaInvalida, null);

        var plaza = new Plaza
        {
            InstitucionId = inst,
            Numero = datos.Numero,
            Clase = datos.Clase,
            Jornada = datos.Jornada,
            JornadaId = datos.JornadaId,
            UnidadId = datos.UnidadId,
            Condicion = datos.Condicion,
            CategoriaSalarial = datos.CategoriaSalarial,
            MontoBase = datos.MontoBase,
            Partida = datos.Partida,
            ClaseDePuestoId = datos.Clasificacion?.ClaseDePuestoId,
            EspecialidadId = datos.Clasificacion?.EspecialidadId,
            CategoriaSalarialId = datos.Clasificacion?.CategoriaSalarialId,
            Programa = datos.Clasificacion?.Programa,
            Subprograma = datos.Clasificacion?.Subprograma,
            Actividad = datos.Clasificacion?.Actividad,
            Subpartida = datos.Clasificacion?.Subpartida,
            FuenteFinanciamiento = datos.Clasificacion?.FuenteFinanciamiento,
            Estado = EstadoPlaza.Activa,
            FechaCreacion = DateTimeOffset.UtcNow,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Plazas.Add(plaza);
            await db.SaveChangesAsync(ct); // el indice unico rechaza el numero duplicado aqui (carrera)
            db.MovimientosPlaza.Add(Snapshot(plaza, TipoMovimientoPlaza.Creacion, datos.Justificacion, datos.Fecha, usuarioId));
            db.Bitacora.Add(Auditoria(inst, usuarioId, plaza, TipoMovimientoPlaza.Creacion));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (ResultadoPlaza.Ok, plaza);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (ResultadoPlaza.NumeroDuplicado, null);
        }
    }

    // ------------------------------------------------------------------ Movimientos tipados

    public Task<ResultadoPlaza> TrasladarAsync(long inst, long? usuarioId, long plazaId, long? unidadId, string justificacion, DateOnly fecha, CancellationToken ct = default) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.Traslado, justificacion, fecha, async plaza =>
        {
            if (unidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == inst, ct))
                return ResultadoPlaza.UnidadInvalida; // unidad de otra institucion / inexistente
            plaza.UnidadId = unidadId;
            return null;
        }, ct);

    public Task<ResultadoPlaza> ReclasificarAsync(long inst, long? usuarioId, long plazaId, string clase, string jornada, Condicion condicion, string justificacion, DateOnly fecha, ClasificacionPlaza? clasificacion = null, CancellationToken ct = default, long? jornadaId = null) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.Reclasificacion, justificacion, fecha, async plaza =>
        {
            if (!await JornadaValidaAsync(inst, jornadaId, ct)) return ResultadoPlaza.JornadaInvalida;
            // Si cambia el texto de la jornada, la catalogada anterior deja de valer: queda la indicada o ninguna.
            if (jornadaId is not null || plaza.Jornada != jornada) plaza.JornadaId = jornadaId;
            plaza.Clase = clase;
            plaza.Jornada = jornada;
            plaza.Condicion = condicion;
            if (await AplicarClasificacionAsync(inst, plaza, clasificacion, ct) is { } f1) return f1;
            return null;
        }, ct);

    public Task<ResultadoPlaza> CambiarPresupuestoAsync(long inst, long? usuarioId, long plazaId, string? categoria, decimal? monto, string? partida, string justificacion, DateOnly fecha, ClasificacionPlaza? clasificacion = null, CancellationToken ct = default) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.CambioPresupuesto, justificacion, fecha, async plaza =>
        {
            plaza.CategoriaSalarial = categoria;
            plaza.MontoBase = monto;
            plaza.Partida = partida;
            if (await AplicarClasificacionAsync(inst, plaza, clasificacion, ct) is { } f2) return f2;
            return null;
        }, ct);

    public Task<ResultadoPlaza> CongelarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.Congelamiento, justificacion, fecha, plaza =>
        {
            plaza.Estado = EstadoPlaza.Congelada;
            return Task.FromResult<ResultadoPlaza?>(null);
        }, ct);

    public Task<ResultadoPlaza> ReactivarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.Reactivacion, justificacion, fecha, plaza =>
        {
            plaza.Estado = EstadoPlaza.Activa;
            return Task.FromResult<ResultadoPlaza?>(null);
        }, ct);

    public Task<ResultadoPlaza> EliminarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default) =>
        MoverAsync(inst, usuarioId, plazaId, TipoMovimientoPlaza.Eliminacion, justificacion, fecha, plaza =>
        {
            plaza.Estado = EstadoPlaza.Eliminada;
            return Task.FromResult<ResultadoPlaza?>(null);
        }, ct);

    /// <summary>
    /// Nucleo comun de una escritura: cargar plaza (misma institucion) -> ocupacion al corte ->
    /// <see cref="ReglasPlaza.PuedeMover"/> -> mutar -> snapshot + bitacora, todo en una transaccion.
    /// <paramref name="mutar"/> aplica los cambios y devuelve un <see cref="ResultadoPlaza"/> de error si la
    /// entrada es invalida (por ejemplo <see cref="ResultadoPlaza.UnidadInvalida"/>), o null si todo esta bien.
    /// </summary>
    private async Task<ResultadoPlaza> MoverAsync(long inst, long? usuarioId, long plazaId, TipoMovimientoPlaza tipo,
        string justificacion, DateOnly fecha, Func<Plaza, Task<ResultadoPlaza?>> mutar, CancellationToken ct)
    {
        var plaza = await db.Plazas.FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == inst, ct);
        if (plaza is null) return ResultadoPlaza.NoEncontrada;

        var ocupada = await OcupadaEnAsync(inst, plazaId, fecha, ct);
        var regla = ReglasPlaza.PuedeMover(tipo, plaza.Estado, ocupada);
        if (regla != ResultadoReglaPlaza.Ok) return Mapear(regla);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await mutar(plaza) is { } fallo) { await tx.RollbackAsync(ct); return fallo; }
        db.MovimientosPlaza.Add(Snapshot(plaza, tipo, justificacion, fecha, usuarioId));
        db.Bitacora.Add(Auditoria(inst, usuarioId, plaza, tipo));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoPlaza.Ok;
    }

    private static ResultadoPlaza Mapear(ResultadoReglaPlaza r) => r switch
    {
        ResultadoReglaPlaza.PlazaEliminada => ResultadoPlaza.PlazaEliminada,
        ResultadoReglaPlaza.RequiereVacante => ResultadoPlaza.RequiereVacante,
        _ => ResultadoPlaza.ReglaInvalida, // YaCongelada / NoCongelada
    };

    /// <summary>Ocupada al corte: existe un nombramiento con ese plaza_id vigente en [desde, hasta).</summary>
    private Task<bool> OcupadaEnAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct) =>
        db.Nombramientos.AsNoTracking().AnyAsync(n => n.InstitucionId == inst && n.PlazaId == plazaId
            && n.VigenciaDesde <= corte && (n.VigenciaHasta == null || n.VigenciaHasta > corte), ct);

    // ------------------------------------------------------------------ Listado / detalle

    public async Task<PlazaPagina> ListarAsync(long inst, FiltroPlazas filtro, DateOnly corte, CancellationToken ct = default)
    {
        var ocupantes = await OcupantesEnAsync(inst, corte, ct);
        var ocupadas = ocupantes.Keys.ToHashSet();

        var q = db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst);
        if (!string.IsNullOrWhiteSpace(filtro.Numero))
            q = q.Where(p => EF.Functions.ILike(p.Numero, "%" + filtro.Numero + "%"));
        if (!string.IsNullOrWhiteSpace(filtro.Clase))
            q = q.Where(p => EF.Functions.ILike(p.Clase, "%" + filtro.Clase + "%"));
        if (filtro.UnidadId is { } uid) q = q.Where(p => p.UnidadId == uid);
        if (filtro.Estado is { } est) q = q.Where(p => p.Estado == est);
        if (string.Equals(filtro.Ocupacion, "ocupada", StringComparison.OrdinalIgnoreCase))
            q = q.Where(p => ocupadas.Contains(p.Id));
        else if (string.Equals(filtro.Ocupacion, "vacante", StringComparison.OrdinalIgnoreCase))
            q = q.Where(p => !ocupadas.Contains(p.Id));

        var total = await q.CountAsync(ct);
        var pagina = filtro.Pagina < 1 ? 1 : filtro.Pagina;
        var tamano = filtro.Tamano is < 1 or > 200 ? 50 : filtro.Tamano;
        var plazas = await q.OrderBy(p => p.Numero).ThenBy(p => p.Id)
            .Skip((pagina - 1) * tamano).Take(tamano).ToListAsync(ct);

        var items = plazas.Select(p => new PlazaFila(
            p.Id, p.Numero, p.Clase, p.Jornada, p.UnidadId, p.Condicion, p.CategoriaSalarial, p.MontoBase, p.Partida,
            p.Estado, ocupantes.GetValueOrDefault(p.Id))).ToList();
        return new PlazaPagina(items, total);
    }

    public async Task<PlazaDetalle?> DetalleAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default)
    {
        var plaza = await db.Plazas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == inst, ct);
        if (plaza is null) return null;
        var ocupante = (await OcupantesEnAsync(inst, corte, ct)).GetValueOrDefault(plazaId);
        var movimientos = await db.MovimientosPlaza.AsNoTracking()
            .Where(m => m.InstitucionId == inst && m.PlazaId == plazaId)
            .OrderBy(m => m.Fecha).ThenBy(m => m.FechaCreacion).ThenBy(m => m.Id)
            .ToListAsync(ct);
        return new PlazaDetalle(plaza, ocupante, movimientos);
    }

    /// <summary>
    /// Ocupante vigente al corte por plaza (plaza_id -> persona del nombramiento + su vigencia). Las exclusiones garantizan a lo
    /// sumo un ordinario y un sustituto por plaza al corte (Inc 30): el ocupante es el ordinario si existe, si no el sustituto;
    /// cuando coexisten (propietario ausente cubierto) el sustituto va aparte en <see cref="PlazaOcupante.Sustituto"/>.
    /// </summary>
    private async Task<Dictionary<long, PlazaOcupante>> OcupantesEnAsync(long inst, DateOnly corte, CancellationToken ct)
    {
        var filas = await (
            from n in db.Nombramientos.AsNoTracking()
            join p in db.Personas.AsNoTracking() on n.PersonaId equals p.Id
            where n.InstitucionId == inst && n.PlazaId != null
                && n.VigenciaDesde <= corte && (n.VigenciaHasta == null || n.VigenciaHasta > corte)
            select new { PlazaId = n.PlazaId!.Value, n.EsSustitucion, p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido, n.VigenciaDesde, n.VigenciaHasta })
            .ToListAsync(ct);
        return filas.GroupBy(x => x.PlazaId).ToDictionary(g => g.Key, g =>
        {
            var o = g.FirstOrDefault(x => !x.EsSustitucion);
            var s = g.FirstOrDefault(x => x.EsSustitucion);
            var sustituto = s is null ? null
                : new PlazaOcupante(s.Id, NombreCompleto(s.Nombre, s.PrimerApellido, s.SegundoApellido), s.VigenciaDesde, s.VigenciaHasta);
            return o is null ? sustituto!
                : new PlazaOcupante(o.Id, NombreCompleto(o.Nombre, o.PrimerApellido, o.SegundoApellido), o.VigenciaDesde, o.VigenciaHasta, sustituto);
        });
    }

    // ------------------------------------------------------------------ Dotacion

    public async Task<IReadOnlyList<PlazaDotacionUnidad>> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default)
    {
        var q = db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Estado != EstadoPlaza.Eliminada);
        if (unidades is not null)
        {
            var ids = unidades.ToArray(); // acotado a unidades concretas (reuso por Mi equipo, Tarea 7)
            q = q.Where(p => p.UnidadId != null && ids.Contains(p.UnidadId.Value));
        }
        var plazas = await q.ToListAsync(ct);

        var ocupadas = (await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PlazaId != null
                && n.VigenciaDesde <= corte && (n.VigenciaHasta == null || n.VigenciaHasta > corte))
            .Select(n => n.PlazaId!.Value).ToListAsync(ct)).ToHashSet();

        var nombres = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst)
            .Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);

        return plazas
            .GroupBy(p => p.UnidadId is { } id && nombres.ContainsKey(id) ? p.UnidadId : null)
            .Select(g => new PlazaDotacionUnidad(
                g.Key,
                g.Key is { } id ? nombres[id] : SinUnidad,
                Plazas: g.Count(),
                Ocupadas: g.Count(p => ocupadas.Contains(p.Id)),
                Vacantes: g.Count(p => p.Estado == EstadoPlaza.Activa && !ocupadas.Contains(p.Id)),
                Congeladas: g.Count(p => p.Estado == EstadoPlaza.Congelada),
                MontoAutorizado: g.Sum(p => p.MontoBase ?? 0m),
                MontoOcupado: g.Where(p => ocupadas.Contains(p.Id)).Sum(p => p.MontoBase ?? 0m)))
            .OrderBy(x => x.Unidad, StringComparer.Ordinal)
            .ToList();
    }

    // ------------------------------------------------------------------ Comunes
    /// <summary>Aplica por MERGE de campo (solo los no nulos; omitir no borra) la clasificacion a la plaza tras validar que los catalogos son de la institucion.</summary>
    private async Task<ResultadoPlaza?> AplicarClasificacionAsync(long inst, Plaza plaza, ClasificacionPlaza? c, CancellationToken ct)
    {
        if (c is null) return null;
        if (!await ClasificacionValidaAsync(inst, c, ct)) return ResultadoPlaza.ClasificacionInvalida;
        plaza.ClaseDePuestoId = c.ClaseDePuestoId ?? plaza.ClaseDePuestoId;
        plaza.EspecialidadId = c.EspecialidadId ?? plaza.EspecialidadId;
        plaza.CategoriaSalarialId = c.CategoriaSalarialId ?? plaza.CategoriaSalarialId;
        plaza.Programa = c.Programa ?? plaza.Programa;
        plaza.Subprograma = c.Subprograma ?? plaza.Subprograma;
        plaza.Actividad = c.Actividad ?? plaza.Actividad;
        plaza.Subpartida = c.Subpartida ?? plaza.Subpartida;
        plaza.FuenteFinanciamiento = c.FuenteFinanciamiento ?? plaza.FuenteFinanciamiento;
        return null;
    }

    private async Task<bool> JornadaValidaAsync(long inst, long? jornadaId, CancellationToken ct) =>
        jornadaId is not { } j || await db.Jornadas.AnyAsync(x => x.Id == j && x.InstitucionId == inst && x.Activo, ct);

    /// <summary>Las FK de catalogo deben existir en la MISMA institucion (la FK compuesta no basta si la peticion miente de inst; doble barrera con RLS).</summary>
    private async Task<bool> ClasificacionValidaAsync(long inst, ClasificacionPlaza c, CancellationToken ct)
    {
        if (c.ClaseDePuestoId is { } clase && !await db.ClasesPuesto.AnyAsync(x => x.Id == clase && x.InstitucionId == inst, ct)) return false;
        if (c.EspecialidadId is { } esp && !await db.EspecialidadesPuesto.AnyAsync(x => x.Id == esp && x.InstitucionId == inst, ct)) return false;
        if (c.CategoriaSalarialId is { } cat && !await db.CategoriasSalariales.AnyAsync(x => x.Id == cat && x.InstitucionId == inst, ct)) return false;
        return true;
    }


    private static MovimientoPlaza Snapshot(Plaza plaza, TipoMovimientoPlaza tipo, string justificacion, DateOnly fecha, long? usuarioId) => new()
    {
        InstitucionId = plaza.InstitucionId,
        PlazaId = plaza.Id,
        Tipo = tipo,
        Fecha = fecha,
        Justificacion = justificacion,
        UnidadId = plaza.UnidadId,
        Clase = plaza.Clase,
        Jornada = plaza.Jornada,
        Condicion = plaza.Condicion,
        CategoriaSalarial = plaza.CategoriaSalarial,
        MontoBase = plaza.MontoBase,
        Partida = plaza.Partida,
        ClaseDePuestoId = plaza.ClaseDePuestoId,
        EspecialidadId = plaza.EspecialidadId,
        CategoriaSalarialId = plaza.CategoriaSalarialId,
        Programa = plaza.Programa,
        Subprograma = plaza.Subprograma,
        Actividad = plaza.Actividad,
        Subpartida = plaza.Subpartida,
        FuenteFinanciamiento = plaza.FuenteFinanciamiento,
        Estado = plaza.Estado,
        RegistradoPor = usuarioId,
        FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static Bitacora Auditoria(long inst, long? usuarioId, Plaza plaza, TipoMovimientoPlaza tipo) => new()
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = "plaza_" + tipo.ToString().ToLowerInvariant(),
        Entidad = "Plaza",
        EntidadId = plaza.Id.ToString(Inv),
        ValorNuevo = $"{{\"numero\":\"{plaza.Numero}\",\"estado\":\"{plaza.Estado}\"}}",
        Fecha = DateTimeOffset.UtcNow,
    };

    private static string NombreCompleto(string? nombre, string? primerApellido, string? segundoApellido) =>
        string.Join(' ', new[] { nombre, primerApellido, segundoApellido }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
