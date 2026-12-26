using Gente360.Dominio.Carrera;
using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Genera notificaciones de VENCIMIENTO (seccion 9 del diseno): nombramientos a plazo fijo e incapacidades por
/// terminar (reusa <see cref="IEquipoConsulta.VencimientosAsync"/>) y certificaciones por vencer
/// (<c>Certificacion.FechaVencimiento</c>). Cada item avisa UNA vez por BANDA de umbral {30,15,7}: la clave de
/// deduplicacion <c>venc:&lt;tipo&gt;:&lt;entidadId&gt;:&lt;umbral&gt;</c> hace que re-correr el mismo dia en la misma banda no
/// vuelva a avisar, pero entrar a una banda mas estrecha (30 -&gt; 15 -&gt; 7) es una clave nueva y SI re-avisa (intencional).
/// No usa el cursor de bitacora: la idempotencia es puramente la clave de banda. Doble barrera: filtra por institucion.
/// </summary>
public sealed class GeneradorVencimientos(
    Gente360DbContext db,
    IEquipoConsulta equipo,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ResolutorDestinatarios resolutor)
{
    /// <summary>Umbrales en dias, ASCENDENTE: se escoge el mas pequeno en el que cae el item (la banda mas estrecha).</summary>
    private static readonly int[] Umbrales = [7, 15, 30];

    /// <summary>Ventana maxima = el umbral mayor; acota la consulta a lo que podria entrar en alguna banda.</summary>
    private const int VentanaMaxima = 30;

    public async Task<int> GenerarVencimientosAsync(long inst, DateOnly hoy, CancellationToken ct = default)
    {
        var creadas = 0;

        // Nombramientos a plazo fijo e incapacidades por terminar: alcance total de la institucion (unidades: null).
        var venc = await equipo.VencimientosAsync(inst, null, hoy, VentanaMaxima, ct);

        foreach (var n in venc.Nombramientos)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_nombramiento_plazo_fijo", "nombramiento",
                n.PersonaId.ToString(), n.VigenciaHasta, n.UnidadId, n.PersonaId, ct);

        foreach (var i in venc.Incapacidades)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_incapacidad", "incapacidad",
                i.PersonaId.ToString(), i.FechaFin, i.UnidadId, i.PersonaId, ct);

        // Certificaciones con FechaVencimiento dentro de la ventana (consulta propia: no toca ningun repo transaccional).
        var limite = hoy.AddDays(VentanaMaxima);
        var certs = await db.Certificaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.FechaVencimiento != null
                && c.FechaVencimiento >= hoy && c.FechaVencimiento <= limite)
            .Select(c => new { c.Id, c.PersonaId, Fecha = c.FechaVencimiento!.Value })
            .ToListAsync(ct);
        foreach (var c in certs)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_certificacion", "certificacion",
                c.Id.ToString(), c.Fecha, null, c.PersonaId, ct);

        // Capacitaciones con FechaVencimiento (Inc 23) dentro de la ventana; sin fecha no avisan. Si el curso tiene un
        // reconocimiento de carrera que SI avisara (Vigente, con vencimiento y UltimoDiaPago dentro de la ventana de
        // GeneradorVencimientosCarrera) el aviso lo da ese generador y aqui se omite; si no avisara, se conserva este.
        var diasCarrera = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst)
            .Select(p => p.DiasAviso).FirstOrDefaultAsync(ct);
        var ventanaCarrera = hoy.AddDays(diasCarrera is { Length: > 0 } ? diasCarrera.Max() : 180);
        var caps = await db.Capacitaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.FechaVencimiento != null
                && c.FechaVencimiento >= hoy && c.FechaVencimiento <= limite
                && !db.Reconocimientos.Any(r => r.InstitucionId == inst && r.AtestadoTipo == "Capacitacion"
                    && r.AtestadoId == c.Id && r.Estado == EstadoReconocimiento.Vigente && !r.SinVencimiento
                    && r.UltimoDiaPago != null && r.UltimoDiaPago >= hoy && r.UltimoDiaPago <= ventanaCarrera))
            .Select(c => new { c.Id, c.PersonaId, Fecha = c.FechaVencimiento!.Value })
            .ToListAsync(ct);
        foreach (var c in caps)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_capacitacion", "capacitacion",
                c.Id.ToString(), c.Fecha, null, c.PersonaId, ct);

        // Documentos de ingreso registrados (no anulados) que vencen dentro de la ventana.
        var docs = await db.DocumentosIngreso.AsNoTracking()
            .Where(d => d.InstitucionId == inst && d.Estado == EstadoDocumentoIngreso.Registrado
                && d.FechaVencimiento != null && d.FechaVencimiento >= hoy && d.FechaVencimiento <= limite)
            .Select(d => new { d.Id, d.PersonaId, Fecha = d.FechaVencimiento!.Value })
            .ToListAsync(ct);
        foreach (var d in docs)
            creadas += await ProcesarItemAsync(inst, hoy, "venc_documento_ingreso", "documento_ingreso",
                d.Id.ToString(), d.Fecha, null, d.PersonaId, ct);

        return creadas;
    }

    private async Task<int> ProcesarItemAsync(long inst, DateOnly hoy, string tipo, string entidadTipo,
        string entidadId, DateOnly fechaVenc, long? unidadId, long? personaId, CancellationToken ct)
    {
        var umbral = Banda(fechaVenc, hoy);
        if (umbral is null) return 0;
        var espec = CatalogoTiposNotificacion.Para(tipo);
        if (espec is null) return 0;

        var destinatarios = await DestinatariosAsync(inst, espec, unidadId, personaId, ct);
        if (destinatarios.Count == 0) return 0;

        var (titulo, cuerpo, ruta) = Plantilla(tipo);
        var creadas = 0;
        foreach (var uid in destinatarios)
        {
            var n = new Notificacion
            {
                InstitucionId = inst,
                UsuarioId = uid,
                Tipo = tipo,
                Severidad = espec.Severidad,
                Titulo = titulo,
                Cuerpo = cuerpo,
                Ruta = ruta,
                EntidadTipo = entidadTipo,
                EntidadId = entidadId,
                // La clave incluye el usuario destino: el indice unico (institucion, clave_dedup) es por fila, asi que
                // un mismo item que va a varios destinatarios (jefatura + RH, p.ej.) necesita una clave por usuario
                // (igual que la clave de eventos termina en :usuario). La banda {umbral} sigue siendo lo que evita
                // re-avisar el mismo dia y permite re-avisar al entrar a una banda mas estrecha.
                ClaveDedup = $"venc:{tipo}:{entidadId}:{umbral}:{uid}",
                Leida = false,
                FechaCreacion = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            };

            // Idempotencia por banda: solo se encola la entrega cuando la notificacion se CREO (EncolarAsync no es idempotente).
            if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
            {
                creadas++;
                if (espec.Canales.Count > 0)
                    await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
            }
        }
        return creadas;
    }

    /// <summary>Banda mas estrecha {7,15,30} en la que cae el item; null si ya vencio (dias &lt; 0) o falta &gt; 30 dias.</summary>
    private static int? Banda(DateOnly fechaVenc, DateOnly hoy)
    {
        var dias = fechaVenc.DayNumber - hoy.DayNumber;
        if (dias < 0) return null;
        foreach (var u in Umbrales)
            if (dias <= u) return u;
        return null;
    }

    /// <summary>
    /// Union de destinatarios segun las reglas del catalogo del tipo, deduplicada por usuario. Jefatura y persona se
    /// resuelven directo (ya se tiene UnidadId/PersonaId del item); RolConPermiso (RH) reusa el <see cref="ResolutorDestinatarios"/>.
    /// </summary>
    private async Task<HashSet<long>> DestinatariosAsync(long inst, EspecTipo espec, long? unidadId, long? personaId, CancellationToken ct)
    {
        var set = new HashSet<long>();
        foreach (var regla in espec.Destinos)
        {
            switch (regla)
            {
                case ReglaDestino.JefaturaUnidad when unidadId is long u:
                    foreach (var uid in await JefaturaUsuariosAsync(inst, u, ct)) set.Add(uid);
                    break;
                case ReglaDestino.PersonaDeLaEntidad:
                case ReglaDestino.Solicitante:
                    if (personaId is long p)
                        foreach (var uid in await UsuariosDePersonaAsync(inst, p, ct)) set.Add(uid);
                    break;
                case ReglaDestino.RolConPermiso:
                    // El resolutor ignora la entidad para esta regla: resuelve por el grafo usuario-rol-permiso.
                    foreach (var uid in await resolutor.ResolverAsync(inst, regla, "", "", ct)) set.Add(uid);
                    break;
            }
        }
        return set;
    }

    private async Task<IReadOnlyList<long>> JefaturaUsuariosAsync(long inst, long unidadId, CancellationToken ct)
    {
        var jefe = await db.Unidades
            .Where(x => x.Id == unidadId && x.InstitucionId == inst)
            .Select(x => x.JefaturaPersonaId)
            .FirstOrDefaultAsync(ct);
        return jefe is long jp ? await UsuariosDePersonaAsync(inst, jp, ct) : [];
    }

    private async Task<IReadOnlyList<long>> UsuariosDePersonaAsync(long inst, long personaId, CancellationToken ct) =>
        await db.Usuarios.Where(u => u.PersonaId == personaId && u.InstitucionId == inst)
            .Select(u => u.Id).ToListAsync(ct);

    /// <summary>Titulo/cuerpo/ruta por tipo. Encoding: sin tildes literales en .cs (se usan \u00XX).</summary>
    private static (string Titulo, string Cuerpo, string Ruta) Plantilla(string tipo) => tipo switch
    {
        "venc_nombramiento_plazo_fijo" => (
            "Nombramiento por vencer",
            "Un nombramiento a plazo fijo de tu unidad est\u00e1 por vencer.",
            "/mi-equipo"),
        "venc_incapacidad" => (
            "Incapacidad por terminar",
            "Una incapacidad de tu unidad est\u00e1 por terminar.",
            "/mi-equipo"),
        "venc_certificacion" => (
            "Certificaci\u00f3n por vencer",
            "Una certificaci\u00f3n de tu expediente est\u00e1 por vencer.",
            "/mi-expediente"),
        "venc_capacitacion" => (
            "Capacitaci\u00f3n por vencer",
            "Una capacitaci\u00f3n de tu expediente est\u00e1 por vencer.",
            "/mi-expediente"),
        "venc_documento_ingreso" => (
            "Documento de ingreso por vencer",
            "Un documento de ingreso de un funcionario est\u00e1 por vencer.",
            "/personas"),
        _ => (
            "Vencimiento pr\u00f3ximo",
            "Tienes un vencimiento pr\u00f3ximo.",
            "/portal"),
    };
}
