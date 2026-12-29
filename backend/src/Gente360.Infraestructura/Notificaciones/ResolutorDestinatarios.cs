using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Resuelve una <see cref="ReglaDestino"/> a los usuario ids que deben recibir la notificacion.
/// REGLA persona-&gt;usuarios (0..n): <c>usuario.PersonaId == persona</c> en la institucion. Una persona sin
/// cuenta no aporta destinatarios (se omite, sin excepcion); con varias cuentas activas, aporta todas.
/// Doble barrera: cada consulta filtra por <c>InstitucionId == inst</c> ademas de la RLS.
/// NUNCA usa el actor de la bitacora: el sujeto/solicitante sale de la entidad referida.
/// </summary>
public sealed class ResolutorDestinatarios(Gente360DbContext db, IResolutorAprobadorManual? aprobadorManual = null)
{
    public async Task<IReadOnlyList<long>> ResolverAsync(
        long inst, ReglaDestino regla, string entidadTipo, string entidadId, CancellationToken ct = default)
    {
        switch (regla)
        {
            // Solicitante y PersonaDeLaEntidad coinciden para estas entidades: ambas son la persona sujeto
            // (la entidad.PersonaId), nunca el actor que resolvio. La union en el generador deduplica.
            case ReglaDestino.Solicitante:
            case ReglaDestino.PersonaDeLaEntidad:
            {
                var (personaId, _) = await SujetoAsync(inst, entidadTipo, entidadId, ct);
                return personaId is long p ? await UsuariosDePersonaAsync(inst, p, ct) : [];
            }

            case ReglaDestino.JefaturaUnidad:
            {
                var (personaId, unidadEntidad) = await SujetoAsync(inst, entidadTipo, entidadId, ct);
                var unidadId = unidadEntidad ?? (personaId is long p ? await UnidadDePersonaAsync(inst, p, ct) : null);
                if (unidadId is not long u) return [];
                var jefe = await db.Unidades
                    .Where(x => x.Id == u && x.InstitucionId == inst)
                    .Select(x => x.JefaturaPersonaId)
                    .FirstOrDefaultAsync(ct);
                return jefe is long jp ? await UsuariosDePersonaAsync(inst, jp, ct) : [];
            }

            case ReglaDestino.RolConPermiso r:
                return await UsuariosConPermisoAsync(inst, r.Recurso, r.Accion, ct);

            // v1: los tipos de EVENTO de esta tarea no usan AprobadorActual (es para pendientes/digest, Tarea 5).
            // Sin una resolucion limpia de la cadena de aprobacion aqui, se resuelve a vacio: NO se inventa consulta.
            case ReglaDestino.AprobadorActual:
                return [];

            // TODOS los pasos de la cadena de la accion (snapshot por solicitud en AprobacionAccion, que copia
            // PasoAprobacionTipo al crearse). Solo aplica a solicitudaccionpersonal; otra entidad -> vacio.
            case ReglaDestino.AprobadoresDeLaCadena:
            {
                if (entidadTipo != "solicitudaccionpersonal" || !long.TryParse(entidadId, out var solicitudId)) return [];
                var personas = await db.AprobacionesAccion
                    .Where(a => a.SolicitudId == solicitudId && a.InstitucionId == inst)
                    .Select(a => a.AprobadorPersonaId).Distinct().ToListAsync(ct);
                var usuarios = new List<long>();
                foreach (var p in personas) usuarios.AddRange(await UsuariosDePersonaAsync(inst, p, ct));
                return usuarios.Distinct().ToList();
            }

            case ReglaDestino.AprobadorActualCarrera:
            {
                if (entidadTipo != "solicitud_carrera" || !long.TryParse(entidadId, out var solicitudId)) return [];
                var cadena = await Carrera.CadenaCarrera.LeerAsync(db, inst, solicitudId, ct);
                if (cadena.Rechazada || cadena.NivelActual is not { } nivel) return [];
                var usuarios = new List<long>();
                foreach (var p in cadena.Pasos.Where(x => x.Orden == nivel && x.Estado == EstadoPasoAprobacion.Pendiente)) usuarios.AddRange(await UsuariosDePersonaAsync(inst, p.AprobadorPersonaId, ct));
                return usuarios.Distinct().ToList();
            }

            case ReglaDestino.AnalistaCarrera:
            {
                if (entidadTipo != "solicitud_carrera" || !long.TryParse(entidadId, out var solicitudId)) return [];
                var analista = await db.Solicitudes.Where(s => s.Id == solicitudId && s.InstitucionId == inst).Select(s => s.ResponsableEstudioId).FirstOrDefaultAsync(ct);
                return analista is { } a ? [a] : [];
            }

            // Manual de Puestos: la persona aprobadora efectiva (configurada; si inactiva o es el redactor, su jefatura
            // directa). El redactor es el CreadoPor de la version referida. Sin resolutor registrado o sin aprobador -> vacio.
            case ReglaDestino.AprobadorManualPuestos:
            {
                if (aprobadorManual is null) return [];
                var (redactorPersona, _) = await SujetoAsync(inst, entidadTipo, entidadId, ct);
                var aprobador = await aprobadorManual.ResolverAsync(inst, redactorPersona, DateOnly.FromDateTime(DateTime.UtcNow), ct);
                return aprobador is long ap ? await UsuariosDePersonaAsync(inst, ap, ct) : [];
            }

            default:
                return [];
        }
    }

