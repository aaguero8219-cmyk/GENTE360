namespace Gente360.Dominio.Reclutamiento;

/// <summary>Cliente saliente tipado hacia la API de integracion de Reclutamiento y Seleccion (RS).</summary>
public interface IClienteReclutamiento
{
    Task<EstadoRs> EstadoAsync(CancellationToken ct);
    Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> unidades, bool todoONada, CancellationToken ct);
    Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> plazas, bool todoONada, CancellationToken ct);
    Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? desde, CancellationToken ct);

    /// <summary>Devuelve el DTO y el JSON crudo tal como llego (para guardarlo como payload de auditoria).</summary>
    Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct);

    /// <summary>Descarga un documento escaneado a partir de la <c>urlArchivo</c> relativa devuelta por RS.</summary>
    Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string urlRelativa, CancellationToken ct);

    Task ConfirmarIngresoAsync(string concurso, IngresoRs ingreso, CancellationToken ct);
}

public sealed record UnidadRs(string Codigo, string Nombre);

public sealed record PlazaRs(string Codigo, string Cargo, string Clase, string Unidad, string Estado,
    string? Ocupante, string? Jornada, string? BandaSalarial, string? Vence);

/// <summary>Elemento rechazado en un PUT (422 o <c>todoONada=false</c>). Indice/Codigo/Error segun el contrato.</summary>
public sealed record RechazoRs(int? Indice, string? Codigo, string? Error);

public sealed record ResultadoPut(bool Ok, int Creados, int Actualizados, IReadOnlyList<RechazoRs> Rechazados);

public sealed record EstadoRs(bool Ok, string Api, int Version, string Ambiente, string Hora);

public sealed record IngresoRs(string Estado, string? FechaIngreso, string? NumeroEmpleado, string? Observacion);

/// <summary>Resultado de concurso (contrato 3.5). Todo es nullable: se tolera ausencia y campos nuevos.</summary>
public sealed record SeleccionadoRs(
    string? Concurso,
    string? TipoConcurso,
    string? Resultado,
    string? FechaCierre,
    string? CerradoPor,
    string? Motivo,
    SeleccionadoPlazaRs? Plaza,
    SeleccionadoPersonaRs? Persona,
    decimal? Puntaje,
    IReadOnlyList<ElegibleRs>? NominaElegibles,
    IngresoRegistradoRs? Ingreso);

public sealed record SeleccionadoPlazaRs(string? Codigo, string? Cargo, string? Clase, string? Unidad,
    string? UnidadNombre, string? Jornada, string? BandaSalarial);

public sealed record SeleccionadoPersonaRs(string? IdCandidato, string? Nombre, string? Identificacion, string? Correo,
    string? Telefono, string? Provincia, string? Profesion, string? GradoAcademico,
    IReadOnlyList<DocumentoRs>? Documentos);

public sealed record DocumentoRs(string? Id, string? Tipo, string? Titulo, string? Grado, string? Emisor, string? Fecha,
    string? Verificado, bool? TieneArchivo, string? UrlArchivo, string? Puesto, string? Desde, string? Hasta);

public sealed record ElegibleRs(int? Posicion, string? IdCandidato, string? Nombre, decimal? Puntaje);

public sealed record IngresoRegistradoRs(string? Estado, string? FechaIngreso, string? NumeroEmpleado, string? Observacion,
    string? Registrado);

/// <summary>Fallo de RS: estado HTTP, mensaje (<c>error</c>) y el <c>detalle</c> de rechazos si lo trajo.</summary>
public sealed class ErrorReclutamientoException(int estado, string mensaje, IReadOnlyList<RechazoRs>? detalle = null)
    : Exception($"Reclutamiento respondi\u00f3 {estado}: {mensaje}")
{
    public int Estado { get; } = estado;
    public string Mensaje { get; } = mensaje;
    public IReadOnlyList<RechazoRs>? Detalle { get; } = detalle;
}
