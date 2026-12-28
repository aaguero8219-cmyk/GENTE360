namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// De donde llegan los datos que paga un concepto. <see cref="CarreraProfesional"/> queda reservado para los puntos del
/// modulo de carrera: hay a lo sumo uno por institucion y ningun plus salarial puede vincularse a el (lo impide la BD),
/// para que los mismos puntos no se paguen dos veces.
/// </summary>
public enum OrigenConcepto
{
    General,
    CarreraProfesional,
}
