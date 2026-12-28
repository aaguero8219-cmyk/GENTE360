using Gente360.Dominio.Expediente.AccionesPersonal;

namespace Gente360.Dominio.Carrera;

/// <summary>
/// Paso de la cadena de aprobacion de UNA solicitud de carrera (Inc 27.1): copia de PasoAprobacionTipo tomada al presentarla, asi que cambiar la
/// configuracion despues no altera los tramites. Varias personas en el mismo orden forman un nivel y basta una. El ultimo nivel ES la resolucion.
/// </summary>
public class AprobacionCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public int Orden { get; set; }
    public long AprobadorPersonaId { get; set; }
    /// <summary>Omitido: el aprobador configurado es el propio solicitante (nadie aprueba su caso).</summary>
    public EstadoPasoAprobacion Estado { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? Fecha { get; set; }
    public string? Motivo { get; set; }
}

/// <summary>Lectura de la cadena: que nivel sigue y quien puede actuar. Sin filas, el tramite funciona como si no hubiera cadena.</summary>
public sealed class EstadoCadenaCarrera(IReadOnlyList<AprobacionCarrera> pasos)
{
    public IReadOnlyList<AprobacionCarrera> Pasos { get; } = pasos;
    public bool Existe => Pasos.Count > 0;
    public int UltimoNivel { get; } = pasos.Count == 0 ? 0 : pasos.Max(p => p.Orden);
    public bool Rechazada => Pasos.Any(p => p.Estado == EstadoPasoAprobacion.Rechazado);

    /// <summary>Primer nivel sin aprobar (null = no hay cadena o ya se completo). Un nivel con todos sus aprobadores omitidos se salta.</summary>
    public int? NivelActual => Pasos.GroupBy(p => p.Orden).OrderBy(g => g.Key).Where(g => !Cumplido(g)).Select(g => (int?)g.Key).FirstOrDefault();

    /// <summary>Los pasos previos ya aprobaron: solo falta la resolucion.</summary>
    public bool ListaParaResolver => !Rechazada && (NivelActual is null || NivelActual == UltimoNivel);

    /// <summary>Le toca a esta persona aprobar un paso previo a la resolucion.</summary>
    public bool TocaAprobar(long? personaId) => !Rechazada && NivelActual is { } n && n != UltimoNivel && EsAprobador(n, personaId);

    /// <summary>La resolucion corresponde a las personas del ultimo nivel; si no hay cadena (o ese nivel quedo omitido) decide solo el permiso carrera.resolver.</summary>
    public bool PuedeResolver(long? personaId) =>
        !Existe || Pasos.Where(p => p.Orden == UltimoNivel).All(p => p.Estado == EstadoPasoAprobacion.Omitido)
        || Pasos.Any(p => p.Orden == UltimoNivel && p.Estado != EstadoPasoAprobacion.Omitido && p.AprobadorPersonaId == personaId);

    private bool EsAprobador(int nivel, long? personaId) =>
        personaId is { } id && Pasos.Any(p => p.Orden == nivel && p.AprobadorPersonaId == id && p.Estado == EstadoPasoAprobacion.Pendiente);

    private static bool Cumplido(IEnumerable<AprobacionCarrera> nivel) =>
        nivel.Any(p => p.Estado == EstadoPasoAprobacion.Aprobado) || nivel.All(p => p.Estado == EstadoPasoAprobacion.Omitido);
}
