namespace Gente360.Dominio.Seguridad;

/// <summary>Recursos a los que NO aplica el bypass de administracion: exigen permiso explicito y confirmacion de custodia.</summary>
public static class RecursosReservados
{
    public const string Planilla = "planilla";
    private static readonly HashSet<string> _todos = new(StringComparer.Ordinal) { Planilla };
    public static bool Es(string recurso) => _todos.Contains(recurso);

    /// <summary>Todos los recursos reservados, como arreglo (traducible por EF en consultas).</summary>
    public static string[] Todos() => [.. _todos];
}
