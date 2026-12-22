namespace Gente360.Dominio.Reclutamiento;

/// <summary>Empuje completo de unidades y plazas de la institucion en contexto hacia RS.</summary>
public interface ISincronizadorReclutamiento
{
    Task<ResultadoSync> SincronizarTodoAsync(CancellationToken ct);
}

/// <summary>Resultado del empuje. <paramref name="Error"/> no nulo si RS fallo (estado/mensaje); no se lanza.</summary>
public sealed record ResultadoSync(int Unidades, int Plazas, IReadOnlyList<RechazoRs> Rechazados, string? Error = null);
