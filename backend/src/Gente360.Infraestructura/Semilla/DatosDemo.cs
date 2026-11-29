using Gente360.Dominio.Expediente;

namespace Gente360.Infraestructura.Semilla;

/// <summary>
/// Dataset estatico del ambiente demo (dos instituciones, arbol de unidades, personas y nombramientos).
/// Solo datos: la logica idempotente vive en <see cref="Sembrador"/>. Cambiar la forma de la demo no toca la logica.
/// </summary>
public static class DatosDemo
{
    public const string CodigoColegio = "colegio";
    public const string CorreoAdminColegio = "admin@colegio.dev";
    public const string CorreoJefatura = "jefe@ifam.dev";
    public const string RolJefatura = "jefatura";
    /// <summary>Cedula de la persona ligada al usuario de jefatura (unidad TI).</summary>
    public const string CedulaJefeTI = "1-0900-0101";

    public sealed record UnidadDemo(string Codigo, string Nombre, string? PadreCodigo);

    public sealed record PersonaDemo(string Cedula, string Nombre, string Apellido1, string? Apellido2, string UnidadCodigo,
        string Puesto, string Clase, string Jornada, Condicion Condicion, int AnosAtras);

    // Padres SIEMPRE antes que hijos (la FK compuesta exige que el padre exista).
    public static readonly UnidadDemo[] UnidadesIfam =
    [
        new("DG", "Direcci\u00f3n General", null),
        new("TI", "Tecnolog\u00edas de Informaci\u00f3n", "DG"),
        new("TI-DES", "Desarrollo", "TI"),
        new("TI-SOP", "Soporte", "TI"),
        new("RH", "Recursos Humanos", "DG"),
        new("FIN", "Financiero", "DG"),
    ];

    public static readonly PersonaDemo[] PersonasIfam =
    [
        new("1-0500-0001", "Mar\u00eda", "Rojas", "Vargas", "DG", "Director General", "Gerente", "Tiempo completo", Condicion.Confianza, 3),
        new("1-0500-0002", "Andrea", "Mora", "Solano", "DG", "Asistente de Direcci\u00f3n", "Profesional 1", "Tiempo completo", Condicion.Propiedad, 2),
        new(CedulaJefeTI, "Carlos", "Jim\u00e9nez", "Salas", "TI", "Jefe de Tecnolog\u00edas de Informaci\u00f3n", "Profesional Jefe", "Tiempo completo", Condicion.Propiedad, 3),
        new("1-0900-0102", "Luis", "Quesada", "Arce", "TI-DES", "Desarrollador Senior", "Profesional 2", "Tiempo completo", Condicion.Propiedad, 3),
        new("1-0900-0103", "Daniela", "Campos", "Brenes", "TI-DES", "Desarrolladora", "Profesional 1", "Tiempo completo", Condicion.Interino, 2),
        new("1-0900-0104", "Jos\u00e9", "Araya", "Chaves", "TI-DES", "Analista de Calidad", "Profesional 1", "Tiempo completo", Condicion.PlazoFijo, 1),
        new("1-0900-0105", "Sof\u00eda", "Mendoza", "Ulate", "TI-SOP", "T\u00e9cnica de Soporte", "T\u00e9cnico 2", "Tiempo completo", Condicion.Propiedad, 3),
        new("1-0900-0106", "Pablo", "Vega", "Rivera", "TI-SOP", "T\u00e9cnico de Soporte", "T\u00e9cnico 1", "Tiempo completo", Condicion.Interino, 1),
        new("1-0700-0201", "Laura", "Fonseca", "Alfaro", "RH", "Jefa de Recursos Humanos", "Profesional Jefe", "Tiempo completo", Condicion.Propiedad, 3),
        new("1-0700-0202", "Gabriel", "Cordero", "Porras", "RH", "Analista de Recursos Humanos", "Profesional 2", "Tiempo completo", Condicion.Propiedad, 2),
        new("1-0700-0203", "Karla", "Siles", "Madrigal", "RH", "Asistente de Recursos Humanos", "T\u00e9cnico 2", "Tiempo completo", Condicion.PlazoFijo, 1),
        new("1-0600-0301", "Roberto", "Barrantes", "Naranjo", "FIN", "Director Financiero", "Profesional Jefe", "Tiempo completo", Condicion.Confianza, 3),
        new("1-0600-0302", "Natalia", "Zamora", "Castro", "FIN", "Contadora", "Profesional 2", "Tiempo completo", Condicion.Propiedad, 2),
        new("1-0600-0303", "Esteban", "Montero", "Leiva", "FIN", "Tesorero", "Profesional 1", "Medio tiempo", Condicion.Interino, 1),
    ];

    public static readonly UnidadDemo[] UnidadesColegio =
    [
        new("MAT", "Departamento de Matem\u00e1tica", null),
        new("CIE", "Departamento de Ciencias", null),
    ];

    public static readonly PersonaDemo[] PersonasColegio =
    [
        new("2-0300-0001", "Ana", "Herrera", "Pizarro", "MAT", "Docente de Matem\u00e1tica", "Docente MT-5", "Tiempo completo", Condicion.Propiedad, 3),
        new("2-0300-0002", "Marco", "Soto", "Guill\u00e9n", "MAT", "Docente de Matem\u00e1tica", "Docente MT-4", "Tiempo completo", Condicion.Interino, 2),
        new("2-0300-0003", "Elena", "Ram\u00edrez", "Cubero", "MAT", "Coordinadora de Matem\u00e1tica", "Docente MT-6", "Tiempo completo", Condicion.Propiedad, 3),
        new("2-0300-0004", "Diego", "Padilla", "Retana", "CIE", "Docente de Biolog\u00eda", "Docente MT-4", "Tiempo completo", Condicion.Propiedad, 2),
        new("2-0300-0005", "Valeria", "Umana", "Segura", "CIE", "Docente de Qu\u00edmica", "Docente MT-3", "Medio tiempo", Condicion.PlazoFijo, 1),
        new("2-0300-0006", "Fabi\u00e1n", "Garita", "Ledezma", "CIE", "Docente de F\u00edsica", "Docente MT-4", "Tiempo completo", Condicion.Interino, 1),
    ];
}
