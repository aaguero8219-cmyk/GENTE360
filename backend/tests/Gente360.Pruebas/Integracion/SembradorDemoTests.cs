using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.Atestados;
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

    private static readonly string RutaAlmacen = Path.Combine(Path.GetTempPath(), "g360-almacen-demo");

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
            await db.GradosAcademicos.CountAsync(),
            await db.Certificaciones.CountAsync(),
            await db.Capacitaciones.CountAsync(),
            await db.ExperienciasLaborales.CountAsync(),
            await db.Idiomas.CountAsync(),
            await db.Documentos.CountAsync(),
            await db.TiposDocumentales.CountAsync(),
        ];
    }

    [Fact]
    public async Task Sembrar_crea_dos_instituciones_con_unidades_personas_nombramientos()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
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
    public async Task Sembrar_crea_atestados_variados()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
            await using var db = new DatosTenant(pg).Admin();
            Assert.True(await db.GradosAcademicos.AnyAsync());
            Assert.True(await db.Certificaciones.AnyAsync());
            Assert.True(await db.Capacitaciones.AnyAsync());
            Assert.True(await db.ExperienciasLaborales.AnyAsync());
            Assert.True(await db.Idiomas.AnyAsync());
            Assert.All(await db.GradosAcademicos.ToListAsync(), a => Assert.Equal(EstadoVerificacion.Pendiente, a.EstadoVerificacion));
            Assert.All(await db.Certificaciones.ToListAsync(), a => Assert.Equal(EstadoVerificacion.Pendiente, a.EstadoVerificacion));
            Assert.All(await db.Capacitaciones.ToListAsync(), a => Assert.Equal(EstadoVerificacion.Pendiente, a.EstadoVerificacion));
            Assert.All(await db.ExperienciasLaborales.ToListAsync(), a => Assert.Equal(EstadoVerificacion.Pendiente, a.EstadoVerificacion));
            Assert.All(await db.Idiomas.ToListAsync(), a => Assert.Equal(EstadoVerificacion.Pendiente, a.EstadoVerificacion));
            var personas = (await db.GradosAcademicos.Select(a => a.PersonaId).ToListAsync())
                .Concat(await db.Capacitaciones.Select(a => a.PersonaId).ToListAsync())
                .Concat(await db.Idiomas.Select(a => a.PersonaId).ToListAsync()).Distinct().Count();
            Assert.True(personas >= 3);
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public async Task Sembrar_crea_documentos()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
            await using var db = new DatosTenant(pg).Admin();
            var inst = await db.Instituciones.Where(i => i.Codigo == "ifam" || i.Codigo == "colegio").Select(i => i.Id).ToListAsync();
            foreach (var id in inst)
                Assert.True(await db.TiposDocumentales.AnyAsync(t => t.InstitucionId == id));
            var docs = await db.Documentos.ToListAsync();
            Assert.True(docs.Count >= 2);
            Assert.All(docs, d =>
            {
                Assert.Equal(64, d.HuellaSha256.Length);
                Assert.Equal(d.HuellaSha256.ToLowerInvariant(), d.HuellaSha256);
                Assert.False(string.IsNullOrWhiteSpace(d.ReferenciaObjeto));
                Assert.True(d.TamanoBytes > 0);
                Assert.Equal("normal", d.Confidencialidad);
            });
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public async Task Sembrar_es_idempotente()
    {
        var ruta = RutaTemporal();
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
            var primera = await Contar();
            var texto1 = File.Exists(ruta) ? File.ReadAllText(ruta) : null;
            var nuevos = await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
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
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta, rutaAlmacen: RutaAlmacen);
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
