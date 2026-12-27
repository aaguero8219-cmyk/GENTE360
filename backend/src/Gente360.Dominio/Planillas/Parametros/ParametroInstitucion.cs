namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>
/// Excepcion o valor propio de UNA institucion sobre un parametro de planilla (tabla planilla.parametro_institucion,
/// RLS aislamiento_institucion). Misma estructura y ciclo que <see cref="ParametroNacional"/>: norma obligatoria,
/// propone planilla.configurar y resuelve OTRA persona con planilla.revisar; aprobado inmutable salvo cerrar vigencia;
/// rechazado definitivo; dos vigencias aprobadas del mismo codigo en la misma institucion no se traslapan.
/// </summary>
public class ParametroInstitucion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public TipoParametro Tipo { get; set; }
    public string ValorJson { get; set; } = "{}";
    public DateOnly VigenteDesde { get; set; }

    /// <summary>Fin EXCLUSIVO de la vigencia ([desde, hasta)); null = abierta.</summary>
    public DateOnly? VigenteHasta { get; set; }

    /// <summary>Norma que respalda la excepcion (convencion colectiva, acuerdo, ley especial).</summary>
    public string Norma { get; set; } = "";

    public EstadoPropuesta Estado { get; set; } = EstadoPropuesta.Propuesto;
    public long PropuestoPor { get; set; }
    public DateTimeOffset PropuestoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }

    /// <summary>
    /// Marca de revision CALCULADA al leer (no se guarda: un aprobado es inmutable). Una excepcion APROBADA requiere
    /// revision si la plataforma aprobo DESPUES de ella una vigencia nacional del mismo codigo que se traslapa con la
    /// suya. La excepcion se conserva y sigue aplicando; la institucion la revisa y, si corresponde, aprueba una nueva
    /// (que cierra la anterior y ya no queda marcada).
    /// </summary>
    public bool RequiereRevision(IEnumerable<(DateOnly Desde, DateOnly? Hasta, DateTimeOffset? AprobadoEn)> nacionalesAprobados) =>
        Estado == EstadoPropuesta.Aprobado && ResueltoEn is { } propia
        && nacionalesAprobados.Any(n => n.AprobadoEn > propia
            && (n.Hasta is null || n.Hasta > VigenteDesde) && (VigenteHasta is null || n.Desde < VigenteHasta));
}
