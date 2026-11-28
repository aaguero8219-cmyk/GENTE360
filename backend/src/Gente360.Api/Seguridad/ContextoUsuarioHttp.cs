using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Seguridad;

/// <summary>Actor de la peticion: claim "sub" del JWT (null si anonimo o no numerico).</summary>
public sealed class ContextoUsuarioHttp(IHttpContextAccessor accesor) : IContextoUsuario
{
    public long? UsuarioId =>
        long.TryParse(accesor.HttpContext?.User.FindFirst("sub")?.Value, out var id) ? id : null;
}
