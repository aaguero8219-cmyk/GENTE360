namespace Gente360.Infraestructura.Seguridad;

public static class HashContrasena
{
    public static string Hash(string contrasena) => BCrypt.Net.BCrypt.HashPassword(contrasena, workFactor: 11);

    /// <summary>False ante cualquier entrada invalida (contrasena o hash nulo/vacio/mal formado).</summary>
    public static bool Verificar(string? contrasena, string? hash)
    {
        if (string.IsNullOrEmpty(contrasena) || string.IsNullOrEmpty(hash)) return false;
        try { return BCrypt.Net.BCrypt.Verify(contrasena, hash); }
        catch (Exception) { return false; }
    }
}
