using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;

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

    // ---------------------------------------------------------------- atestados demo (todos nacen Pendiente) ----------

    public sealed record GradoDemo(string Cedula, bool Posgrado, string Carrera, string Titulo, int Anio, string Registro);
    public sealed record CertificacionDemo(string Cedula, string Nombre, string Emisora, string Numero, int Anio, int? AniosVigencia);
    public sealed record CapacitacionDemo(string Cedula, string Nombre, string Entidad, ModalidadCapacitacion Modalidad, decimal Horas, int Anio, string Area, bool Institucional);
    public sealed record ExperienciaDemo(string Cedula, string Empleador, bool Interna, bool SectorPublico, string Puesto, TipoExperiencia Tipo, int AnioInicio, int? AnioFin, string Descripcion);
    public sealed record IdiomaDemo(string Cedula, string Nombre, NivelMcer Nivel);

    public static readonly GradoDemo[] GradosIfam =
    [
        new("1-0900-0102", false, "Ingenier\u00eda en Sistemas", "Licenciatura en Ingenier\u00eda en Sistemas", 2012, "T-2012-0412"),
        new(CedulaJefeTI, true, "Administraci\u00f3n de Proyectos", "Maestr\u00eda en Administraci\u00f3n de Proyectos", 2016, "T-2016-0877"),
        new("1-0700-0201", false, "Administraci\u00f3n de Empresas", "Licenciatura en Administraci\u00f3n de Empresas", 2010, "T-2010-0233"),
        new("1-0600-0302", false, "Contadur\u00eda P\u00fablica", "Licenciatura en Contadur\u00eda P\u00fablica", 2014, "T-2014-0561"),
    ];

    public static readonly CertificacionDemo[] CertificacionesIfam =
    [
        new(CedulaJefeTI, "Project Management Professional (PMP)", "Project Management Institute", "PMP-1234567", 2019, 3),
        new("1-0900-0105", "CompTIA A+", "CompTIA", "COMP-A-778812", 2022, null),
    ];

    public static readonly CapacitacionDemo[] CapacitacionesIfam =
    [
        new("1-0900-0103", "Desarrollo seguro de aplicaciones", "Instituto Nacional de Aprendizaje", ModalidadCapacitacion.Aprovechamiento, 40m, 2025, "Seguridad inform\u00e1tica", true),
        new("1-0700-0202", "Gesti\u00f3n del talento humano en el sector p\u00fablico", "Direcci\u00f3n General de Servicio Civil", ModalidadCapacitacion.Participacion, 24m, 2024, "Recursos humanos", true),
        new("1-0700-0201", "Taller de evaluaci\u00f3n del desempe\u00f1o", "IFAM", ModalidadCapacitacion.Impartido, 8m, 2025, "Recursos humanos", true),
    ];

    public static readonly ExperienciaDemo[] ExperienciasIfam =
    [
        new("1-0900-0102", "Banco Nacional de Costa Rica", false, true, "Desarrollador de software", TipoExperiencia.Profesional, 2013, 2020, "Desarrollo y mantenimiento de sistemas internos."),
        new(CedulaJefeTI, "IFAM", true, true, "Coordinador de Desarrollo", TipoExperiencia.Jefatura, 2018, 2022, "Coordinaci\u00f3n del equipo de desarrollo institucional."),
        new("1-0600-0301", "Empresa Privada Demo S.A.", false, false, "Contador general", TipoExperiencia.Profesional, 2011, 2017, "Cierres contables y estados financieros."),
    ];

    public static readonly IdiomaDemo[] IdiomasIfam =
    [
        new("1-0900-0102", "Ingl\u00e9s", NivelMcer.B2),
        new("1-0700-0202", "Ingl\u00e9s", NivelMcer.B1),
        new("1-0500-0001", "Franc\u00e9s", NivelMcer.A2),
    ];

    public sealed record DocumentoDemo(string Cedula, string Nombre, string Contenido);

    public const string CodigoTipoDocumental = "constancia-demo";

    public static readonly DocumentoDemo[] DocumentosIfam =
    [
        new("1-0900-0102", "Titulo de licenciatura (demo)", "Contenido dummy de demostracion: titulo de licenciatura."),
        new(CedulaJefeTI, "Certificado PMP (demo)", "Contenido dummy de demostracion: certificado PMP."),
        new(CedulaJefeTI, "Constancia laboral (demo)", "Contenido dummy de demostracion: constancia laboral."),
    ];

    public static readonly DocumentoDemo[] DocumentosColegio =
    [
        new("2-0300-0001", "Titulo de licenciatura (demo)", "Contenido dummy de demostracion: titulo docente."),
    ];

    public static readonly GradoDemo[] GradosColegio =
    [
        new("2-0300-0001", false, "Ense\u00f1anza de la Matem\u00e1tica", "Licenciatura en Ense\u00f1anza de la Matem\u00e1tica", 2011, "T-2011-0101"),
        new("2-0300-0004", false, "Biolog\u00eda", "Licenciatura en Biolog\u00eda", 2013, "T-2013-0202"),
    ];

    public static readonly IdiomaDemo[] IdiomasColegio =
    [
        new("2-0300-0003", "Ingl\u00e9s", NivelMcer.C1),
    ];
}
