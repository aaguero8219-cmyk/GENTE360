namespace Gente360.Dominio.Comun;

/// <summary>Reloj inyectable (controlable en pruebas) con la fecha local de Costa Rica.</summary>
public interface IReloj
{
    /// <summary>Fecha de hoy en Costa Rica (UTC-6, sin horario de verano).</summary>
    DateOnly HoyCR();

    /// <summary>Instante actual con la hora local de Costa Rica (offset -06:00). Por defecto: medianoche de <see cref="HoyCR"/> (relojes fijos de prueba).</summary>
    DateTimeOffset AhoraCR() => new(HoyCR().ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6));
}
