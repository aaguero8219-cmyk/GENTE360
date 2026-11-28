using System.Security.Cryptography;
using System.Text;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Semilla;

/// <summary>
/// Semilla IDEMPOTENTE para dejar el sistema usable de punta a punta: catalogos globales base, la institucion
/// IFAM demo y dos usuarios administradores (plataforma e institucion). Se ejecuta con la cadena ADMIN
/// (superusuario, sin RLS). Correrla N veces equivale a correrla una: todo se inserta solo si no existe.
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

        await SembrarCatalogosGlobales(db, ct);
        var institucionId = await SembrarInstitucion(db, ct);

        var nuevas = new List<(string Rol, string Correo, string Clave)>();
        var rolPlataforma = await AsegurarRol(db, null, RolAdminPlataforma, ct);
        var rolInstitucion = await AsegurarRol(db, institucionId, RolAdminInstitucion, ct);
        await AsegurarAdmin(db, null, CorreoAdminPlataforma, "Administrador de plataforma", rolPlataforma, nuevas, ct);
        await AsegurarAdmin(db, institucionId, CorreoAdminInstitucion, "Administrador IFAM (demo)", rolInstitucion, nuevas, ct);

        await tx.CommitAsync(ct);
        if (nuevas.Count > 0) EscribirCredenciales(rutaCredenciales, nuevas);
        return nuevas.Count;
    }

    private static async Task SembrarCatalogosGlobales(Gente360DbContext db, CancellationToken ct)
    {
        foreach (var (codigo, nombre) in new[]
        {
            ("CR", "Costa Rica"), ("PA", "Panam\u00e1"), ("NI", "Nicaragua"), ("SV", "El Salvador"), ("GT", "Guatemala"),
            ("HN", "Honduras"), ("MX", "M\u00e9xico"), ("CO", "Colombia"), ("ES", "Espa\u00f1a"), ("US", "Estados Unidos"),
        })
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pais (codigo, nombre) SELECT {codigo}, {nombre} WHERE NOT EXISTS (SELECT 1 FROM pais WHERE codigo = {codigo})", ct);

        var orden = 0;
        foreach (var nombre in new[]
        {
            "Primaria", "Secundaria", "T\u00e9cnico", "Diplomado", "Bachillerato universitario",
            "Licenciatura", "Maestr\u00eda", "Doctorado",
        })
        {
            orden++;
            var o = orden;
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO nivel_academico (nombre, orden) SELECT {nombre}, {o} WHERE NOT EXISTS (SELECT 1 FROM nivel_academico WHERE nombre = {nombre})", ct);
        }

        foreach (var nombre in new[]
        {
            "Universidad de Costa Rica", "Instituto Tecnol\u00f3gico de Costa Rica", "Universidad Nacional",
            "Universidad Estatal a Distancia", "Universidad T\u00e9cnica Nacional", "Instituto Nacional de Aprendizaje",
        })
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO institucion_educativa (nombre, pais_codigo) SELECT {nombre}, 'CR' WHERE NOT EXISTS (SELECT 1 FROM institucion_educativa WHERE nombre = {nombre})", ct);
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

    private static async Task<long> AsegurarRol(Gente360DbContext db, long? institucionId, string nombre, CancellationToken ct)
    {
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.InstitucionId == institucionId && r.Nombre == nombre, ct);
        if (rol is null)
        {
            rol = new Rol { InstitucionId = institucionId, Nombre = nombre, EsAdmin = true };
            db.Roles.Add(rol);
            await db.SaveChangesAsync(ct);
        }
        return rol.Id;
    }

    private static async Task AsegurarAdmin(Gente360DbContext db, long? institucionId, string correo, string nombre,
        long rolId, List<(string Rol, string Correo, string Clave)> nuevas, CancellationToken ct)
    {
        if (await db.Usuarios.AnyAsync(u => u.InstitucionId == institucionId && u.Correo == correo, ct)) return;
        var clave = GenerarClave();
        var u = new Usuario { InstitucionId = institucionId, Correo = correo, Nombre = nombre, ContrasenaHash = HashContrasena.Hash(clave) };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync(ct);
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rolId, InstitucionId = institucionId });
        await db.SaveChangesAsync(ct);
        nuevas.Add((institucionId is null ? "plataforma" : CodigoInstitucion, u.Correo, clave));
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
