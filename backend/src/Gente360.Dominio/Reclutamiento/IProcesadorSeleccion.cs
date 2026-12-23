namespace Gente360.Dominio.Reclutamiento;

/// <summary>
/// Intake de un resultado de concurso de RS: crea o actualiza la fila local <c>seleccion_reclutamiento</c> (bandeja de RH).
/// Idempotente por (institucion, concurso). Un resultado ya terminal (Nombrado/Renuncio/NoSePresento/Desierto) no se pisa.
/// </summary>
public interface IProcesadorSeleccion
{
    Task ProcesarAsync(string concurso, long institucionId, SeleccionadoRs dto, string jsonCrudo, CancellationToken ct);
}
