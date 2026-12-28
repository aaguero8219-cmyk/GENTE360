using Gente360.Dominio.Planillas.Parametros;

namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// Version de un concepto (tabla planilla.concepto_version, RLS aislamiento_institucion, FK compuesta
/// (concepto_id, institucion_id)). Mismo ciclo que los parametros: nace Propuesta, la resuelve OTRA persona con
/// planilla.revisar, aprobada inmutable salvo cerrar su vigencia, rechazada definitiva, dos aprobadas del mismo concepto
/// no se traslapan y solo hay una Propuesta a la vez por concepto. Los cuatro efectos son explicitos (nunca por omision).
/// </summary>
public class ConceptoVersion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ConceptoId { get; set; }

    /// <summary>Correlativo por concepto: 1, 2, 3...</summary>
    public int Version { get; set; }

    /// <summary>Suma a la base de cotizacion (cargas sociales).</summary>
    public bool Cotiza { get; set; }

    /// <summary>Suma a la base del impuesto al salario.</summary>
    public bool GravaRenta { get; set; }

    public bool SumaAguinaldo { get; set; }
    public bool SumaSalarioEscolar { get; set; }

    /// <summary>Se admite en el esquema de salario global (si no, el motor lo rechaza para esas personas).</summary>
    public bool PermiteSalarioGlobal { get; set; }

    public TipoCalculo TipoCalculo { get; set; }

    /// <summary>Codigo del parametro (nacional o excepcion de la institucion) que aporta el valor legal, si aplica.</summary>
    public string? ParametroCodigo { get; set; }

    /// <summary>Orden de calculo dentro de la planilla.</summary>
    public int Orden { get; set; }

    /// <summary>Norma que respalda la version (ley, decreto, convencion, acuerdo).</summary>
    public string Norma { get; set; } = "";

    public DateOnly VigenteDesde { get; set; }

    /// <summary>Fin EXCLUSIVO de la vigencia ([desde, hasta)); null = abierta.</summary>
    public DateOnly? VigenteHasta { get; set; }

    public EstadoPropuesta Estado { get; set; } = EstadoPropuesta.Propuesto;
    public long PropuestoPor { get; set; }
    public DateTimeOffset PropuestoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }

    /// <summary>Aprobada y con la fecha dentro de [desde, hasta).</summary>
    public bool RigeEn(DateOnly fecha) =>
        Estado == EstadoPropuesta.Aprobado && VigenteDesde <= fecha && (VigenteHasta is null || fecha < VigenteHasta);

    /// <summary>La version que rige en la fecha (solo aprobadas; la exclusion de la BD garantiza a lo sumo una).</summary>
    public static ConceptoVersion? VigenteEn(IEnumerable<ConceptoVersion> versiones, DateOnly fecha) =>
        versiones.Where(v => v.RigeEn(fecha)).OrderByDescending(v => v.VigenteDesde).FirstOrDefault();
}
