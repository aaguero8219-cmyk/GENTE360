namespace Gente360.Dominio.Asistencia;

public enum DiaSemana { Lunes = 1, Martes, Miercoles, Jueves, Viernes, Sabado, Domingo }

public enum TipoMarca { Entrada, Salida }

public enum OrigenMarca { Web, Movil }

public enum TipoSolicitudAsistencia { CorreccionMarca, JustificacionAusencia, JustificacionTardia, JustificacionSalidaTemprana }

public enum EstadoSolicitudAsistencia { Solicitada, Aprobada, Rechazada, Cancelada }

/// <summary>Estado del dia de asistencia que produce la <see cref="CalculadoraAsistencia"/>.</summary>
public enum EstadoDia
{
    NoLaborable, Feriado, Completo, Tardia, SalidaTemprana, TardiaYSalidaTemprana,
    MarcaIncompleta, AusenteJustificado, AusenteInjustificado,
    /// <summary>Hoy, dia laborable sin marcas aun: no se penaliza, todavia puede marcar.</summary>
    EnCurso,
}
