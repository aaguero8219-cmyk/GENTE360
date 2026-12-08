using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Genera el DIGEST diario de pendientes (seccion 9 del diseno): por cada aprobador/jefe con pendientes de
/// aprobacion, UNA notificacion <c>pendiente_digest</c> con el conteo de las 3 bandejas (vacaciones + permisos +
/// acciones de personal), encolada a Correo. Se corre UNA vez al dia: el cursor <c>FechaDigest</c> evita repetir.
/// Idempotente por <c>digest:&lt;usuario&gt;:&lt;fecha&gt;</c>. Solo LEE las tablas transaccionales (no las modifica).
///
/// Alcance de "aprobador": (1) acciones de personal = la persona aprobadora del NIVEL ACTUAL (paso Pendiente en
/// <c>Orden==NivelActual</c>); (2) vacaciones y permisos = el aprobador DESIGNADO (tabla <c>aprobador_vacaciones</c>,
/// compartida por ambos modulos), que cubre su(s) unidad(es) designada(s) y todas sus descendientes. El respaldo
/// central por poblacion (rol con permiso .aprobar) NO entra al digest en v1: ese camino se atiende por la bandeja;
/// el digest es un recordatorio best-effort (at-least-once), sin impacto de datos si falta/sobra un aviso (seccion 5.5).
/// </summary>
public sealed class GeneradorDigest(
    Gente360DbContext db,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ICursorNotificacionRepositorio cursores)
{
    public async Task<int> GenerarDigestAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var cursor = await cursores.ObtenerOCrearAsync(inst, ct);
        if (cursor.FechaDigest == hoy) return 0; // ya se genero hoy: no repetir

        // Conteo por persona aprobadora: (vacaciones, permisos, acciones).
        var porPersona = new Dictionary<long, (int Vac, int Perm, int Acc, int He)>();
        void Sumar(long persona, int vac, int perm, int acc, int he = 0)
        {
            var c = porPersona.GetValueOrDefault(persona);
            porPersona[persona] = (c.Vac + vac, c.Perm + perm, c.Acc + acc, c.He + he);
        }

        // (1) Acciones de personal: aprobador del nivel actual de cada solicitud EnAprobacion.
        var acciones = await (
            from a in db.AprobacionesAccion.AsNoTracking()
            join s in db.SolicitudesAccionPersonal.AsNoTracking() on a.SolicitudId equals s.Id
            where a.InstitucionId == inst && s.InstitucionId == inst
                && s.Estado == EstadoSolicitudAccion.EnAprobacion
                && a.Orden == s.NivelActual && a.Estado == EstadoPasoAprobacion.Pendiente
            group a by a.AprobadorPersonaId into g
            select new { Persona = g.Key, Total = g.Count() }).ToListAsync(ct);
        foreach (var r in acciones) Sumar(r.Persona, 0, 0, r.Total);

        // (1b) Horas extra (Inc 16): igual que acciones; aprobador del nivel actual de cada solicitud EnAprobacion.
        var horasExtra = await (
            from a in db.AprobacionesHoraExtra.AsNoTracking()
            join s in db.SolicitudesHoraExtra.AsNoTracking() on a.SolicitudId equals s.Id
            where a.InstitucionId == inst && s.InstitucionId == inst
                && s.Estado == EstadoSolicitudHoraExtra.EnAprobacion
                && a.Orden == s.NivelActual && a.Estado == EstadoPasoAprobacionHE.Pendiente
            group a by a.AprobadorPersonaId into g
            select new { Persona = g.Key, Total = g.Count() }).ToListAsync(ct);
        foreach (var r in horasExtra) Sumar(r.Persona, 0, 0, 0, r.Total);

        // (2)(3) Vacaciones y permisos: por aprobador designado (su unidad y descendientes).
        var designaciones = await db.AprobadoresVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst)
            .Select(x => new { x.PersonaId, x.UnidadId }).ToListAsync(ct);
        if (designaciones.Count > 0)
        {
            var arbol = await ArbolUnidadesAsync(inst, ct);
            var vacPorUnidad = await ConteoVacacionesPorUnidadAsync(inst, ct);
            var permPorUnidad = await ConteoPermisosPorUnidadAsync(inst, ct);

            var unidadesPorPersona = new Dictionary<long, HashSet<long>>();
            foreach (var des in designaciones)
            {
                if (!unidadesPorPersona.TryGetValue(des.PersonaId, out var set))
                    unidadesPorPersona[des.PersonaId] = set = [];
                set.Add(des.UnidadId);
                if (arbol.TryGetValue(des.UnidadId, out var u))
                    foreach (var d in u.Descendientes()) set.Add(d.Id);
            }

            foreach (var (persona, unidades) in unidadesPorPersona)
            {
                var vac = unidades.Sum(u => vacPorUnidad.GetValueOrDefault(u));
                var perm = unidades.Sum(u => permPorUnidad.GetValueOrDefault(u));
                if (vac > 0 || perm > 0) Sumar(persona, vac, perm, 0);
            }
        }

        // Un digest por usuario de cada persona con >= 1 pendiente (persona->usuarios es 0..n; se avisa a todos).
        var creadas = 0;
        var fecha = hoy.ToString("yyyy-MM-dd");
        var espec = CatalogoTiposNotificacion.Para("pendiente_digest");
        var severidad = espec?.Severidad ?? SeveridadNotificacion.Info;

        foreach (var (persona, c) in porPersona)
        {
            var total = c.Vac + c.Perm + c.Acc + c.He;
            if (total == 0) continue;
            var usuarios = await db.Usuarios.Where(u => u.PersonaId == persona && u.InstitucionId == inst)
                .Select(u => u.Id).ToListAsync(ct);
            var cuerpo = Cuerpo(total, c.Vac, c.Perm, c.Acc, c.He);

            foreach (var uid in usuarios)
            {
                var n = new Notificacion
                {
                    InstitucionId = inst,
                    UsuarioId = uid,
                    Tipo = "pendiente_digest",
                    Severidad = severidad,
                    Titulo = "Pendientes de aprobaci\u00f3n",
                    Cuerpo = cuerpo,
                    Ruta = "/portal",
                    EntidadTipo = null,
                    EntidadId = null,
                    ClaveDedup = $"digest:{uid}:{fecha}",
                    Leida = false,
                    FechaCreacion = ahora,
                };
                if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
                {
                    creadas++;
                    if (espec is not null && espec.Canales.Count > 0)
                        await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
                }
            }
        }

        cursor.FechaDigest = hoy;
        await cursores.GuardarCursorAsync(inst, cursor, ct);
        return creadas;
    }

    private static string Cuerpo(int total, int vac, int perm, int acc, int he) => he == 0
        ? $"Tienes {total} pendientes de aprobaci\u00f3n: {vac} de vacaciones, {perm} de permisos y {acc} de acciones de personal."
        : $"Tienes {total} pendientes de aprobaci\u00f3n: {vac} de vacaciones, {perm} de permisos, {acc} de acciones de personal y {he} de horas extra.";

    /// <summary>Solicitudes de vacaciones Solicitada, agrupadas por la unidad de la persona (ignora las sin unidad).</summary>
    private async Task<Dictionary<long, int>> ConteoVacacionesPorUnidadAsync(long inst, CancellationToken ct) =>
        await (from s in db.SolicitudesVacaciones.AsNoTracking()
               join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
               where s.InstitucionId == inst && p.InstitucionId == inst
                   && s.Estado == EstadoSolicitud.Solicitada && p.UnidadId != null
               group s by p.UnidadId!.Value into g
               select new { Unidad = g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => x.Unidad, x => x.Total, ct);

    /// <summary>Solicitudes de permiso Solicitada, agrupadas por la unidad de la persona (ignora las sin unidad).</summary>
    private async Task<Dictionary<long, int>> ConteoPermisosPorUnidadAsync(long inst, CancellationToken ct) =>
        await (from s in db.SolicitudesPermiso.AsNoTracking()
               join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
               where s.InstitucionId == inst && p.InstitucionId == inst
                   && s.Estado == EstadoSolicitudPermiso.Solicitada && p.UnidadId != null
               group s by p.UnidadId!.Value into g
               select new { Unidad = g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => x.Unidad, x => x.Total, ct);

    /// <summary>Arbol de unidades de la institucion en memoria con Padre/Hijos enlazados (misma tecnica que el motor de aprobacion).</summary>
    private async Task<Dictionary<long, Unidad>> ArbolUnidadesAsync(long inst, CancellationToken ct)
    {
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst).ToListAsync(ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades) { u.Hijos.Clear(); u.Padre = null; }
        foreach (var u in unidades)
            if (u.PadreId is long p && porId.TryGetValue(p, out var padre)) { padre.Hijos.Add(u); u.Padre = padre; }
        return porId;
    }
}
