namespace Gente360.Infraestructura.Seguridad;

public static class HashContrasena
{
    public static string Hash(string contrasena) => BCrypt.Net.BCrypt.HashPassword(contrasena, workFactor: 11);

    public static bool Verificar(string contrasena, string hash)
    {
        try { return BCrypt.Net.BCrypt.Verify(contrasena, hash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }
}
