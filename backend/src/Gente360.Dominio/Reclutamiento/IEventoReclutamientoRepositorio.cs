namespace Gente360.Dominio.Reclutamiento;

public interface IEventoReclutamientoRepositorio
{
    /// <summary>Registra el aviso si es nuevo. True = nuevo (procesar); false = ya recibido (duplicado).</summary>
    Task<bool> RegistrarSiNuevoAsync(long inst, string eventoId, CancellationToken ct);

    /// <summary>True si el aviso ya fue registrado como procesado (consulta barata, sin escribir).</summary>
    Task<bool> YaRegistradoAsync(long inst, string eventoId, CancellationToken ct);
}
