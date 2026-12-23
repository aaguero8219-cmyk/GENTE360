namespace Gente360.Dominio.Reclutamiento;

public interface ISeleccionReclutamientoRepositorio
{
    /// <summary>Lectura sin seguimiento.</summary>
    Task<SeleccionReclutamiento?> ObtenerAsync(long inst, string concurso, CancellationToken ct);
    Task<IReadOnlyList<SeleccionReclutamiento>> ListarAsync(long inst, EstadoLocalSeleccion? estado, CancellationToken ct);
    Task AgregarAsync(SeleccionReclutamiento s, CancellationToken ct);
    /// <summary>Persiste los cambios de una seleccion (se actualiza por Id).</summary>
    Task ActualizarAsync(SeleccionReclutamiento s, CancellationToken ct);
}
