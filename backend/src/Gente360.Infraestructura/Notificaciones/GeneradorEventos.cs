using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Genera notificaciones a partir de la bitacora (seccion 5.1 del diseno): escanea, por institucion, las filas
/// nuevas desde un cursor y mapea un conjunto CURADO de acciones a tipos del catalogo. Idempotente por
/// <c>clave_dedup</c> (evt:&lt;bitacoraId&gt;:&lt;tipo&gt;:&lt;usuario&gt;) + cursor. NUNCA notifica al actor de la
/// bitacora: el destinatario sale de la entidad referida (ver <see cref="ResolutorDestinatarios"/>).
/// </summary>
public sealed class GeneradorEventos(
    Gente360DbContext db,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ICursorNotificacionRepositorio cursores,
    ResolutorDestinatarios resolutor) : IGeneradorNotificaciones
{
    /// <summary>Tope de filas por corrida: acota el lote para no barrer toda la bitacora de una vez.</summary>
    private const int TamanoLote = 500;

    /// <summary>
    /// Vocabulario REAL de acciones de los nucleos transaccionales -&gt; tipos del catalogo. Toda accion fuera de
    /// este conjunto se ignora. <c>accion_personal_aplicada</c> mapea a DOS tipos (resuelta + nombramiento_nuevo).
    /// Los atestados notifican al RESOLVERSE (verificado/rechazado/subsanacion), nunca al darse de alta: el alta
    /// seria ruido para el duenno y no es el evento que le interesa.
    /// </summary>
    private static readonly Dictionary<string, string[]> MapaAccionTipos = new(StringComparer.Ordinal)
    {
        ["vacaciones_solicitud_aprobada"] = ["solicitud_vacaciones_resuelta"],
        ["vacaciones_solicitud_rechazada"] = ["solicitud_vacaciones_resuelta"],
        ["permiso_solicitud_aprobada"] = ["solicitud_permiso_resuelta"],
        ["permiso_solicitud_rechazada"] = ["solicitud_permiso_resuelta"],
        ["accion_personal_aplicada"] = ["accion_personal_resuelta", "nombramiento_nuevo"],
        ["accion_personal_rechazada"] = ["accion_personal_resuelta"],
        // Inc 38: la accion de escala aplicada (salario reconocido) avisa como resuelta; no hay nombramiento nuevo.
        ["accion_personal_salario_aplicado"] = ["accion_personal_resuelta"],
        ["nombramiento_alta"] = ["nombramiento_nuevo"],
        ["incapacidad_alta"] = ["incapacidad_registrada"],
        ["atestado_verificado"] = ["atestado_resuelto"],
        ["atestado_rechazado"] = ["atestado_resuelto"],
        ["atestado_subsanacion"] = ["atestado_resuelto"],
        ["actualizacion_solicitada"] = ["actualizacion_datos_solicitada"],
        ["actualizacion_aprobada"] = ["actualizacion_datos_resuelta"],
        ["actualizacion_rechazada"] = ["actualizacion_datos_resuelta"],
        // Inc 14 (firma digital con RUBRICA). Al proponer en firma se avisa a la cadena que debe firmar en RUBRICA.
        ["accion_personal_en_firma"] = ["accion_personal_para_firma"],
        // Inc 14: cierre de la resolucion firmada. Pendiente de aplicar (conflicto) avisa a RH; firma no completada notifica al funcionario.
        ["accion_personal_pendiente_aplicar"] = ["accion_personal_pendiente_aplicar"],
        ["accion_personal_firma_no_completada"] = ["firma_no_completada"],
        // Inc 14 (constancia oficial firmada con RUBRICA). El rechazo manual de RH no notifica (no esta en el catalogo).
        ["constancia_oficial_solicitada"] = ["constancia_oficial_solicitada"],
        ["constancia_oficial_firmada"] = ["constancia_oficial_firmada"],
        ["constancia_oficial_firma_no_completada"] = ["firma_no_completada"],
        // Asistencia: alta de una solicitud de correccion/justificacion -> aviso a la jefatura.
        ["asistencia_solicitud_creada"] = ["solicitud_asistencia_creada"],
        ["asistencia_solicitud_aprobada"] = ["solicitud_asistencia_resuelta"],
        ["asistencia_solicitud_rechazada"] = ["solicitud_asistencia_resuelta"],
        // Inc 16 (Horas Extra): solo la resolucion final avisa (al proponente). Alta/nivel_aprobado van por el digest; cancelada no avisa.
        ["solicitud_hora_extra_aprobada"] = ["solicitud_hora_extra_resuelta"],
        ["solicitud_hora_extra_rechazada"] = ["solicitud_hora_extra_resuelta"],
        // Inc 26 (Manual de Puestos): nueva version -> aprobador; aprobado/rechazado/devuelto -> redactor + grupo aprobador.
        ["manual_puesto_nueva_version"] = ["manual_puesto_nueva_version"],
        ["manual_puesto_aprobado"] = ["manual_puesto_aprobado"],
        ["manual_puesto_rechazado"] = ["manual_puesto_rechazado"],
        ["manual_puesto_devuelto"] = ["manual_puesto_devuelto"],
        // Inc 27 (Carrera Profesional): devolucion de la solicitud al funcionario, con el detalle y el plazo (ValorAnterior = "plazo=yyyy-MM-dd|detalle").
        ["carrera_solicitud_devuelta"] = ["carrera_solicitud_devuelta"],
        // Inc 27 (T19): resolucion. Resuelta: ValorAnterior = "puntos=N|rige=yyyy-MM-dd". Denegada: ValorAnterior = "plazo=yyyy-MM-dd|motivo".
        ["carrera_solicitud_resuelta"] = ["carrera_solicitud_resuelta"],
        ["carrera_solicitud_denegada"] = ["carrera_solicitud_denegada"],
        // Inc 27.1: cadena de aprobacion y resolucion firmada sin aplicar.
        ["carrera_paso_por_aprobar"] = ["carrera_paso_por_aprobar"],
        ["carrera_paso_rechazado"] = ["carrera_paso_rechazado"],
        ["carrera_resolucion_firmada_sin_aplicar"] = ["carrera_resolucion_pendiente_aplicar"],
        // Inc 33: insumos de planilla (entidad persona_planilla, EntidadId = persona).
        ["planilla_cuenta_propuesta"] = ["planilla_cuenta_solicitada", "planilla_insumo_por_revisar"],
        ["planilla_credito_propuesta"] = ["planilla_insumo_por_revisar"],
        ["planilla_perfil_propuesta"] = ["planilla_insumo_por_revisar"],
        ["planilla_componente_propuesta"] = ["planilla_insumo_por_revisar"],
        ["planilla_cuenta_aprobada"] = ["planilla_insumo_resuelto"],
        ["planilla_cuenta_rechazada"] = ["planilla_insumo_resuelto"],
        ["planilla_credito_aprobada"] = ["planilla_insumo_resuelto"],
        ["planilla_credito_rechazada"] = ["planilla_insumo_resuelto"],
        // Inc 32: escala salarial (entidad escala_salarial; ValorAnterior = JSON { escalaId, numero }).
        ["escala_salarial_enviada"] = ["planilla_escala_por_aprobar"],
        // Inc 38: acciones de aumento por escala generadas (ValorAnterior = JSON { escalaId, numero, cantidad }).
        ["escala_acciones_generadas"] = ["acciones_pendientes_enviar_firmar"],
        // Inc 38 (revision I-1): aumento ya aplicado que se revirtio (entidad solicitudaccionpersonal; sin montos).
        ["accion_personal_salario_revertido"] = ["accion_personal_salario_revertido"],
    };

    public async Task<int> GenerarEventosAsync(long inst, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var cursor = await cursores.ObtenerOCrearAsync(inst, ct);

        var filas = await db.Bitacora.AsNoTracking()
            .Where(b => b.InstitucionId == inst && b.Id > cursor.UltimaBitacoraId)
            .OrderBy(b => b.Id)
            .Take(TamanoLote)
            .ToListAsync(ct);
        if (filas.Count == 0) return 0;

        var creadas = 0;
        var maxId = cursor.UltimaBitacoraId;

        foreach (var fila in filas)
        {
            maxId = Math.Max(maxId, fila.Id);
            if (fila.EntidadId is null) continue;
            if (!MapaAccionTipos.TryGetValue(fila.Accion, out var tipos)) continue;

            var rechazada = fila.Accion.EndsWith("_rechazada", StringComparison.Ordinal);
            // Desenlace desfavorable que eleva la severidad a Aviso: un rechazo (*_rechazada) o, en atestados,
            // el rechazo o la solicitud de subsanacion (el verificado se queda en Info).
            var desfavorable = rechazada || fila.Accion is "atestado_rechazado" or "atestado_subsanacion";

            // Contexto extra para la plantilla (solo el Manual de Puestos lo usa; el resto sigue igual).
            var detalle = fila.Entidad == "descripcion_puesto" ? await ContextoManualAsync(inst, fila, ct) : null;

            foreach (var tipo in tipos)
            {
                var espec = CatalogoTiposNotificacion.Para(tipo);
                if (espec is null) continue;
                // Fila anomala del Manual (EntidadId no numerico): sin detalle no hay plantilla util; se salta sin abortar el lote.
                if (detalle is null && tipo.StartsWith("manual_puesto_", StringComparison.Ordinal) && tipo != "manual_puesto_nueva_version") continue;

                // Union de destinatarios sobre TODAS las reglas del tipo; dedup por usuario.
                var destinatarios = new HashSet<long>();
                foreach (var regla in espec.Destinos)
                    foreach (var uid in await resolutor.ResolverAsync(inst, regla, fila.Entidad, fila.EntidadId, ct))
                        destinatarios.Add(uid);
                if (destinatarios.Count == 0) continue;

                // El catalogo fija Info para los *_resuelta; un desenlace desfavorable eleva la severidad a Aviso.
                var severidad = desfavorable ? SeveridadNotificacion.Aviso : espec.Severidad;
                var (titulo, cuerpo, ruta) = Plantilla(tipo, rechazada, fila.Accion, fila.Entidad, fila.EntidadId, detalle, fila.ValorAnterior);

                // Inc 32: quien envio la escala no recibe el aviso de aprobarla (separacion de funciones).
                if (tipo == "planilla_escala_por_aprobar" && fila.UsuarioId is long envio) destinatarios.Remove(envio);
                if (destinatarios.Count == 0) continue;

                foreach (var uid in destinatarios)
                {
                    var n = new Notificacion
                    {
                        InstitucionId = inst,
                        UsuarioId = uid,
                        Tipo = tipo,
                        Severidad = severidad,
                        Titulo = titulo,
                        Cuerpo = cuerpo,
                        Ruta = ruta,
                        EntidadTipo = fila.Entidad,
                        EntidadId = fila.EntidadId,
                        ClaveDedup = $"evt:{fila.Id}:{tipo}:{uid}",
                        Leida = false,
                        FechaCreacion = ahora,
                    };

                    // Idempotencia: solo se encola la entrega cuando la notificacion se CREO (CrearSiAusente==true).
                    // EncolarAsync NO es idempotente; re-encolar en cada tick duplicaria correos/push.
                    if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
                    {
                        creadas++;
                        if (espec.Canales.Count > 0)
                            await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
                    }
                }
            }
        }

        cursor.UltimaBitacoraId = maxId;
        await cursores.GuardarCursorAsync(inst, cursor, ct);
        return creadas;
    }

    /// <summary>Datos del Manual de Puestos para la plantilla: cargo (clase), version, texto de justificacion, actor y fecha de la bitacora.</summary>
    internal sealed record DetalleManual(string Cargo, string Version, string? Texto, string Actor, DateTimeOffset Fecha);

    private async Task<DetalleManual?> ContextoManualAsync(long inst, Bitacora fila, CancellationToken ct)
    {
        if (!long.TryParse(fila.EntidadId, out var id)) return null;
        var cargo = await (from d in db.DescripcionesPuesto
                           join c in db.ClasesPuesto on d.ClasePuestoId equals c.Id
                           where d.Id == id && d.InstitucionId == inst
                           select c.Nombre).FirstOrDefaultAsync(ct) ?? "";
        var actor = fila.UsuarioId is long uid
            ? await db.Usuarios.Where(u => u.Id == uid).Select(u => u.Nombre != "" ? u.Nombre : u.Correo).FirstOrDefaultAsync(ct) ?? ""
            : "";
        // ValorAnterior = "clase=..|vN|Estado|texto" (el texto puede contener '|': se toma todo lo posterior al 3er separador).
        var partes = (fila.ValorAnterior ?? "").Split('|', 4);
        var version = partes.Length > 1 ? partes[1].Split("->").Last() : "";
        var texto = partes.Length > 3 ? partes[3] : null;
        return new DetalleManual(cargo, version, texto, actor, fila.Fecha);
    }

    /// <summary>Plantilla de la devolucion de carrera. ValorAnterior = "plazo=yyyy-MM-dd|detalle" (el detalle puede contener '|').</summary>
    private static (string Titulo, string Cuerpo, string Ruta) DevolucionCarrera(string entidadId, string? valorAnterior)
    {
        var partes = (valorAnterior ?? "").Split('|', 2);
        var plazoTxt = partes[0].StartsWith("plazo=", StringComparison.Ordinal) ? partes[0][6..] : "";
        var plazo = DateOnly.TryParseExact(plazoTxt, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f)
            ? f.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : plazoTxt;
        var detalle = partes.Length > 1 ? partes[1] : "";
        return (
            "Solicitud de carrera profesional devuelta",
            $"Tu solicitud de carrera profesional fue devuelta para correcci\u00f3n. Detalle: {detalle} Plazo para responder: {plazo}.",
            "/mi-expediente");
    }

    private static string FechaIso(string? txt) =>
        DateOnly.TryParseExact(txt, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f)
            ? f.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : txt ?? "";

    /// <summary>Aviso de la resolucion aprobada. ValorAnterior = "puntos=N|rige=yyyy-MM-dd".</summary>
    private static (string Titulo, string Cuerpo, string Ruta) ResolucionCarreraAprobada(string? valorAnterior)
    {
        var partes = (valorAnterior ?? "").Split('|');
        string Valor(string clave) => partes.FirstOrDefault(p => p.StartsWith(clave + "=", StringComparison.Ordinal)) is { } p ? p[(clave.Length + 1)..] : "";
        return (
            "Solicitud de carrera profesional aprobada",
            $"Tu solicitud de carrera profesional fue aprobada: se reconocieron {Valor("puntos")} puntos que rigen a partir del {FechaIso(Valor("rige"))}. El detalle por atestado consta en la resoluci\u00f3n de tu expediente.",
            "/mi-expediente");
    }

    /// <summary>Aviso de la denegacion. ValorAnterior = "plazo=yyyy-MM-dd|motivo" (el motivo puede contener '|').</summary>
    private static (string Titulo, string Cuerpo, string Ruta) ResolucionCarreraDenegada(string? valorAnterior)
    {
        var partes = (valorAnterior ?? "").Split('|', 2);
        var plazo = FechaIso(partes[0].StartsWith("plazo=", StringComparison.Ordinal) ? partes[0][6..] : "");
        var motivo = partes.Length > 1 ? partes[1] : "";
        return (
            "Solicitud de carrera profesional denegada",
            $"Tu solicitud de carrera profesional fue denegada. Motivo: {motivo} Puedes presentar recurso hasta el {plazo} (3 d\u00edas h\u00e1biles).",
            "/mi-expediente");
    }

    /// <summary>Numero de escala del JSON de la bitacora ({ escalaId, numero }); vacio si no se puede leer.</summary>
    private static string NumeroEscala(string? json)
    {
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse(json ?? "{}");
            return d.RootElement.TryGetProperty("numero", out var n) ? n.ToString() : "";
        }
        catch (System.Text.Json.JsonException) { return ""; }
    }

    /// <summary>Cantidad de acciones del JSON de la bitacora ({ escalaId, numero, cantidad }); vacio si no se puede leer.</summary>
    private static string CantidadAcciones(string? json)
    {
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse(json ?? "{}");
            return d.RootElement.TryGetProperty("cantidad", out var n) ? n.ToString() : "";
        }
        catch (System.Text.Json.JsonException) { return ""; }
    }

    /// <summary>Hora de Costa Rica (UTC-6, sin horario de verano).</summary>
    private static string FechaHoraCr(DateTimeOffset f) => f.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy 'a las' HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Titulo/cuerpo/ruta (deep link) por tipo. Encoding: sin tildes literales en strings .cs (se usan \u00XX).
    /// </summary>
    private static (string Titulo, string Cuerpo, string Ruta) Plantilla(string tipo, bool rechazada, string accion, string entidad, string entidadId, DetalleManual? detalle = null, string? valorAnterior = null) => tipo switch
    {
        "carrera_solicitud_devuelta" => DevolucionCarrera(entidadId, valorAnterior),
        "carrera_solicitud_resuelta" => ResolucionCarreraAprobada(valorAnterior),
        "carrera_solicitud_denegada" => ResolucionCarreraDenegada(valorAnterior),
        "carrera_paso_por_aprobar" => (
            "Solicitud de carrera por aprobar",
            $"La solicitud de carrera profesional SC-{entidadId.PadLeft(6, '0')} espera tu aprobaci\u00f3n.",
            "/carrera/solicitudes"),
        "carrera_paso_rechazado" => (
            "Paso de aprobaci\u00f3n rechazado",
            $"Un paso de aprobaci\u00f3n de la solicitud de carrera profesional SC-{entidadId.PadLeft(6, '0')} fue rechazado. Motivo: {valorAnterior}",
            "/carrera/solicitudes"),
        "carrera_resolucion_pendiente_aplicar" => (
            "Resoluci\u00f3n de carrera firmada pendiente de aplicar",
            $"La resoluci\u00f3n de la solicitud de carrera profesional SC-{entidadId.PadLeft(6, '0')} se firm\u00f3, pero los puntos no se pudieron registrar; requiere revisi\u00f3n.",
            "/carrera/solicitudes"),
        "manual_puesto_nueva_version" => (
            $"Manual de Puesto pendiente de aprobaci\u00f3n: {detalle?.Cargo}",
            $"{detalle?.Actor} registr\u00f3 la versi\u00f3n {detalle?.Version} del Manual de Puesto de {detalle?.Cargo}, pendiente de tu aprobaci\u00f3n.",
            "/manual-puestos/aprobacion"),
        "manual_puesto_aprobado" => (
            $"Aprobaci\u00f3n de Manual de Puesto: {detalle?.Cargo}",
            $"La versi\u00f3n {detalle?.Version} del Manual de Puesto de {detalle?.Cargo} fue aprobada el {FechaHoraCr(detalle!.Fecha)} por {detalle.Actor}.",
            "/manual-puestos"),
        "manual_puesto_rechazado" => (
            $"Rechazo de Manual de Puesto: {detalle?.Cargo}",
            $"La versi\u00f3n {detalle?.Version} del Manual de Puesto de {detalle?.Cargo} fue rechazada el {FechaHoraCr(detalle!.Fecha)} por {detalle.Actor}. Justificaci\u00f3n: {detalle.Texto}",
            "/manual-puestos"),
        "manual_puesto_devuelto" => (
            $"Devoluci\u00f3n de Manual de Puesto: {detalle?.Cargo}",
            $"La versi\u00f3n {detalle?.Version} del Manual de Puesto de {detalle?.Cargo} fue devuelta para correcci\u00f3n el {FechaHoraCr(detalle!.Fecha)} por {detalle.Actor}. Observaci\u00f3n: {detalle.Texto}",
            "/manual-puestos"),
        "planilla_cuenta_solicitada" => (
            "Cambio de cuenta de pago solicitado",
            "Se registr\u00f3 una cuenta nueva para el pago de tu salario; regir\u00e1 cuando la aprueben. Si no la registraste t\u00fa, avisa de inmediato a Recursos Humanos y cambia tu clave.",
            "/mi-planilla"),
        "planilla_insumo_por_revisar" => (
            "Datos de planilla por revisar",
            "Hay una solicitud de esquema salarial, plus reconocido, cuenta o cr\u00e9dito fiscal pendiente de revisi\u00f3n.",
            "/planillas/revision"),
        "planilla_escala_por_aprobar" => (
            "Escala lista para aprobaci\u00f3n",
            $"La escala n\u00famero {NumeroEscala(valorAnterior)} est\u00e1 lista para aprobar.",
            "/planillas/escalas"),
        "acciones_pendientes_enviar_firmar" => (
            "Acciones de personal pendientes de enviar a firmar",
            $"Se generaron {CantidadAcciones(valorAnterior)} acciones de personal de la escala n\u00famero {NumeroEscala(valorAnterior)}; est\u00e1n pendientes de enviar a firmar.",
            "/acciones-personal/seguimiento"),
        "planilla_insumo_resuelto" => (
            (accion.Contains("cuenta", StringComparison.Ordinal) ? "Cuenta de pago " : "Cr\u00e9dito fiscal ") + (rechazada ? "no aprobado" : "aprobado"),
            rechazada ? "Tu solicitud no fue aprobada. Consulta el motivo en Mi planilla." : "Tu solicitud fue aprobada. Consulta el detalle en Mi planilla.",
            "/mi-planilla"),
        "solicitud_vacaciones_resuelta" => (
            rechazada ? "Solicitud de vacaciones rechazada" : "Solicitud de vacaciones aprobada",
            rechazada ? "Tu solicitud de vacaciones fue rechazada." : "Tu solicitud de vacaciones fue aprobada.",
            "/mis-vacaciones"),
        "solicitud_permiso_resuelta" => (
            rechazada ? "Solicitud de permiso rechazada" : "Solicitud de permiso aprobada",
            rechazada ? "Tu solicitud de permiso fue rechazada." : "Tu solicitud de permiso fue aprobada.",
            "/mis-permisos"),
        "accion_personal_resuelta" => (
            rechazada ? "Acci\u00f3n de personal rechazada" : "Acci\u00f3n de personal aplicada",
            rechazada ? "Tu acci\u00f3n de personal fue rechazada." : "Tu acci\u00f3n de personal fue aplicada.",
            "/acciones-personal/seguimiento"),
        "nombramiento_nuevo" => (
            "Nuevo nombramiento",
            "Se registr\u00f3 un nuevo nombramiento en tu expediente.",
            "/mi-expediente"),
        "atestado_resuelto" => accion switch
        {
            "atestado_verificado" => (
                "Atestado verificado",
                "Un atestado de tu expediente fue verificado.",
                "/mi-expediente"),
            "atestado_rechazado" => (
                "Atestado rechazado",
                "Un atestado de tu expediente fue rechazado.",
                "/mi-expediente"),
            "atestado_subsanacion" => (
                "Atestado requiere subsanaci\u00f3n",
                "Un atestado de tu expediente requiere subsanaci\u00f3n.",
                "/mi-expediente"),
            _ => (
                "Atestado resuelto",
                "Un atestado de tu expediente fue resuelto.",
                "/mi-expediente"),
        },
        "incapacidad_registrada" => (
            "Incapacidad registrada",
            "Se registr\u00f3 una incapacidad en tu unidad.",
            "/mi-equipo"),
        "actualizacion_datos_solicitada" => (
            "Solicitud de actualizaci\u00f3n de datos",
            "Hay una solicitud de actualizaci\u00f3n de datos pendiente de revisi\u00f3n.",
            "/actualizaciones/bandeja"),
        "actualizacion_datos_resuelta" => rechazada
            ? ("Actualizaci\u00f3n de datos rechazada", "Tu solicitud de actualizaci\u00f3n de datos fue rechazada.", "/mis-datos")
            : ("Actualizaci\u00f3n de datos aprobada", "Tu solicitud de actualizaci\u00f3n de datos fue aprobada.", "/mis-datos"),
        "constancia_oficial_solicitada" => (
            "Constancia oficial solicitada",
            "Hay una constancia oficial pendiente de emisi\u00f3n y firma.",
            "/constancias/oficiales/bandeja"),
        "constancia_oficial_firmada" => (
            "Constancia oficial firmada",
            "Tu constancia oficial fue firmada digitalmente y ya est\u00e1 disponible.",
            "/mis-constancias"),
        "solicitud_asistencia_resuelta" => (
            rechazada ? "Solicitud de asistencia rechazada" : "Solicitud de asistencia aprobada",
            rechazada ? "Tu solicitud de correcci\u00f3n o justificaci\u00f3n de asistencia fue rechazada." : "Tu solicitud de correcci\u00f3n o justificaci\u00f3n de asistencia fue aprobada.",
            "/mi-asistencia"),
        "solicitud_hora_extra_resuelta" => (
            rechazada ? "Solicitud de horas extra rechazada" : "Solicitud de horas extra aprobada",
            rechazada ? "La solicitud de horas extra que propusiste fue rechazada." : "La solicitud de horas extra que propusiste fue aprobada.",
            "/horas-extra"),
        "solicitud_asistencia_creada" => (
            "Solicitud de asistencia pendiente",
            "Un funcionario de tu unidad registr\u00f3 una solicitud de correcci\u00f3n o justificaci\u00f3n de asistencia.",
            "/asistencia/solicitudes"),
        "accion_personal_para_firma" => (
            "Acci\u00f3n de personal para firma",
            "Hay una acci\u00f3n de personal lista para tu firma digital.",
            $"/acciones-personal/{entidadId}"),
        "firma_no_completada" => entidad == "solicitudaccionpersonal"
            ? ("Firma no completada", "La firma digital de la acci\u00f3n de personal no se complet\u00f3.", $"/acciones-personal/{entidadId}")
            : ("Firma no completada", "La firma digital de la constancia no se complet\u00f3.", "/constancias/oficiales/bandeja"),
        "accion_personal_salario_revertido" => (
            "Aumento por escala revertido",
            "Se revirti\u00f3 el aumento por escala de una acci\u00f3n de personal: la persona no estaba en esa categor\u00eda salarial en la fecha de rige. Revise el detalle.",
            $"/acciones-personal/{entidadId}"),
        "accion_personal_pendiente_aplicar" => (
            "Acci\u00f3n firmada pendiente de aplicar",
            "Una acci\u00f3n de personal se firm\u00f3 pero el nombramiento no se pudo aplicar; requiere revisi\u00f3n.",
            $"/acciones-personal/{entidadId}"),
        _ => (
            "Notificaci\u00f3n",
            "Tienes una nueva notificaci\u00f3n.",
            "/portal"),
    };
}
