namespace Gente360.Dominio.Reclutamiento;

public interface IEventoReclutamientoRepositorio
{
    /// <summary>Registra el aviso si es nuevo. True = nuevo (procesar); false = ya recibido (duplicado).</summary>
    Task<bool> RegistrarSiNuevoAsync(long inst, string eventoId, CancellationToken ct);
}
