namespace Gente360.Dominio.Asistencia;

public enum DiaSemana { Lunes = 1, Martes, Miercoles, Jueves, Viernes, Sabado, Domingo }

public enum TipoMarca { Entrada, Salida }

public enum OrigenMarca { Web, Movil }

public enum TipoSolicitudAsistencia { CorreccionMarca, JustificacionAusencia }

public enum EstadoSolicitudAsistencia { Solicitada, Aprobada, Rechazada, Cancelada }
