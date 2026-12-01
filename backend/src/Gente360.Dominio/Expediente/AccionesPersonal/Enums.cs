namespace Gente360.Dominio.Expediente.AccionesPersonal;

public enum ClaseMovimiento { Traslado, Ascenso, Reasignacion, CambioJornada, CambioCondicion, Prorroga }

public enum EstadoSolicitudAccion { Solicitada, EnAprobacion, Aprobada, Rechazada, Cancelada }

public enum EstadoPasoAprobacion { Pendiente, Aprobado, Rechazado, Omitido }
