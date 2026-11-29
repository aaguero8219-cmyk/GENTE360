using System.Security.Cryptography;
using System.Text;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using static Gente360.Infraestructura.Semilla.DatosDemo;

namespace Gente360.Infraestructura.Semilla;

/// <summary>
/// Semilla IDEMPOTENTE para dejar el sistema usable de punta a punta: la institucion
/// IFAM demo y dos usuarios administradores (plataforma e institucion), mas un ambiente demo multiinstitucion
/// (arbol de unidades, personas, nombramientos vigentes y un rol de jefatura NO admin). Se ejecuta con la cadena ADMIN
/// (superusuario, sin RLS). Los catalogos globales NO se siembran aqui: los siembra la migracion (fuente unica). Correrla N veces equivale a correrla una: todo se inserta solo si no existe.
/// Las contrasenas se generan al azar SOLO cuando el usuario se crea y se escriben en un archivo local DEV
/// (nunca en el repo ni en la configuracion); si el usuario ya existe no se toca ni se reescribe nada.
/// </summary>
public static class Sembrador
{
    public const string CodigoInstitucion = "ifam";
    public const string CorreoAdminPlataforma = "admin@gente360.dev";
    public const string CorreoAdminInstitucion = "admin@ifam.dev";
    public const string RolAdminPlataforma = "admin_plataforma";
    public const string RolAdminInstitucion = "admin";

    /// <summary>Devuelve cuantos usuarios se crearon en esta corrida (0 en corridas repetidas).</summary>
    public static async Task<int> EjecutarAsync(string cadenaAdmin, string rutaCredenciales, CancellationToken ct = default)
    {
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(cadenaAdmin).Options;
        await using var db = new Gente360DbContext(opciones);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var institucionId = await SembrarInstitucion(db, ct);

        var nuevas = new List<(string Rol, string Correo, string Clave)>();
        var rolPlataforma = await AsegurarRol(db, null, RolAdminPlataforma, ct);
        var rolInstitucion = await AsegurarRol(db, institucionId, RolAdminInstitucion, ct);
        await AsegurarAdmin(db, null, CorreoAdminPlataforma, "Administrador de plataforma", rolPlataforma, nuevas, ct, etiqueta: "plataforma");
        await AsegurarAdmin(db, institucionId, CorreoAdminInstitucion, "Administrador IFAM (demo)", rolInstitucion, nuevas, ct);

        await SembrarDemo(db, institucionId, nuevas, ct);

        await tx.CommitAsync(ct);
        if (nuevas.Count > 0) EscribirCredenciales(rutaCredenciales, nuevas);
        return nuevas.Count;
    }

