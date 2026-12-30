namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>
/// Clase de movimiento del tipo de accion. Se guarda como texto: el orden no importa. <c>AumentoEscala</c> y
/// <c>ActualizacionInformacion</c> (Inc 38) son salariales: las genera la escala salarial, no se crean a mano.
/// </summary>
public enum ClaseMovimiento { Traslado, Ascenso, Reasignacion, CambioJornada, CambioCondicion, Prorroga, AumentoEscala, ActualizacionInformacion }

/// <summary>Estado de la solicitud. <c>PendienteEnviar</c> (Inc 38): accion generada por la escala que aun no sale a firma.</summary>
public enum EstadoSolicitudAccion { Solicitada, EnAprobacion, Aprobada, Rechazada, Cancelada, EnFirma, FirmadaPendienteAplicar, PendienteEnviar }

public enum EstadoPasoAprobacion { Pendiente, Aprobado, Rechazado, Omitido }

public static class ClaseMovimientoExtensiones
{
    /// <summary>Verdadero para las clases que genera la escala salarial (aumento por escala y actualización de información).</summary>
    public static bool EsSalarial(this ClaseMovimiento c) =>
        c is ClaseMovimiento.AumentoEscala or ClaseMovimiento.ActualizacionInformacion;
}
