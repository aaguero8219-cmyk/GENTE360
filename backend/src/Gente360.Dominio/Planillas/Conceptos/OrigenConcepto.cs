namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// De donde llegan los datos que paga un concepto. Todo origen distinto de General esta reservado: hay a lo sumo un concepto
/// por institucion, es de naturaleza Pago y ningun plus puede vincularse a el. <see cref="CarreraProfesional"/> queda reservado para los puntos del
/// modulo de carrera: hay a lo sumo uno por institucion y ningun plus salarial puede vincularse a el (lo impide la BD),
/// para que los mismos puntos no se paguen dos veces.
/// </summary>
public enum OrigenConcepto
{
    General,
    CarreraProfesional,
    /// <summary>Paga el salario base de las personas con salario compuesto.</summary>
    SalarioBase,
    /// <summary>Paga el monto unico de las personas con salario global.</summary>
    SalarioGlobal,
}
