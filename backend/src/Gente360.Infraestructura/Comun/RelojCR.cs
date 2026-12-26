using Gente360.Dominio.Comun;

namespace Gente360.Infraestructura.Comun;

public sealed class RelojCR(TimeProvider tiempo) : IReloj
{
    // America/Costa_Rica = UTC-6 todo el ano; el desplazamiento fijo evita depender de la base de zonas del SO.
    private static readonly TimeSpan Desplazamiento = TimeSpan.FromHours(-6);

    public DateOnly HoyCR() => DateOnly.FromDateTime(tiempo.GetUtcNow().ToOffset(Desplazamiento).DateTime);

    public DateTimeOffset AhoraCR() => tiempo.GetUtcNow().ToOffset(Desplazamiento);
}
