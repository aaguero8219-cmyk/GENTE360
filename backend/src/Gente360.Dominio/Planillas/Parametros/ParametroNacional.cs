namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>
/// Parametro legal NACIONAL (tasas de la CCSS, tramos de renta, montos de ley). Tabla planilla.parametro_nacional, SIN
/// institucion_id: toda institucion la lee; solo la administracion de la plataforma (sesion sin institucion) la escribe.
/// Dos vigencias aprobadas del mismo codigo no se traslapan (restriccion de exclusion).
/// </summary>
public class ParametroNacional
{
    public long Id { get; set; }
    public string Codigo { get; set; } = "";
    public TipoParametro Tipo { get; set; }

    /// <summary>Valor en JSON (jsonb) validado por <see cref="ValorParametro"/>; montos y tasas como texto con punto.</summary>
    public string ValorJson { get; set; } = "{}";

    public DateOnly VigenteDesde { get; set; }

    /// <summary>Fin EXCLUSIVO de la vigencia ([desde, hasta)); null = abierta.</summary>
    public DateOnly? VigenteHasta { get; set; }

    /// <summary>Norma que respalda el valor (decreto, ley, acuerdo de la CCSS).</summary>
    public string Norma { get; set; } = "";

    public EstadoPropuesta Estado { get; set; } = EstadoPropuesta.Propuesto;
    public long PropuestoPor { get; set; }
    public DateTimeOffset PropuestoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }

    public bool Cubre(DateOnly fecha) => VigenteDesde <= fecha && (VigenteHasta is null || fecha < VigenteHasta);
}
