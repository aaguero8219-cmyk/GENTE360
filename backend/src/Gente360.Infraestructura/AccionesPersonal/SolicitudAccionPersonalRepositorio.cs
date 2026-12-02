using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>Crear (con snapshot de la cadena), consultas y cancelar (T3); Bandeja, Aprobar y Rechazar (transaccionales) llegan en T4.</summary>
public sealed class SolicitudAccionPersonalRepositorio(Gente360DbContext db) : ISolicitudAccionPersonalRepositorio
{
    public async Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inst = solicitud.InstitucionId;

        // SNAPSHOT: copia (orden, aprobador) de la cadena vigente del tipo; despues la solicitud ya no depende de la configuracion.
        var pasos = await (
            from t in db.TiposAccionPersonal.AsNoTracking()
            join p in db.PasosAprobacionTipo.AsNoTracking() on new { Id = t.TipoAprobacionId, t.InstitucionId } equals new { Id = p.TipoAprobacionId, p.InstitucionId }
            where t.InstitucionId == inst && t.Id == solicitud.TipoAccionPersonalId
            orderby p.Orden, p.AprobadorPersonaId
            select new { p.Orden, p.AprobadorPersonaId }).ToListAsync(ct);
        if (pasos.Count == 0) throw new InvalidOperationException("El tipo de aprobaci\u00f3n no tiene pasos.");

