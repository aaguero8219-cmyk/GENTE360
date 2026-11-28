namespace Gente360.Dominio.Seguridad;

public interface IAutorizacion
{
    /// <summary>
    /// Puede el usuario ejecutar recurso.accion? <paramref name="institucionId"/> es la institucion del
    /// objeto a operar (null = la propia del usuario). Bypass: admin de plataforma (global) y
    /// admin de institucion (solo dentro de su institucion).
    /// </summary>
    bool Puede(Usuario usuario, string recurso, string accion, long? institucionId = null);
}
