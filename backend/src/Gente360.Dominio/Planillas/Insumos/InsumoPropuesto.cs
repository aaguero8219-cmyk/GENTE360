using Gente360.Dominio.Planillas.Parametros;

namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>
/// Dato de planilla de una persona que rige desde que OTRA persona lo aprueba. Mismas reglas de BD que los parametros:
/// aprobado inmutable salvo cerrar su vigencia, rechazado definitivo, sin traslapes. Ademas nadie resuelve lo propio
/// (la BD compara la persona del registro con la del usuario que resuelve).
/// </summary>
public abstract class InsumoPropuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    /// <summary>Referencia del documento que lo respalda (resolucion, certificacion, declaracion).</summary>
    public string Respaldo { get; set; } = "";
    public DateOnly VigenteDesde { get; set; }
    /// <summary>Fin EXCLUSIVO; null = abierta.</summary>
    public DateOnly? VigenteHasta { get; set; }
    public EstadoPropuesta Estado { get; set; } = EstadoPropuesta.Propuesto;
    public long PropuestoPor { get; set; }
    public DateTimeOffset PropuestoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public string? MotivoRechazo { get; set; }

    /// <summary>Aprobado y con la fecha dentro de [VigenteDesde, VigenteHasta).</summary>
    public bool RigeEn(DateOnly fecha) =>
        Estado == EstadoPropuesta.Aprobado && VigenteDesde <= fecha && (VigenteHasta is null || fecha < VigenteHasta);
}

/// <summary>
/// Plus del catalogo reconocido a la persona (tabla planilla.componente_persona): la unica via para pagar un plus. Varios pluses
/// distintos rigen a la vez; dos reconocimientos aprobados del MISMO plus no se traslapan y aprobar uno no cierra ningun otro.
/// </summary>
public class ComponentePersona : InsumoPropuesto
{
    public long PlusId { get; set; }
    /// <summary>Anios, unidades u otra medida segun el tipo del plus (dos decimales).</summary>
    public decimal Cantidad { get; set; }
    /// <summary>Monto fijo reconocido; null = lo calcula la estructura salarial (Inc 34).</summary>
    public decimal? Monto { get; set; }
}

public enum EsquemaSalarial
{
    Compuesto,
    Global,
}

/// <summary>Esquema salarial de la persona (tabla planilla.perfil_pago).</summary>
public class PerfilPago : InsumoPropuesto
{
    public EsquemaSalarial Esquema { get; set; }
    /// <summary>Solo en <see cref="EstadoPropuesta.Anulado"/>: cuándo, quién (null = proceso) y por qué (sin montos).</summary>
    public DateTimeOffset? AnuladoEn { get; set; }
    public long? AnuladoPor { get; set; }
    public string? MotivoAnulacion { get; set; }
}

/// <summary>
/// Cuenta donde se paga a la persona (tabla planilla.cuenta_pago). El IBAN va cifrado y nunca sale completo en respuestas,
/// bitacora ni registros: solo los ultimos cuatro digitos.
/// </summary>
public class CuentaPago : InsumoPropuesto
{
    public string IbanCifrado { get; set; } = "";
    public string Ultimos4 { get; set; } = "";
}

public enum TipoCreditoFiscal
{
    Hijo,
    Conyuge,
}

/// <summary>
/// Credito fiscal por hijo o conyuge (tabla planilla.credito_fiscal). Se enlaza al dependiente por su identificacion y no
/// por el id de dependiente_familiar: cada actualizacion de datos da de baja esas filas y crea otras.
/// </summary>
public class CreditoFiscal : InsumoPropuesto
{
    public TipoCreditoFiscal Tipo { get; set; }
    /// <summary>Identificacion normalizada (solo letras y digitos, en mayusculas).</summary>
    public string DependienteIdentificacion { get; set; } = "";

    public static string NormalizarIdentificacion(string? texto) =>
        new string((texto ?? "").Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
}
