using Gente360.Dominio.Expediente.Atestados;

namespace Gente360.Dominio.Carrera;

/// <summary>Nivel de un grado academico que otorga puntos de carrera profesional (Inc 27).</summary>
public enum NivelGrado { Bachillerato, Licenciatura, Especialidad, Maestria, Doctorado }

/// <summary>Puntos de un grado adicional. <c>Causa</c> explica por que no suma (titulo requisito del puesto); null si otorga puntos.</summary>
public sealed record ResultadoPuntosGrado(decimal Puntos, string? Causa);

/// <summary>
/// Motor de puntos por grados adicionales (Inc 27, spec §8). Puro: sin I/O ni reloj. Los puntos NO estan en el codigo:
/// vienen de <c>ReglaCarrera.PuntosPorUnidad</c> (spec: "cargados como datos"; valores iniciales Decreto 42945-H:
/// Bachillerato 3, Licenciatura derivada 5, Licenciatura independiente 8, Especialidad 7, Maestria 10, Doctorado 12).
/// Convencion de <c>ReglaCarrera.TipoAtestado</c>: el nombre del <see cref="NivelGrado"/>, salvo la licenciatura
/// independiente, que usa <see cref="TipoLicenciaturaIndependiente"/> (misma <c>Norma</c>, otro puntaje).
/// El plazo/vigencia de cada grado se resuelve aparte (T16/T19): aqui solo se puntua un grado.
/// </summary>
public static class CalculadoraPuntosGrados
{
    public const string TipoLicenciaturaIndependiente = "LicenciaturaIndependiente";

    public static ResultadoPuntosGrado Calcular(NivelGrado nivel, OrigenLicenciatura? origenLicenciatura, bool esRequisitoDelPuesto, ReglaCarrera regla)
    {
        if (esRequisitoDelPuesto)
            return new ResultadoPuntosGrado(0m, "El t\u00edtulo es requisito del puesto: no otorga puntos de carrera profesional.");

        if (nivel == NivelGrado.Licenciatura && origenLicenciatura is null)
            throw new ArgumentException("La licenciatura exige indicar su origen (deriva del bachillerato o independiente).", nameof(origenLicenciatura));

        var tipoEsperado = nivel == NivelGrado.Licenciatura && origenLicenciatura == OrigenLicenciatura.Independiente
            ? TipoLicenciaturaIndependiente
            : nivel.ToString();
        if (!string.Equals(regla.TipoAtestado, tipoEsperado, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"La regla ('{regla.TipoAtestado}') no corresponde al grado ('{tipoEsperado}').", nameof(regla));

        var puntos = regla.PuntosPorUnidad ?? 0m;
        if (puntos <= 0m)
            throw new ArgumentException("La regla no define puntos por unidad.", nameof(regla));
        return new ResultadoPuntosGrado(puntos, null);
    }
}
