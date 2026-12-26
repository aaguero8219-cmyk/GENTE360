namespace Gente360.Dominio.Carrera;

/// <summary>
/// Linea del plan de una resolucion de carrera aprobada (Inc 27, T19): el calculo congelado que se firma y que, al cerrarse la firma (o al confirmarse el step-up),
/// se materializa en reconocimientos, novedades Alta y saldo. Se guarda porque el cierre por RUBRICA es asincrono y debe aplicar EXACTAMENTE lo que se firmo.
/// Una por (solicitud, atestado); se reemplaza si la solicitud se vuelve a aprobar tras una firma no completada.
/// </summary>
public class LineaResolucionCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public string AtestadoTipo { get; set; } = "";
    public long AtestadoId { get; set; }
    public string Nombre { get; set; } = "";
    public decimal Puntos { get; set; }
    public long ReglaAplicadaId { get; set; }
    public string Norma { get; set; } = "";
    public DateOnly Rige { get; set; }
    public DateOnly UltimoDiaPago { get; set; }
    public decimal ValorPunto { get; set; }
    /// <summary>Proporcion de jornada del nombramiento al resolver (se lleva a la novedad).</summary>
    public decimal Proporcion { get; set; }
    /// <summary>Solo cursos: modalidad que alimenta el saldo de horas.</summary>
    public ModalidadCurso? Modalidad { get; set; }
    public decimal HorasCurso { get; set; }
    public decimal HorasUsadas { get; set; }
    /// <summary>Saldo que queda en la modalidad tras este curso.</summary>
    public decimal HorasSobrantes { get; set; }
    /// <summary>Orden del calculo (los cursos encadenan el saldo en este orden).</summary>
    public int Orden { get; set; }
}
