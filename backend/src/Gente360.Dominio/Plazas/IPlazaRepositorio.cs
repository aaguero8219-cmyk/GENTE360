using Gente360.Dominio.Expediente;

namespace Gente360.Dominio.Plazas;

public enum ResultadoPlaza { Ok, NoEncontrada, NumeroDuplicado, ReglaInvalida, PlazaEliminada, RequiereVacante }

public sealed record PlazaAltaDatos(string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion, string? CategoriaSalarial, decimal? MontoBase, string? Partida, string Justificacion, DateOnly Fecha);

public sealed record PlazaDotacionUnidad(long? UnidadId, string Unidad, int Plazas, int Ocupadas, int Vacantes, int Congeladas, decimal MontoAutorizado, decimal MontoOcupado);

public sealed record PlazaOcupante(long PersonaId, string PersonaNombre, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

public interface IPlazaRepositorio
{
    // Las firmas completas se fijan en la Tarea 3.
}
