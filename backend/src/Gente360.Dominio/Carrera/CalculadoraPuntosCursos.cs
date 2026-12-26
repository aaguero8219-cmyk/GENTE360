namespace Gente360.Dominio.Carrera;

/// <summary>Resultado de convertir horas de un curso (mas saldo previo) en puntos de carrera.</summary>
/// <param name="Puntos">Puntos otorgados.</param>
/// <param name="HorasUsadas">Horas convertidas en puntos (Puntos x HorasPorPunto).</param>
/// <param name="HorasSobrantes">Saldo que queda en la modalidad; 0 si el tope total elimino el excedente.</param>
public sealed record ResultadoPuntos(decimal Puntos, decimal HorasUsadas, decimal HorasSobrantes);

/// <summary>
/// Motor de puntos por cursos (Inc 27, spec §8). Puro: sin I/O ni reloj. Cada modalidad se calcula por
/// separado: <c>saldoPrevio</c> y <c>regla</c> son siempre de la misma modalidad, nunca se mezclan.
/// <c>TopeTotalCapacitacion</c> se usa aqui solo como INTERRUPTOR de regimen (null = desactivado, no-null = activo);
/// el tope acumulativo de 40 puntos vive en la orquestacion, no en esta funcion.
/// </summary>
public static class CalculadoraPuntosCursos
{
    public static ResultadoPuntos Calcular(ModalidadCurso modalidad, decimal horas, decimal saldoPrevio, ReglaCarrera regla)
    {
        if (!string.Equals(regla.TipoAtestado, modalidad.ToString(), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                $"La regla ('{regla.TipoAtestado}') no corresponde a la modalidad {modalidad}: las modalidades nunca se mezclan.", nameof(regla));
        var horasPorPunto = regla.HorasPorPunto ?? 0m;
        if (horasPorPunto <= 0m)
            throw new ArgumentException("La regla no define horas por punto.", nameof(regla));
        if (horas < 0m)
            throw new ArgumentOutOfRangeException(nameof(horas), "Las horas no pueden ser negativas.");
        if (saldoPrevio < 0m)
            throw new ArgumentOutOfRangeException(nameof(saldoPrevio), "El saldo previo no puede ser negativo.");

        var total = horas + saldoPrevio;
        var puntos = Math.Floor(total / horasPorPunto);
        var topado = false;
        if (regla.MaxPuntosPorActividad is { } max && puntos >= max)
        {
            puntos = max;
            topado = true;
        }

        var usadas = puntos * horasPorPunto;
        // Con tope total de capacitacion activo, el curso que alcanzo el maximo por actividad no deja sobrante.
        var sobrantes = topado && regla.TopeTotalCapacitacion is not null ? 0m : total - usadas;
        return new ResultadoPuntos(puntos, usadas, sobrantes);
    }
}
