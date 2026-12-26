namespace Gente360.Dominio.Carrera;

/// <summary>Salario compuesto total informado por planilla a una fecha de corte (Inc 27). Solo insercion: el vigente es el de mayor FechaCorte.</summary>
public class SalarioReferencia
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public decimal SalarioCompuestoTotal { get; set; }
    public DateOnly FechaCorte { get; set; }
    public string Fuente { get; set; } = "";

    /// <summary>Se pide actualizar si la fecha de corte tiene mas de <paramref name="mesesValidez"/> meses de antiguedad respecto a <paramref name="hoy"/>.</summary>
    public bool RequiereActualizar(DateOnly hoy, int mesesValidez) => FechaCorte < hoy.AddMonths(-mesesValidez);
}
