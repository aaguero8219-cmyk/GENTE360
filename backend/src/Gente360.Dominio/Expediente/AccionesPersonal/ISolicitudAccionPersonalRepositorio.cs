using Gente360.Dominio.Firma;

namespace Gente360.Dominio.Expediente.AccionesPersonal;

public enum ResultadoResolucionAccion { Resuelta, NoEncontrada, EstadoInvalido, NoEsAprobador,
    SinVigenteAlAplicar, RangoVacioAlAplicar, TraslapeAlAplicar, PlazaInvalidaAlAplicar, PlazaOcupadaAlAplicar,
    SustitutoNoInterinoAlAplicar, PlazaConSustitutoAlAplicar, SustitutoTraslapadoAlAplicar, SustitutoExcedeAusenciaAlAplicar,
    SalarioReconocidoNoEncontradoAlAplicar, CategoriaCambiadaAlAplicar, TrasladoGlobalConflictoAlAplicar, MismaPersonaAlAplicar,
    ErrorInternoAlAplicar,
    // Inc 38, tramo ganado (2026-12-31): traslado a Global con cambio de categoria posterior a rige (pendiente de decision del
    // usuario) y persona sin nombramiento vigente en rige_desde.
    TrasladoConCambioCategoriaAlAplicar, SinVigenteEnRigeAlAplicar }

/// <summary>Solicitud con su cadena de aprobacion.</summary>
public record SolicitudAccionDetalle(SolicitudAccionPersonal Solicitud, IReadOnlyList<AprobacionAccion> Cadena);

/// <summary>Un firmante de la cadena resuelto a persona (nombre + cedula); Cedula null si falta (persona inexistente o sin identificacion).</summary>
public record FirmanteCadena(int Orden, long PersonaId, string Nombre, string? Cedula);

/// <summary>
/// Datos para generar la resolucion y crear el paquete de firma (Inc 14, 7.2): el nombre de la institucion y de la
/// persona destino, la unidad destino y la cadena de firmantes (en orden). Se resuelve ANTES de proponer en firma para
/// validar la precondicion de cedula y la separacion de deberes sin persistir nada.
/// </summary>
public record DatosFirmaAccion(string InstitucionNombre, string PersonaDestinoNombre, string? UnidadDestinoNombre,
    IReadOnlyList<FirmanteCadena> Firmantes);

/// <summary>
/// Fila de la bandeja de aprobacion de acciones de personal (proyeccion ligera con nombre de persona y de tipo).
/// <c>Clase</c> es la clase de movimiento del TIPO de accion (Inc 38: la bandeja distingue las salariales).
/// </summary>
public record ItemBandejaAccion(long Id, long PersonaId, string PersonaNombre, long? UnidadId, long TipoAccionPersonalId,
    string TipoAccionNombre, int NivelActual, DateOnly FechaEfectiva, DateTimeOffset FechaCreacion, ClaseMovimiento Clase);

