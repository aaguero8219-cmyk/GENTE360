namespace Gente360.Dominio.Notificaciones;

/// <param name="Canales">Canales EXTRA al in-app (que es implicito).</param>
public sealed record EspecTipo(
    string Tipo,
    SeveridadNotificacion Severidad,
    IReadOnlyList<ReglaDestino> Destinos,
    IReadOnlyList<CanalEntrega> Canales);

/// <summary>Catalogo v1 de tipos de notificacion y su ruteo (spec Inc 12, seccion 9).</summary>
public static class CatalogoTiposNotificacion
{
    private static readonly ReglaDestino Sol = new ReglaDestino.Solicitante();
    private static readonly ReglaDestino Persona = new ReglaDestino.PersonaDeLaEntidad();
    private static readonly ReglaDestino Jefe = new ReglaDestino.JefaturaUnidad();
    private static readonly ReglaDestino Rh = new ReglaDestino.RolConPermiso("personas", "ver.todas");
    private static readonly ReglaDestino Aprob = new ReglaDestino.AprobadorActual();

    private static readonly CanalEntrega[] Ninguno = [];
    private static readonly CanalEntrega[] SoloCorreo = [CanalEntrega.Correo];
    private static readonly CanalEntrega[] SoloPush = [CanalEntrega.Push];

