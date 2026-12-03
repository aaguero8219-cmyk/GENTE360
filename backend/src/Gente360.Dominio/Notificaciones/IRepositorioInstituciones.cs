namespace Gente360.Dominio.Notificaciones;

/// <summary>Lectura minima de ids del catalogo global de instituciones (sin RLS).</summary>
public interface IRepositorioInstituciones
{
    Task<IReadOnlyList<long>> IdsActivasAsync(CancellationToken ct = default);
}
