using System.Security.Cryptography;
using System.Text.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Catalogos;
using Gente360.Infraestructura.Constancias;
using Gente360.Infraestructura.Documentos;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlazaEntidad = Gente360.Dominio.Plazas.Plaza;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// El servicio de emision ejercido contra Postgres real (RLS por el rol de app): resuelve datos, genera el PDF,
/// lo guarda y lo persiste junto a su fila de verificacion. Verifica el feliz camino (Laboral/Salarial/TiempoLaborado)
/// y los fallos (sin salario, persona inactiva).
/// </summary>
public class ServicioConstanciasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 6, 15);

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private (ServicioConstancias Servicio, AlmacenObjetosLocal Almacen, Gente360DbContext Db) Montar(long inst)
    {
        var db = App(inst);
        var ruta = Path.Combine(Path.GetTempPath(), "gente360-constancias-" + Guid.NewGuid().ToString("N"));
        var almacen = AlmacenObjetosLocal.EnRuta(ruta);
        var servicio = new ServicioConstancias(
            new PersonaRepositorio(db),
            new NombramientoRepositorio(db),
            new PlazaRepositorio(db),
            new PeriodoNoComputableRepositorio(db),
            new InstitucionRepositorio(db),
            new CatalogoRepositorio(db),
            new RelojFijo(Hoy),
            new GeneradorConstanciaPdf(),
            almacen,
            new ConstanciaRepositorio(db),
            Options.Create(new ConstanciasOpciones { UrlVerificacionBase = "https://gente360.test/verificar/" }));
        return (servicio, almacen, db);
    }

    private async Task<long> Unidad(DatosTenant d, long inst, string nombre)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = nombre, Nombre = nombre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private async Task<long> Plaza(DatosTenant d, long inst, decimal? monto)
    {
        await using var db = d.Admin();
        var p = new PlazaEntidad
        {
            InstitucionId = inst, Numero = "PL-" + Guid.NewGuid().ToString("N")[..8], Clase = "Profesional 1",
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, MontoBase = monto,
            Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task Nombramiento(DatosTenant d, long inst, long persona, long? unidad, long? plaza)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Analista de Sistemas", Clase = "Profesional 1",
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, UnidadId = unidad, PlazaId = plaza,
            VigenciaDesde = new DateOnly(2018, 3, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<long> PersonaPasiva(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "pas-" + numero,
            Nombre = "Ex", PrimerApellido = "Colaborador", Estado = EstadoPersona.Pasivo,
            FechaIngreso = new DateOnly(2018, 3, 1), FechaBaseAntiguedad = new DateOnly(2018, 3, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Emitir_laboral_persiste_vigente_guarda_pdf_y_huella_coincide()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-laboral");
        var unidad = await Unidad(d, inst, "Unidad TI");
        var persona = await VacSiembra.Persona(d, inst, "sc-laboral", unidad, conPrograma: false);
        await Nombramiento(d, inst, persona, unidad, plaza: null);

        var (servicio, almacen, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.Laboral, actorId: 1);

        Assert.Null(r.Fallo);
        Assert.NotNull(r.Constancia);
        var c = r.Constancia!;
        Assert.Equal(EstadoConstancia.Vigente, c.Estado);
        Assert.StartsWith("CONST-2026-", c.Numero);
        Assert.False(string.IsNullOrWhiteSpace(c.ReferenciaObjeto));
        Assert.False(string.IsNullOrWhiteSpace(c.Codigo));

        // Huella == SHA-256 del PDF guardado (leido del almacen).
        await using (var guardado = await almacen.AbrirAsync(c.ReferenciaObjeto))
        {
            var huellaGuardada = Convert.ToHexStringLower(await SHA256.HashDataAsync(guardado));
            Assert.Equal(huellaGuardada, c.HuellaSha256);
        }

        // El PDF guardado empieza con el magic %PDF.
        await using (var guardado = await almacen.AbrirAsync(c.ReferenciaObjeto))
        {
            var buffer = new byte[4];
            Assert.Equal(4, await guardado.ReadAsync(buffer));
            Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46 }, buffer);
        }

        // Snapshot con los datos mostrados.
        using var snap = JsonDocument.Parse(c.ContenidoSnapshotJson);
        Assert.Equal("Laboral", snap.RootElement.GetProperty("tipo").GetString());
        Assert.Equal("Analista de Sistemas", snap.RootElement.GetProperty("puesto").GetString());
        Assert.Equal("Unidad TI", snap.RootElement.GetProperty("unidad").GetString());

        // La fila de verificacion publica quedo escrita y vigente.
        await using var admin = d.Admin();
        var ver = await admin.VerificacionesConstancia.AsNoTracking().SingleAsync(x => x.Codigo == c.Codigo);
        Assert.True(ver.Vigente);
        Assert.Equal(c.HuellaSha256, ver.HuellaSha256);
        Assert.Equal(TipoConstancia.Laboral, ver.Tipo);
    }

    [Fact]
    public async Task Emitir_salarial_incluye_salario_base_en_el_snapshot()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-salarial-ok");
        var unidad = await Unidad(d, inst, "Unidad Financiera");
        var persona = await VacSiembra.Persona(d, inst, "sc-salarial-ok", unidad, conPrograma: false);
        var plaza = await Plaza(d, inst, monto: 1_250_000m);
        await Nombramiento(d, inst, persona, unidad, plaza);

        var (servicio, _, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.Salarial, actorId: 1);

        Assert.Null(r.Fallo);
        Assert.NotNull(r.Constancia);
        using var snap = JsonDocument.Parse(r.Constancia!.ContenidoSnapshotJson);
        Assert.Equal(1_250_000m, snap.RootElement.GetProperty("salarioBase").GetDecimal());
    }

    [Fact]
    public async Task Emitir_salarial_sin_plaza_falla_con_sin_salario()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-salarial-no");
        var persona = await VacSiembra.Persona(d, inst, "sc-salarial-no", null, conPrograma: false);
        await Nombramiento(d, inst, persona, unidad: null, plaza: null);

        var (servicio, _, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.Salarial, actorId: 1);

        Assert.Null(r.Constancia);
        Assert.Equal(MotivoFalloEmision.SinSalario, r.Fallo);
    }

    [Fact]
    public async Task Emitir_tiempo_laborado_refleja_la_antiguedad_en_el_snapshot()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-tiempo");
        // Persona con FechaBaseAntiguedad 2020-01-01 (VacSiembra); a 2026-06-15 son 6 anios y 5 meses.
        var persona = await VacSiembra.Persona(d, inst, "sc-tiempo", null, conPrograma: false);

        var (servicio, _, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.TiempoLaborado, actorId: 1);

        Assert.Null(r.Fallo);
        Assert.NotNull(r.Constancia);
        using var snap = JsonDocument.Parse(r.Constancia!.ContenidoSnapshotJson);
        Assert.Equal(6, snap.RootElement.GetProperty("antiguedadAnios").GetInt32());
        Assert.Equal(5, snap.RootElement.GetProperty("antiguedadMeses").GetInt32());
    }

    [Fact]
    public async Task Emitir_sin_nombramiento_vigente_falla()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-sin-nom");
        var persona = await VacSiembra.Persona(d, inst, "sc-sin-nom", null, conPrograma: false);

        var (servicio, _, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.Laboral, actorId: 1);

        Assert.Null(r.Constancia);
        Assert.Equal(MotivoFalloEmision.SinNombramientoVigente, r.Fallo);
    }

    [Fact]
    public async Task Emitir_persona_pasiva_falla_con_persona_inactiva()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-pasivo");
        var persona = await PersonaPasiva(d, inst, "sc-pasivo");

        var (servicio, _, db) = Montar(inst);
        await using var _ = db;

        var r = await servicio.EmitirAsync(inst, persona, TipoConstancia.TiempoLaborado, actorId: 1);

        Assert.Null(r.Constancia);
        Assert.Equal(MotivoFalloEmision.PersonaInactiva, r.Fallo);
    }
}
