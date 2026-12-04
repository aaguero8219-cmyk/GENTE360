namespace Gente360.Dominio.Expediente.AccionesPersonal;

public enum ClaseMovimiento { Traslado, Ascenso, Reasignacion, CambioJornada, CambioCondicion, Prorroga }

public enum EstadoSolicitudAccion { Solicitada, EnAprobacion, Aprobada, Rechazada, Cancelada, EnFirma, FirmadaPendienteAplicar }

public enum EstadoPasoAprobacion { Pendiente, Aprobado, Rechazado, Omitido }