    private static async Task<long> SembrarInstitucion(Gente360DbContext db, CancellationToken ct)
    {
        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoInstitucion, ct);
        if (inst is not null) return inst.Id;
        inst = new Institucion
        {
            Codigo = CodigoInstitucion,
            Nombre = "Instituto de Fomento y Asesor\u00eda Municipal (demo)",
            Tipo = TipoInstitucion.Publico,
            PaqueteNormativo = "cr-sector-publico",
            TerminologiaJson = "{\"persona\":\"Funcionario\",\"unidad\":\"Departamento\"}",
            MarcaJson = "{\"colorPrimario\":\"#1D2958\",\"colorSecundario\":\"#C9A84C\"}",
            ModulosJson = "[\"expediente\",\"personas\"]",
        };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync(ct);
        return inst.Id;
    }

    private static async Task<long> AsegurarRol(Gente360DbContext db, long? institucionId, string nombre, CancellationToken ct,
        bool esAdmin = true)
    {
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.InstitucionId == institucionId && r.Nombre == nombre, ct);
        if (rol is null)
        {
            rol = new Rol { InstitucionId = institucionId, Nombre = nombre, EsAdmin = esAdmin };
            db.Roles.Add(rol);
            await db.SaveChangesAsync(ct);
        }
        return rol.Id;
    }

    private static async Task AsegurarAdmin(Gente360DbContext db, long? institucionId, string correo, string nombre,
        long rolId, List<(string Rol, string Correo, string Clave)> nuevas, CancellationToken ct,
        string? etiqueta = null, long? personaId = null)
    {
        if (await db.Usuarios.AnyAsync(u => u.InstitucionId == institucionId && u.Correo == correo, ct)) return;
        var clave = GenerarClave();
        var u = new Usuario
        {
            InstitucionId = institucionId, Correo = correo, Nombre = nombre,
            ContrasenaHash = HashContrasena.Hash(clave), PersonaId = personaId,
        };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync(ct);
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rolId, InstitucionId = institucionId });
        await db.SaveChangesAsync(ct);
        nuevas.Add((etiqueta ?? CodigoInstitucion, u.Correo, clave));
    }

    // ---------------------------------------------------------------- ambiente demo (multiinstitucion) ----------------

    private static async Task SembrarDemo(Gente360DbContext db, long ifamId,
        List<(string Rol, string Correo, string Clave)> nuevas, CancellationToken ct)
    {
        // IFAM: arbol de unidades, personas, nombramientos vigentes y jefatura de TI.
        var unidadesIfam = await SembrarUnidades(db, ifamId, UnidadesIfam, ct);
        var personasIfam = await SembrarPersonas(db, ifamId, PersonasIfam, unidadesIfam, ct);
        await SembrarNombramientos(db, ifamId, PersonasIfam, personasIfam, unidadesIfam, ct);

        var jefeId = personasIfam[CedulaJefeTI];
        var ti = await db.Unidades.FirstAsync(u => u.Id == unidadesIfam["TI"], ct);
        if (ti.JefaturaPersonaId != jefeId)
        {
            ti.JefaturaPersonaId = jefeId;
            await db.SaveChangesAsync(ct);
        }

        // Rol NO admin: ve solo su poblacion (unidad + descendientes). NO tiene personas.ver.todas.
        var rolJefatura = await AsegurarRol(db, ifamId, DatosDemo.RolJefatura, ct, esAdmin: false);
        await AsegurarPermisos(db, rolJefatura, ifamId, [("personas", "ver"), ("expediente", "ver")], ct);
        await AsegurarAdmin(db, ifamId, CorreoJefatura, "Jefatura de TI (demo)", rolJefatura, nuevas, ct, etiqueta: DatosDemo.RolJefatura, personaId: jefeId);

        // Segunda institucion: marca, terminologia y modulos propios.
        var colegioId = await SembrarColegio(db, ct);
        var rolAdminColegio = await AsegurarRol(db, colegioId, RolAdminInstitucion, ct);
        await AsegurarAdmin(db, colegioId, CorreoAdminColegio, "Administrador Colegio (demo)", rolAdminColegio,
            nuevas, ct, etiqueta: CodigoColegio);
        var unidadesColegio = await SembrarUnidades(db, colegioId, UnidadesColegio, ct);
        var personasColegio = await SembrarPersonas(db, colegioId, PersonasColegio, unidadesColegio, ct);
        await SembrarNombramientos(db, colegioId, PersonasColegio, personasColegio, unidadesColegio, ct);
    }

    private static async Task<long> SembrarColegio(Gente360DbContext db, CancellationToken ct)
    {
        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoColegio, ct);
        if (inst is not null) return inst.Id;
        inst = new Institucion
        {
            Codigo = CodigoColegio,
            Nombre = "Colegio T\u00e9cnico Profesional (demo)",
            Tipo = TipoInstitucion.Publico,
            PaqueteNormativo = "cr-educacion",
            TerminologiaJson = "{\"persona\":\"Docente\",\"unidad\":\"Departamento Acad\u00e9mico\"}",
            MarcaJson = "{\"colorPrimario\":\"#0F5132\",\"colorSecundario\":\"#B8860B\"}",
            ModulosJson = "[\"expediente\",\"personas\"]",
        };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync(ct);
        return inst.Id;
    }

    /// <summary>Crea las unidades que falten (padres primero) y devuelve codigo -> id.</summary>
    private static async Task<Dictionary<string, long>> SembrarUnidades(Gente360DbContext db, long institucionId,
        UnidadDemo[] datos, CancellationToken ct)
    {
        var ids = await db.Unidades.Where(u => u.InstitucionId == institucionId).ToDictionaryAsync(u => u.Codigo, u => u.Id, ct);
        foreach (var d in datos)
        {
            if (ids.ContainsKey(d.Codigo)) continue;
            var u = new Unidad
            {
                InstitucionId = institucionId, Codigo = d.Codigo, Nombre = d.Nombre,
                PadreId = d.PadreCodigo is null ? null : ids[d.PadreCodigo],
            };
            db.Unidades.Add(u);
            await db.SaveChangesAsync(ct);
            ids[d.Codigo] = u.Id;
        }
        return ids;
    }

    /// <summary>Crea las personas que falten y devuelve cedula -> id.</summary>
    private static async Task<Dictionary<string, long>> SembrarPersonas(Gente360DbContext db, long institucionId,
        PersonaDemo[] datos, Dictionary<string, long> unidades, CancellationToken ct)
    {
        var ids = await db.Personas
            .Where(p => p.InstitucionId == institucionId && p.TipoIdentificacion == TipoIdentificacion.Cedula)
            .ToDictionaryAsync(p => p.NumeroIdentificacion, p => p.Id, ct);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var d in datos)
        {
            if (ids.ContainsKey(d.Cedula)) continue;
            var ingreso = hoy.AddYears(-d.AnosAtras).AddDays(-30);
            var p = new Persona
            {
                InstitucionId = institucionId, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = d.Cedula,
                Nombre = d.Nombre, PrimerApellido = d.Apellido1, SegundoApellido = d.Apellido2,
                UnidadId = unidades[d.UnidadCodigo], Estado = EstadoPersona.Activo,
                FechaIngreso = ingreso, FechaBaseAntiguedad = ingreso, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync(ct);
            ids[d.Cedula] = p.Id;
        }
        return ids;
    }

    /// <summary>Un nombramiento vigente abierto por persona activa (la restriccion EXCLUDE impide solapes).</summary>
    private static async Task SembrarNombramientos(Gente360DbContext db, long institucionId, PersonaDemo[] datos,
        Dictionary<string, long> personas, Dictionary<string, long> unidades, CancellationToken ct)
    {
        var conVigente = (await db.Nombramientos
            .Where(n => n.InstitucionId == institucionId && n.VigenciaHasta == null)
            .Select(n => n.PersonaId).ToListAsync(ct)).ToHashSet();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var d in datos)
        {
            var personaId = personas[d.Cedula];
            if (conVigente.Contains(personaId)) continue;
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = institucionId, PersonaId = personaId, Puesto = d.Puesto, Clase = d.Clase,
                UnidadId = unidades[d.UnidadCodigo], Jornada = d.Jornada, Condicion = d.Condicion,
                VigenciaDesde = hoy.AddYears(-d.AnosAtras), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task AsegurarPermisos(Gente360DbContext db, long rolId, long institucionId,
        (string Recurso, string Accion)[] claves, CancellationToken ct)
    {
        foreach (var (recurso, accion) in claves)
        {
            var permisoId = await db.Permisos.Where(p => p.Recurso == recurso && p.Accion == accion)
                .Select(p => (long?)p.Id).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException($"Permiso {recurso}.{accion} ausente del catalogo (migraciones).");
            if (await db.RolPermisos.AnyAsync(rp => rp.RolId == rolId && rp.PermisoId == permisoId, ct)) continue;
            db.RolPermisos.Add(new RolPermiso { RolId = rolId, PermisoId = permisoId, InstitucionId = institucionId });
        }
        await db.SaveChangesAsync(ct);
    }

    private static string GenerarClave()
    {
        const string alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        var sb = new StringBuilder();
        for (var i = 0; i < 20; i++) sb.Append(alfabeto[RandomNumberGenerator.GetInt32(alfabeto.Length)]);
        return sb + "-9a"; // cumple mayuscula, minuscula y digito sin importar el azar
    }

    private static void EscribirCredenciales(string ruta, List<(string Rol, string Correo, string Clave)> nuevas)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ruta))!);
        var sb = new StringBuilder();
        if (!File.Exists(ruta))
        {
            sb.AppendLine("# SOLO DEV - credenciales de siembra de Gente 360. NO usar en QA/produccion. NO commitear.");
            sb.AppendLine("# Cambie estas contrasenas en cuanto se despliegue a un ambiente compartido.");
        }
        foreach (var (rol, correo, clave) in nuevas)
            sb.AppendLine($"{rol}\t{correo}\t{clave}");
        File.AppendAllText(ruta, sb.ToString());
    }
}
