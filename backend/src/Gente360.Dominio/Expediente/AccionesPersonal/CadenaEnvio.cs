namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Paso de la cadena de aprobación con que se envía una acción (orden + persona aprobadora).</summary>
public sealed record PasoEnvio(int Orden, long AprobadorPersonaId);

/// <summary>Por qué una acción no se puede enviar a firmar con la cadena de su tipo.</summary>
public enum ConflictoEnvio { Ninguno, SinPasos, RemitenteEnCadena, DestinatarioEnCadena }

/// <summary>
/// Cadena de aprobación al enviar a firmar una acción generada por la escala (Inc 38, §7.4): ni quien envía ni la persona
/// destinataria firman la acción. No se salta el paso: se sustituye por un suplente o se bloquea el envío.
/// </summary>
public static class CadenaEnvio
{
    /// <summary>
    /// Sustituye por su suplente (si lo hay y no es remitente ni destinatario) a todo aprobador que sea el remitente o la persona
    /// destinataria; si alguno queda sin sustituto, devuelve el conflicto (remitente primero) y ningún paso. Deduplica (orden, aprobador)
    /// conservando el orden de la cadena del tipo. Sin pasos devuelve <see cref="ConflictoEnvio.SinPasos"/>.
    /// </summary>
    public static (IReadOnlyList<PasoEnvio> Pasos, ConflictoEnvio Conflicto) Resolver(IReadOnlyList<PasoEnvio> pasosTipo,
        long? remitentePersonaId, long destinatarioPersonaId, IReadOnlyDictionary<long, long> suplentes)
    {
        if (pasosTipo.Count == 0) return ([], ConflictoEnvio.SinPasos);

        bool Excluido(long persona) => persona == destinatarioPersonaId || (remitentePersonaId is { } r && persona == r);

        var remitenteSinSuplente = false;
        var destinatarioSinSuplente = false;
        var resultado = new List<PasoEnvio>(pasosTipo.Count);
        var vistos = new HashSet<PasoEnvio>();
        foreach (var paso in pasosTipo)
        {
            var aprobador = paso.AprobadorPersonaId;
            if (Excluido(aprobador))
            {
                if (suplentes.TryGetValue(aprobador, out var suplente) && !Excluido(suplente)) aprobador = suplente;
                else
                {
                    if (remitentePersonaId is { } r && paso.AprobadorPersonaId == r) remitenteSinSuplente = true;
                    else destinatarioSinSuplente = true;
                    continue;
                }
            }
            var nuevo = new PasoEnvio(paso.Orden, aprobador);
            if (vistos.Add(nuevo)) resultado.Add(nuevo);
        }

        if (remitenteSinSuplente) return ([], ConflictoEnvio.RemitenteEnCadena);
        if (destinatarioSinSuplente) return ([], ConflictoEnvio.DestinatarioEnCadena);
        return (resultado, ConflictoEnvio.Ninguno);
    }
}