public interface ISolicitudAccionPersonalRepositorio
{
    /// <summary>Crea la solicitud con el snapshot de los pasos del TipoAprobacion del tipo de accion.</summary>
    Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default);
    Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default);
    /// <summary>
    /// Solicitudes EnAprobacion cuyo NIVEL ACTUAL espera a la persona aprobadora (una fila Pendiente en Orden==NivelActual).
    /// Con <paramref name="todas"/> (admin de institucion) devuelve todas las EnAprobacion de la institucion.
    /// </summary>
    Task<(IReadOnlyList<ItemBandejaAccion> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default);

    // Transaccionales (T4): aprobar avanza la cadena y, en el ultimo paso, aplica el nombramiento atomicamente.
    Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default);
    Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default);
    /// <summary>
    /// Cancela una solicitud <c>EnAprobacion</c> o <c>PendienteEnviar</c> (Inc 38); en otro estado, EstadoInvalido. Con
    /// <paramref name="estadoEsperado"/>, solo si sigue en ese estado (el que leyó el endpoint al autorizar). Anula su salario reconocido.
    /// Una accion de clase SALARIAL en <c>FirmadaPendienteAplicar</c> (conflicto sin salida) tambien se cancela, solo con
    /// <paramref name="motivo"/> (la autorizacion, planilla.calcular sin bypass, la resuelve el endpoint).
    /// </summary>
    Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default,
        EstadoSolicitudAccion? estadoEsperado = null, string? motivo = null);

    // --- Envio a firmar de las acciones generadas por la escala (Inc 38). ---

    /// <summary>Pasos (orden, aprobador) de la cadena vigente del tipo de accion, en orden; vacio si el tipo no existe o no tiene pasos.</summary>
    Task<IReadOnlyList<PasoEnvio>> PasosDelTipoAsync(long inst, long tipoAccionId, CancellationToken ct = default);

    /// <summary>
    /// PendienteEnviar -> EnAprobacion (solicitudFirmaId nulo) o EnFirma; snapshot de pasos; SolicitadoPor = usuarioId; false si ya
    /// no esta PendienteEnviar. Limpia el motivo de un envio fallido anterior. Una sola transaccion.
    /// </summary>
    Task<bool> EnviarAsync(long inst, long id, IReadOnlyList<PasoEnvio> pasos, long usuarioId, long? solicitudFirmaId, CancellationToken ct = default);

    /// <summary>
    /// Firmantes (nombre y cedula) de los pasos ya resueltos del envio (con suplentes), en su orden; Cedula null si la persona
    /// no existe o no tiene identificacion. Para el paquete RUBRICA de una accion de escala (Inc 38).
    /// </summary>
    Task<IReadOnlyList<FirmanteCadena>> FirmantesAsync(long inst, IReadOnlyList<PasoEnvio> pasos, CancellationToken ct = default);

    /// <summary>Deja en <c>MotivoRechazo</c> por que no se pudo enviar una accion que sigue PendienteEnviar; false si ya no lo esta.</summary>
    Task<bool> MarcarNoEnviadaAsync(long inst, long id, string motivo, CancellationToken ct = default);

    // --- Firma digital por la cadena (Inc 14, 7.2). Solo se usan cuando Rubrica:Habilitado=true. ---

    /// <summary>
    /// Resuelve, desde la cadena del TIPO (PasoAprobacionTipo, en orden), los firmantes (persona + cedula) y los datos de
    /// la resolucion (institucion, persona destino, unidad destino). Se llama ANTES de proponer para validar separacion de
    /// deberes y la precondicion de cedula sin persistir nada. Devuelve null si la institucion o la persona destino no existen.
    /// </summary>
    Task<DatosFirmaAccion?> PrepararFirmaAsync(long inst, long tipoAccionId, long personaDestinoId, long? unidadDestinoId, CancellationToken ct = default);

    /// <summary>Transiciona la accion de Solicitada a EnFirma al crearse el paquete de firma; false si ya no esta Solicitada (carrera).</summary>
    Task<bool> MarcarEnFirmaAsync(long inst, long id, long solicitudFirmaId, long usuarioId, CancellationToken ct = default);

    /// <summary>Rechaza una accion EnFirma (la cadena firma): la deja Rechazada con motivo. El llamador cancela el paquete RUBRICA aparte.</summary>
    Task<ResultadoResolucionAccion> RechazarEnFirmaAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default);

    /// <summary>Ultima SolicitudFirma ligada a la accion (para exponer la urlFirma y el avance en el detalle); null si no hay.</summary>
    Task<SolicitudFirma?> UltimaFirmaAccionAsync(long inst, long id, CancellationToken ct = default);

    /// <summary>
    /// Cierre del callback al COMPLETARSE la firma (7.2 + 12.1): liga la resolucion firmada (<paramref name="documentoFirmadoId"/>)
    /// a la accion EnFirma e intenta aplicar el nombramiento. Exito -> <c>Aprobada</c> (con <c>NombramientoResultanteId</c>,
    /// <c>ResueltoPor</c> nulo = sistema y <c>FechaResolucion</c>); conflicto al aplicar -> <c>FirmadaPendienteAplicar</c> con el
    /// conflicto en <c>MotivoRechazo</c>, CONSERVANDO el documento firmado (la firma no se revierte), y bitacora que avisa a RH.
    /// Nunca lanza por un conflicto de aplicacion (nunca 500). Idempotente: si la accion ya no esta EnFirma, devuelve EstadoInvalido.
    /// </summary>
    Task<ResultadoResolucionAccion> CerrarFirmaCompletadaAsync(long inst, long id, long documentoFirmadoId, CancellationToken ct = default);

    /// <summary>
    /// Cierre del callback cuando la firma NO se completo (vencida/cancelada en RUBRICA): la accion EnFirma -> <c>Rechazada</c>
    /// con motivo automatico y bitacora que notifica <c>firma_no_completada</c>; permite volver a proponer. Idempotente.
    /// </summary>
    Task<ResultadoResolucionAccion> CerrarFirmaNoCompletadaAsync(long inst, long id, CancellationToken ct = default);

    /// <summary>
    /// RH re-aplica el nombramiento de una accion <c>FirmadaPendienteAplicar</c> tras resolver el conflicto afuera (endpoint
    /// <c>POST /acciones-personal/{id}/aplicar</c>). Exito -> <c>Aprobada</c> (con <c>NombramientoResultanteId</c> y <c>ResueltoPor</c>=actor);
    /// si vuelve a chocar, se mantiene <c>FirmadaPendienteAplicar</c> con el nuevo motivo. No vuelve a ligar el documento (ya esta ligado).
    /// </summary>
    Task<ResultadoResolucionAccion> ReaplicarNombramientoAsync(long inst, long id, long usuarioId, CancellationToken ct = default);
}
