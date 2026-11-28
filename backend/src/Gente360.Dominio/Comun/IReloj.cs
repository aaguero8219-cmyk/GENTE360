namespace Gente360.Dominio.Comun;

/// <summary>Reloj inyectable (controlable en pruebas) con la fecha local de Costa Rica.</summary>
public interface IReloj
{
    /// <summary>Fecha de hoy en Costa Rica (UTC-6, sin horario de verano).</summary>
    DateOnly HoyCR();
}
