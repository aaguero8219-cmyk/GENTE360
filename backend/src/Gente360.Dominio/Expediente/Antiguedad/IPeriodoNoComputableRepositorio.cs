namespace Gente360.Dominio.Expediente.Antiguedad;

public interface IPeriodoNoComputableRepositorio
{
    /// <summary>Periodos no computables de la persona en la institucion indicada (ademas de RLS).</summary>
    Task<IReadOnlyList<PeriodoNoComputable>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
}