    /// <summary>Persona sujeto (y, cuando aplica, la unidad destino de la propia entidad) de (tipo, id).</summary>
    private async Task<(long? PersonaId, long? UnidadId)> SujetoAsync(long inst, string entidadTipo, string entidadId, CancellationToken ct)
    {
        if (!long.TryParse(entidadId, out var id)) return (null, null);
        switch (entidadTipo)
        {
            // Insumos de planilla: la bitacora ya lleva el id de la persona (este contexto no lee el esquema planilla).
            case "persona_planilla":
                return (id, null);
            case "solicitudvacaciones":
                return (await db.SolicitudesVacaciones.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "solicitudpermiso":
                return (await db.SolicitudesPermiso.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "solicitudaccionpersonal":
            {
                var row = await db.SolicitudesAccionPersonal.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => new { x.PersonaId, x.UnidadId }).FirstOrDefaultAsync(ct);
                return row is null ? (null, null) : (row.PersonaId, row.UnidadId);
            }
            case "nombramiento":
            {
                var row = await db.Nombramientos.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => new { x.PersonaId, x.UnidadId }).FirstOrDefaultAsync(ct);
                return row is null ? (null, null) : (row.PersonaId, row.UnidadId);
            }
            case "solicitudasistencia":
                return (await db.SolicitudesAsistencia.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            // Snapshot diario de asistencia: el sujeto es el funcionario dueno del dia.
            case "diaasistencia":
                return (await db.DiasAsistencia.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "incapacidad":
                return (await db.Incapacidades.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            // Horas extra (Inc 16): el "solicitante" a notificar es el PROPONENTE (la jefatura que pidio la extra), no el
            // funcionario que la trabaja; la unidad es el snapshot de la solicitud.
            case "solicitudhoraextra":
            {
                var row = await db.SolicitudesHoraExtra.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => new { x.ProponentePersonaId, x.UnidadId }).FirstOrDefaultAsync(ct);
                return row is null ? (null, null) : (row.ProponentePersonaId, row.UnidadId);
            }
            // Constancia oficial (Inc 14): el sujeto/solicitante es el FUNCIONARIO dueno de la constancia.
            case "solicitudconstanciaoficial":
                return (await db.SolicitudesConstanciaOficial.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            // Manual de Puestos: el "solicitante" es el REDACTOR (CreadoPor, usuario) de la version; se resuelve a su persona.
            case "descripcion_puesto":
                return (await (from d in db.DescripcionesPuesto
                               join u in db.Usuarios on d.CreadoPor equals u.Id
                               where d.Id == id && d.InstitucionId == inst
                               select u.PersonaId).FirstOrDefaultAsync(ct), null);
            // Carrera Profesional (Inc 27): el sujeto es el funcionario que presento la solicitud.
            case "solicitud_carrera":
                return (await db.Solicitudes.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            // Atestados: la bitacora registra la entidad como el nombre del subtipo en minusculas.
            case "certificacion":
                return (await db.Certificaciones.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "capacitacion":
                return (await db.Capacitaciones.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "gradoacademico":
                return (await db.GradosAcademicos.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "experiencialaboral":
                return (await db.ExperienciasLaborales.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            case "idioma":
                return (await db.Idiomas.Where(x => x.Id == id && x.InstitucionId == inst)
                    .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct), null);
            default:
                return (null, null);
        }
    }

    private async Task<IReadOnlyList<long>> UsuariosDePersonaAsync(long inst, long personaId, CancellationToken ct) =>
        await db.Usuarios.Where(u => u.PersonaId == personaId && u.InstitucionId == inst)
            .Select(u => u.Id).ToListAsync(ct);

    private async Task<long?> UnidadDePersonaAsync(long inst, long personaId, CancellationToken ct) =>
        await db.Personas.Where(p => p.Id == personaId && p.InstitucionId == inst)
            .Select(p => p.UnidadId).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Usuarios de la institucion cuyo rol ACTIVO tiene el permiso (recurso, accion). Espeja la resolucion de
    /// permisos de la app (usuario_rol -&gt; rol activo -&gt; rol_permiso -&gt; permiso). Sin bypass de admin.
    /// Recurso reservado: ademas confirmacion vigente, sin clave temporal ni custodia del recurso (AutorizacionServicio.PuedeReservado).
    /// </summary>
    private async Task<IReadOnlyList<long>> UsuariosConPermisoAsync(long inst, string recurso, string accion, CancellationToken ct)
    {
        var reservado = RecursosReservados.Es(recurso);
        return await db.Usuarios.Where(u => u.InstitucionId == inst
                && u.Roles.Any(ur => ur.Rol.Activo
                    && ur.Rol.Permisos.Any(rp => rp.Permiso.Recurso == recurso && rp.Permiso.Accion == accion))
                && (!reservado || (!u.DebeCambiarClave
                    && u.AccesosReservados.Any(a => a.InstitucionId == inst && a.Recurso == recurso && a.Accion == accion
                        && a.Estado == EstadoAccesoReservado.Confirmado)
                    && !u.CustodiasAcceso!.Any(c => c.InstitucionId == inst && c.Recurso == recurso && c.RetiradoEn == null))))
            .Select(u => u.Id).ToListAsync(ct);
    }
}
