using Gente360.Dominio.Expediente.Atestados;
using Antig = Gente360.Dominio.Expediente.Antiguedad.Antiguedad;

namespace Gente360.Dominio.Expediente;

public sealed record ResumenPersona(
    long Id, TipoIdentificacion TipoIdentificacion, string NumeroIdentificacion, string Nombre, string PrimerApellido,
    string? SegundoApellido, string? Correo, string? Telefono, long? UnidadId, EstadoPersona Estado,
    DateOnly FechaIngreso, DateOnly FechaBaseAntiguedad,
    string? EstadoCivil = null, string? Nacionalidad = null, string? Sexo = null, string? FotoUrl = null);

public sealed record ResumenNombramiento(
    long Id, string Puesto, string Clase, string? Especialidad, long? UnidadId, string Jornada, Condicion Condicion,
    DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

/// <summary>Conteos de atestados: por tipo y por estado de verificacion (solo estados con al menos un atestado).</summary>
public sealed record ConteoAtestados(
    int Grados, int Certificaciones, int Capacitaciones, int Experiencias, int Idiomas, int Total,
    IReadOnlyDictionary<EstadoVerificacion, int> PorEstado);

/// <summary>
/// Vista 360 del expediente (solo lectura). Los saldos de vacaciones quedan fuera hasta el Incremento 2.
/// <see cref="Fecha"/> es la fecha (hoy, Costa Rica) con la que se resolvieron el nombramiento vigente y la antiguedad.
/// </summary>
public sealed record ExpedienteResumen(
    ResumenPersona Persona, DateOnly Fecha, ResumenNombramiento? NombramientoVigente, Antig Antiguedad,
    ConteoAtestados Atestados, int Documentos);

public interface IExpedienteConsulta
{
    /// <summary>Null si la persona no existe en la institucion.</summary>
    Task<ExpedienteResumen?> ObtenerResumenAsync(long institucionId, long personaId, CancellationToken ct = default);

    /// <summary>Null si la persona no existe en la institucion; si no, eventos en orden cronologico ascendente.</summary>
    Task<IReadOnlyList<EventoLineaTiempo>?> ObtenerLineaTiempoAsync(long institucionId, long personaId, CancellationToken ct = default);
}
