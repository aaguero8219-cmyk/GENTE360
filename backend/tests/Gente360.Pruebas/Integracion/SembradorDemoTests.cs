using Gente360.Dominio.Comun;
using Gente360.Infraestructura.Seguridad;
using Gente360.Infraestructura.Semilla;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Ambiente demo del sembrador: dos instituciones, arbol de unidades, personas, nombramientos y jefatura por poblacion.</summary>
public class SembradorDemoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class RelojFijo : IReloj
    {
        public DateOnly HoyCR() => DateOnly.FromDateTime(DateTime.UtcNow);
    }

    private static string RutaTemporal() => Path.Combine(Path.GetTempPath(), "g360-demo-" + Guid.NewGuid().ToString("N") + ".txt");

    private async Task<long[]> Contar()
    {
        await using var db = new DatosTenant(pg).Admin();
        return
        [
            await db.Instituciones.CountAsync(i => i.Codigo == "ifam" || i.Codigo == "colegio"),
            await db.Unidades.CountAsync(),
            await db.Personas.CountAsync(),
            await db.Nombramientos.CountAsync(n => n.VigenciaHasta == null),
            await db.Usuarios.CountAsync(),
            await db.Roles.CountAsync(),
            await db.RolPermisos.CountAsync(),
        ];
    }

    [Fact]
    public async Task Sembrar_crea_dos_instituciones_con_unidades_personas_nombramientos()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            var c = await Contar();

            Assert.Equal(2, c[0]);
            Assert.Equal(8, c[1]);   // 6 IFAM + 2 colegio
            Assert.Equal(20, c[2]);  // 14 IFAM + 6 colegio
            Assert.Equal(20, c[3]);  // un nombramiento vigente por persona
            await using var db = new DatosTenant(pg).Admin();
            Assert.True(await db.Usuarios.AnyAsync(u => u.Correo == "jefe@ifam.dev"));
            Assert.True(await db.Usuarios.AnyAsync(u => u.Correo == "admin@colegio.dev"));
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public async Task Sembrar_es_idempotente()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            var primera = await Contar();
            var texto1 = File.Exists(ruta) ? File.ReadAllText(ruta) : null;
            var nuevos = await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            var segunda = await Contar();

            Assert.Equal(primera, segunda);
            Assert.Equal(0, nuevos);
            Assert.Equal(texto1, File.Exists(ruta) ? File.ReadAllText(ruta) : null);
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public async Task Jefatura_ve_solo_su_unidad_y_descendientes()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            await using var db = new DatosTenant(pg).Admin();
            var jefe = await db.Usuarios.AsNoTracking()
                .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
                .SingleAsync(u => u.Correo == "jefe@ifam.dev");
            Assert.NotNull(jefe.PersonaId);
            Assert.All(jefe.Roles, r => Assert.False(r.Rol.EsAdmin));
            Assert.Contains(jefe.Roles, r => r.Rol.Nombre == "jefatura" && !r.Rol.EsAdmin);
            var claves = jefe.Roles.SelectMany(r => r.Rol.Permisos).Select(p => p.Permiso.Clave).ToHashSet();
            Assert.Contains("personas.ver", claves);
            Assert.Contains("expediente.ver", claves);
            Assert.DoesNotContain("personas.ver.todas", claves);

            var alcance = await new AlcancePoblacion(db, new AutorizacionServicio(), new RelojFijo())
                .ResolverAsync(jefe, jefe.InstitucionId!.Value);

            var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == jefe.InstitucionId).ToListAsync();
            long Id(string codigo) => unidades.Single(u => u.Codigo == codigo).Id;
            var idDes = Id("TI-DES");
            var idRh = Id("RH");
            var desarrollo = await db.Personas.AsNoTracking().FirstAsync(p => p.UnidadId == idDes);
            var rh = await db.Personas.AsNoTracking().FirstAsync(p => p.UnidadId == idRh);

            Assert.False(alcance.EsTotal);
            Assert.True(alcance.Permite(desarrollo.UnidadId));
            Assert.True(alcance.Permite(Id("TI")));
            Assert.True(alcance.Permite(Id("TI-SOP")));
            Assert.False(alcance.Permite(rh.UnidadId));
            Assert.False(alcance.Permite(Id("FIN")));
            Assert.Equal(jefe.PersonaId, (await db.Unidades.AsNoTracking().SingleAsync(u => u.Codigo == "TI" && u.InstitucionId == jefe.InstitucionId)).JefaturaPersonaId);
        }
        finally { File.Delete(ruta); }
    }
}