    private static readonly IReadOnlyList<EspecTipo> _todos =
    [
        new("solicitud_vacaciones_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        new("solicitud_permiso_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        new("accion_personal_resuelta", SeveridadNotificacion.Info, [Sol, Persona], SoloCorreo),
        new("nombramiento_nuevo", SeveridadNotificacion.Info, [Persona, Jefe], Ninguno),
        new("atestado_resuelto", SeveridadNotificacion.Info, [Sol], Ninguno),
        new("incapacidad_registrada", SeveridadNotificacion.Info, [Jefe], Ninguno),
        new("venc_nombramiento_plazo_fijo", SeveridadNotificacion.Aviso, [Jefe, Rh], [CanalEntrega.Correo, CanalEntrega.Push]),
        new("venc_incapacidad", SeveridadNotificacion.Aviso, [Jefe, Rh], SoloCorreo),
        new("venc_certificacion", SeveridadNotificacion.Aviso, [Persona, Rh], SoloCorreo),
        // Inc 23: capacitacion por vencer (Capacitacion.FechaVencimiento), espejo de venc_certificacion.
        new("venc_capacitacion", SeveridadNotificacion.Aviso, [Persona, Rh], SoloCorreo),
        // Inc 27: reconocimiento de carrera por vencer (180/90/30 configurable); sustituye a venc_capacitacion en cursos con puntos.
        new("venc_carrera", SeveridadNotificacion.Aviso, [Persona, Rh], SoloCorreo),
        // Inc 27 (Carrera Profesional, HU-CAR-14): devolucion de una solicitud con detalle y plazo -> funcionario solicitante (app + correo).
        new("carrera_solicitud_devuelta", SeveridadNotificacion.Aviso, [Sol], SoloCorreo),
        // Inc 27 (T19): resolucion de la solicitud -> funcionario solicitante (aprobada con sus puntos y rige; denegada con motivo y plazo de recurso).
        new("carrera_solicitud_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        new("carrera_solicitud_denegada", SeveridadNotificacion.Aviso, [Sol], SoloCorreo),
        // Inc 27.1: cadena de aprobacion (a quien le toca; al analista si un paso se rechaza) y resolucion firmada que no se pudo aplicar.
        new("carrera_paso_por_aprobar", SeveridadNotificacion.Aviso, [new ReglaDestino.AprobadorActualCarrera()], SoloCorreo),
        new("carrera_paso_rechazado", SeveridadNotificacion.Aviso, [new ReglaDestino.AnalistaCarrera()], SoloCorreo),
        new("carrera_resolucion_pendiente_aplicar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("carrera", "resolver")], SoloCorreo),
        // Inc 27 (T20): tareas de revision de carrera por movimientos de personal -> RH (in-app).
        new("carrera_revision_movimiento", SeveridadNotificacion.Aviso, [Rh], Ninguno),
        new("carrera_resolver_continuidad", SeveridadNotificacion.Aviso, [Rh], Ninguno),
        new("pendiente_digest", SeveridadNotificacion.Info, [Aprob, Jefe], SoloCorreo),
        new("actualizacion_datos_solicitada", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("actualizacion", "aprobar")], SoloCorreo),
        new("actualizacion_datos_resuelta", SeveridadNotificacion.Info, [Persona], SoloCorreo),
        // Inc 14 (firma digital via RUBRICA)
        new("constancia_oficial_solicitada", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("constancias", "emitir")], SoloCorreo),
        new("constancia_oficial_firmada", SeveridadNotificacion.Info, [Persona], SoloCorreo),
        new("accion_personal_para_firma", SeveridadNotificacion.Aviso, [new ReglaDestino.AprobadoresDeLaCadena()], SoloCorreo),
        new("firma_no_completada", SeveridadNotificacion.Aviso, [Sol, new ReglaDestino.RolConPermiso("constancias", "emitir")], SoloCorreo),
        // Asistencia: al crearse una solicitud de correccion/justificacion se avisa a la jefatura de la unidad del funcionario.
        new("solicitud_asistencia_creada", SeveridadNotificacion.Aviso, [Jefe], SoloCorreo),
        // Asistencia: al resolverse (aprobar/rechazar) se avisa al funcionario solicitante.
        new("solicitud_asistencia_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        // Resolucion firmada pero el nombramiento no se pudo aplicar (plaza ocupada, vigente cambiado...): RH debe resolver (12.1).
        new("accion_personal_pendiente_aplicar", SeveridadNotificacion.Aviso, [Rh], SoloCorreo),
        // Inc 16 (Horas Extra): al resolverse (aprobar/rechazar) se avisa al proponente (Sol en SujetoAsync de HE = proponente).
        // Los aprobadores del nivel actual NO tienen evento: entran al digest (pendiente_digest).
        new("solicitud_hora_extra_resuelta", SeveridadNotificacion.Info, [Sol], SoloCorreo),
        // Inc 19: documento de ingreso por vencer; avisa a quienes gestionan el expediente.
        new("venc_documento_ingreso", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("expediente", "editar")], SoloCorreo),
        // Asistencia (detector casi en tiempo real): avisos al FUNCIONARIO sobre su propio dia (entidad "diaasistencia").
        new("asistencia_marca_entrada_faltante", SeveridadNotificacion.Aviso, [Persona], SoloPush),
        new("asistencia_marca_salida_faltante", SeveridadNotificacion.Aviso, [Persona], SoloPush),
        new("asistencia_tardia", SeveridadNotificacion.Aviso, [Persona], SoloPush),
        new("asistencia_salida_temprana", SeveridadNotificacion.Aviso, [Persona], SoloPush),
        new("asistencia_ausencia_injustificada", SeveridadNotificacion.Aviso, [Persona], SoloPush),
        // Pase DIARIO: resumen agrupado a la jefatura con las excepciones NO justificadas de su equipo del dia cerrado.
        new("asistencia_resumen_jefatura", SeveridadNotificacion.Info, [Jefe], SoloCorreo),
        // Inc 26 (Manual de Puestos, RQ 08-01 / 08-09): nueva version pendiente -> aprobador efectivo; resolucion -> redactor + grupo aprobador.
        new("manual_puesto_nueva_version", SeveridadNotificacion.Aviso, [new ReglaDestino.AprobadorManualPuestos()], SoloCorreo),
        new("manual_puesto_aprobado", SeveridadNotificacion.Info, [Sol, new ReglaDestino.RolConPermiso("manual-puestos", "aprobar")], SoloCorreo),
        new("manual_puesto_rechazado", SeveridadNotificacion.Aviso, [Sol, new ReglaDestino.RolConPermiso("manual-puestos", "aprobar")], SoloCorreo),
        new("manual_puesto_devuelto", SeveridadNotificacion.Aviso, [Sol, new ReglaDestino.RolConPermiso("manual-puestos", "aprobar")], SoloCorreo),
        // Inc 28 (planillas): normativa nacional aprobada y tramos del anio siguiente sin aprobar (desde el 17 de diciembre).
        // Solo a quien configura planilla; el texto lleva codigo, norma y fecha, nunca montos.
        new("planilla_normativa_publicada", SeveridadNotificacion.Info, [new ReglaDestino.RolConPermiso("planilla", "configurar")], SoloCorreo),
        new("planilla_normativa_faltante", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "configurar")], SoloCorreo),
        // Inc 33 (insumos de planilla). El cambio de cuenta avisa SIEMPRE a la persona titular: asi detecta uno que no hizo.
        new("planilla_cuenta_solicitada", SeveridadNotificacion.Aviso, [Persona], SoloCorreo),
        new("planilla_insumo_resuelto", SeveridadNotificacion.Info, [Persona], SoloCorreo),
        new("planilla_insumo_por_revisar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "revisar")], Ninguno),
        // Inc 32: escala salarial enviada a aprobacion; avisa a quien revisa planilla (menos a quien la envio). Numero de escala, nunca montos.
        new("planilla_escala_por_aprobar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "revisar")], SoloCorreo),
        // Inc 38: acciones de personal de aumento por escala generadas y pendientes de enviar a firmar; a quien calcula planilla.
        // Numero de escala y cantidad, nunca montos.
        new("acciones_pendientes_enviar_firmar", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "calcular")], SoloCorreo),
        // Inc 38 (revision I-1): un aumento por escala ya aplicado se revirtio (cambio de categoria en o antes de rige). A quien ve
        // planilla; sin montos ni nombres.
        new("accion_personal_salario_revertido", SeveridadNotificacion.Aviso, [new ReglaDestino.RolConPermiso("planilla", "ver")], SoloCorreo),
        // Inc 33.2: dos dias antes del corte de novedades de un periodo abierto con pendientes (novedades propuestas o con error,
        // esquemas, pluses, cuentas o creditos por revisar). A quien calcula y a quien revisa planilla; periodo, fechas y conteos, nunca montos.
        new("planilla_corte_proximo", SeveridadNotificacion.Aviso,
            [new ReglaDestino.RolConPermiso("planilla", "calcular"), new ReglaDestino.RolConPermiso("planilla", "revisar")], SoloCorreo),
    ];

    private static readonly Dictionary<string, EspecTipo> _porTipo = _todos.ToDictionary(e => e.Tipo);

    /// <summary>Especificacion del tipo, o null si no esta en el catalogo.</summary>
    public static EspecTipo? Para(string tipo) => _porTipo.GetValueOrDefault(tipo);

    public static IReadOnlyCollection<EspecTipo> Todos => _todos.ToArray();
}