        db.SolicitudesAccionPersonal.Add(solicitud);
        await db.SaveChangesAsync(ct);
        db.AprobacionesAccion.AddRange(pasos.Select(p => new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = solicitud.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacion.Pendiente,
        }));
        Registrar(inst, solicitud.Id, "accion_personal_propuesta", usuarioId, new
        {
            personaId = solicitud.PersonaId, tipoAccionPersonalId = solicitud.TipoAccionPersonalId,
            fechaEfectiva = solicitud.FechaEfectiva.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            pasos = pasos.Select(p => new { orden = p.Orden, aprobadorPersonaId = p.AprobadorPersonaId }),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return solicitud.Id;
    }

    public async Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var s = await db.SolicitudesAccionPersonal.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return null;
        var cadena = await db.AprobacionesAccion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        return new SolicitudAccionDetalle(s, cadena);
    }

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitadoPor == solicitadoPor)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<(IReadOnlyList<ItemBandejaAccion> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default)
    {
        if (!todas && personaAprobadoraId is null) return ([], 0);
        var consulta =
            from s in db.SolicitudesAccionPersonal.AsNoTracking()
            join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
            join t in db.TiposAccionPersonal.AsNoTracking() on s.TipoAccionPersonalId equals t.Id
            where s.InstitucionId == inst && p.InstitucionId == inst && t.InstitucionId == inst
                  && s.Estado == EstadoSolicitudAccion.EnAprobacion
                  // el admin ve todas; el aprobador solo si le toca el NIVEL ACTUAL (una fila Pendiente en Orden==NivelActual)
                  && (todas || db.AprobacionesAccion.Any(a => a.InstitucionId == inst && a.SolicitudId == s.Id
                        && a.Orden == s.NivelActual && a.AprobadorPersonaId == personaAprobadoraId!.Value
                        && a.Estado == EstadoPasoAprobacion.Pendiente))
            orderby s.FechaCreacion, s.Id
            select new
            {
                s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId,
                s.TipoAccionPersonalId, TipoNombre = t.Nombre, s.NivelActual, s.FechaEfectiva, s.FechaCreacion,
            };
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaAccion(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.TipoAccionPersonalId, f.TipoNombre, f.NivelActual, f.FechaEfectiva, f.FechaCreacion)).ToList();
        return (items, total);
    }

    /// <summary>
    /// Aprueba el NIVEL ACTUAL (cualquier aprobador del nivel lo satisface, R2): si no es el ultimo nivel avanza
    /// NivelActual al siguiente orden; si lo es, auto-aplica el nombramiento en la MISMA transaccion. La autorizacion
    /// del actor (nivel actual + separacion de deberes) la resuelve el endpoint; aqui se re-verifica el estado.
    /// </summary>
    public async Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await db.SolicitudesAccionPersonal.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnAprobacion) return ResultadoResolucionAccion.EstadoInvalido;

        var cadena = await db.AprobacionesAccion.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var paso = PasoAMarcar(cadena, sol.NivelActual, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionAccion.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        var ultimoOrden = cadena.Max(c => c.Orden);
        if (sol.NivelActual < ultimoOrden)
        {
            paso.Estado = EstadoPasoAprobacion.Aprobado;
            paso.ResueltoPor = usuarioId;
            paso.Fecha = ahora;
            sol.NivelActual = cadena.Where(c => c.Orden > sol.NivelActual).Min(c => c.Orden); // siguiente orden presente
            Registrar(inst, id, "accion_personal_nivel_aprobado", usuarioId, new { nivel = paso.Orden, nivelActual = sol.NivelActual });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ResultadoResolucionAccion.Resuelta;
        }

        // ultimo nivel: auto-aplicar. Si falla (sin vigente / rango vacio / carrera / solape) la tx se revierte al disponer.
        var aplicacion = await AplicarAsync(inst, sol, usuarioId, ct);
        if (aplicacion != ResultadoResolucionAccion.Resuelta) return aplicacion;

        paso.Estado = EstadoPasoAprobacion.Aprobado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        sol.Estado = EstadoSolicitudAccion.Aprobada;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    public async Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await db.SolicitudesAccionPersonal.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnAprobacion) return ResultadoResolucionAccion.EstadoInvalido;

        var cadena = await db.AprobacionesAccion.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var paso = PasoAMarcar(cadena, sol.NivelActual, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionAccion.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        paso.Estado = EstadoPasoAprobacion.Rechazado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        paso.Motivo = motivo;
        sol.Estado = EstadoSolicitudAccion.Rechazada;
        sol.MotivoRechazo = motivo;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        Registrar(inst, id, "accion_personal_rechazada", usuarioId, new { estado = "Rechazada", nivel = paso.Orden, motivo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    /// <summary>El paso del nivel a marcar: el de la propia persona aprobadora, o (bypass admin) cualquiera pendiente del nivel.</summary>
    private static AprobacionAccion? PasoAMarcar(IReadOnlyList<AprobacionAccion> cadena, int nivelActual, long? personaAprobadoraId)
    {
        var pendientes = cadena.Where(c => c.Orden == nivelActual && c.Estado == EstadoPasoAprobacion.Pendiente).ToList();
        if (pendientes.Count == 0) return null;
        return pendientes.FirstOrDefault(c => personaAprobadoraId is { } pid && c.AprobadorPersonaId == pid) ?? pendientes[0];
    }

    /// <summary>
    /// Aplicacion del nombramiento (espeja CesarAsync): cierra CONDICIONALMENTE el vigente a FechaEfectiva y da de alta
    /// el destino, dejando enlazado NombramientoResultanteId y una bitacora. Devuelve la causa (sin aplicar) si no hay vigente,
    /// el rango quedaria vacio, se perdio la carrera o el nuevo solapa (restriccion de exclusion); el llamador revierte.
    /// NUNCA cambia Persona.Estado (esto no es un cese).
    /// </summary>
    private async Task<ResultadoResolucionAccion> AplicarAsync(long inst, SolicitudAccionPersonal sol, long usuarioId, CancellationToken ct)
    {
        var vigente = await db.Nombramientos.AsNoTracking().FirstOrDefaultAsync(n => n.InstitucionId == inst
            && n.PersonaId == sol.PersonaId && n.VigenciaDesde <= sol.FechaEfectiva
            && (n.VigenciaHasta == null || n.VigenciaHasta > sol.FechaEfectiva), ct);
        if (vigente is null) return ResultadoResolucionAccion.SinVigenteAlAplicar;                           // no hay nombramiento vigente a la fecha efectiva
        if (sol.FechaEfectiva <= vigente.VigenciaDesde) return ResultadoResolucionAccion.RangoVacioAlAplicar; // el rango del cerrado quedaria vacio

        // El destino OCUPA una plaza (espeja el alta de T4). Se valida ANTES de cerrar el vigente: si es invalida,
        // se retorna sin tocar nada y el llamador revierte la tx (el vigente sigue abierto). Calce = Unidad + Clase +
        // Jornada (NO la condicion); la plaza debe existir en la misma institucion y estar Activa.
        if (sol.PlazaIdDestino is not { } plazaId) return ResultadoResolucionAccion.PlazaInvalidaAlAplicar;
        var plaza = await db.Plazas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == inst, ct);
        if (plaza is null || plaza.Estado != EstadoPlaza.Activa
            || plaza.UnidadId != sol.UnidadId || plaza.Clase != sol.Clase || plaza.Jornada != sol.Jornada)
            return ResultadoResolucionAccion.PlazaInvalidaAlAplicar;

        var original = vigente.VigenciaHasta;
        // cierre CONDICIONAL: solo prospera si el vigente sigue como lo leimos (gana el primero ante aplicaciones concurrentes)
        var cerrados = await db.Nombramientos
            .Where(n => n.Id == vigente.Id && n.InstitucionId == inst && n.VigenciaHasta == original)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.VigenciaHasta, (DateOnly?)sol.FechaEfectiva), ct);
        if (cerrados == 0) return ResultadoResolucionAccion.SinVigenteAlAplicar;                         // perdio la carrera

        var nuevo = new Nombramiento
        {
            InstitucionId = inst, PersonaId = sol.PersonaId, Puesto = sol.Puesto, Clase = sol.Clase,
            Especialidad = sol.Especialidad, UnidadId = sol.UnidadId, Jornada = sol.Jornada, Condicion = sol.Condicion,
            NumeroAccionPersonal = sol.NumeroAccionPersonal, VigenciaDesde = sol.FechaEfectiva, VigenciaHasta = sol.VigenciaHastaDestino,
            PlazaId = sol.PlazaIdDestino, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(nuevo);
        try
        {
            await db.SaveChangesAsync(ct); // las restricciones de exclusion rechazan el solape (persona) y la doble ocupacion (plaza) aqui
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ExclusionViolation } pgex)
        {
            // Desambiguar por el nombre de la restriccion: doble ocupacion de la plaza vs. solape de la persona.
            // En ambos casos el llamador no hace commit y la tx se revierte (incluido el cierre del vigente).
            return pgex.ConstraintName == "ex_nombramiento_plaza_ocupacion"
                ? ResultadoResolucionAccion.PlazaOcupadaAlAplicar
                : ResultadoResolucionAccion.TraslapeAlAplicar;
        }

        sol.NombramientoResultanteId = nuevo.Id;
        Registrar(inst, sol.Id, "accion_personal_aplicada", usuarioId,
            new
            {
                nombramientoAnteriorId = vigente.Id, nombramientoNuevoId = nuevo.Id,
                desde = sol.FechaEfectiva.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                puesto = sol.Puesto, clase = sol.Clase, unidadId = sol.UnidadId, jornada = sol.Jornada,
                condicion = sol.Condicion.ToString(), numeroAccionPersonal = sol.NumeroAccionPersonal,
            },
            valorAnterior: new
            {
                id = vigente.Id, puesto = vigente.Puesto, clase = vigente.Clase, unidadId = vigente.UnidadId,
                jornada = vigente.Jornada, condicion = vigente.Condicion.ToString(),
                desde = vigente.VigenciaDesde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                hasta = original?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
        return ResultadoResolucionAccion.Resuelta;
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;

    /// <summary>Cancelacion condicional: solo prospera si la solicitud sigue EnAprobacion (la autorizacion del actor la resuelve el endpoint).</summary>
    public async Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.SolicitudesAccionPersonal.AnyAsync(x => x.InstitucionId == inst && x.Id == id, ct))
            return ResultadoResolucionAccion.NoEncontrada;
        var ahora = DateTimeOffset.UtcNow;
        var n = await db.SolicitudesAccionPersonal
            .Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoSolicitudAccion.EnAprobacion)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Estado, EstadoSolicitudAccion.Cancelada)
                .SetProperty(x => x.ResueltoPor, usuarioId)
                .SetProperty(x => x.FechaResolucion, ahora), ct);
        if (n == 0) return ResultadoResolucionAccion.EstadoInvalido;
        Registrar(inst, id, "accion_personal_cancelada", usuarioId, new { estado = EstadoSolicitudAccion.Cancelada.ToString() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    private void Registrar(long inst, long id, string accion, long usuarioId, object valor, object? valorAnterior = null) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudAccionPersonal).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorAnterior = valorAnterior is null ? null : JsonSerializer.Serialize(valorAnterior),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
