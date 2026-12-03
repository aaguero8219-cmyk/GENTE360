using Gente360.Dominio.Constancias;
using Gente360.Infraestructura.Constancias;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Repositorios de constancias ejercidos con el rol de la app (RLS real): numeracion CONST-AAAA-NNNNNN secuencial
/// por (institucion, anio) calculada dentro de la transaccion, escritura atomica de las DOS tablas (emitida +
/// verificacion), reintento unico ante colision de numero, anulacion que voltea 'vigente', y lectura publica de
/// verificacion por codigo sin institucion fijada en el contexto.
/// </summary>
public class ConstanciasRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Emision = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private Gente360DbContext App(long? inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private static (ConstanciaEmitida C, VerificacionConstancia V) Par(long inst, long persona, string codigo)
    {
        var c = new ConstanciaEmitida
        {
            InstitucionId = inst, PersonaId = persona, Tipo = TipoConstancia.Laboral, Codigo = codigo,
            HuellaSha256 = "h", ReferenciaObjeto = "obj/" + codigo, ContenidoSnapshotJson = "{}",
            Estado = EstadoConstancia.Vigente, EmitidoPor = 1, FechaEmision = Emision,
        };
        var v = new VerificacionConstancia
        {
            Codigo = codigo, InstitucionId = inst, InstitucionNombre = "Inst", PersonaNombre = "N A",
            Tipo = TipoConstancia.Laboral, FechaEmision = DateOnly.FromDateTime(Emision.UtcDateTime), HuellaSha256 = "h", Vigente = true,
        };
        return (c, v);
    }

    private static string Cod() => "cod-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task CrearAsync_numera_000001_y_luego_000002_en_el_mismo_anio()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cr-num");
        var persona = await VacSiembra.Persona(d, inst, "cr-num", null, conPrograma: false);

        await using var db = App(inst);
        var (c1, v1) = Par(inst, persona, Cod());
        var r1 = await new ConstanciaRepositorio(db).CrearAsync(c1, v1, 1);
        Assert.Equal("CONST-2026-000001", r1.Numero);

        await using var db2 = App(inst);
        var (c2, v2) = Par(inst, persona, Cod());
        var r2 = await new ConstanciaRepositorio(db2).CrearAsync(c2, v2, 1);
        Assert.Equal("CONST-2026-000002", r2.Numero);
    }

    [Fact]
    public async Task CrearAsync_escribe_las_dos_tablas_en_una_transaccion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cr-dostablas");
        var persona = await VacSiembra.Persona(d, inst, "cr-dostablas", null, conPrograma: false);
        var codigo = Cod();

        await using var db = App(inst);
        var (c, v) = Par(inst, persona, codigo);
        var r = await new ConstanciaRepositorio(db).CrearAsync(c, v, 1);

        await using var admin = d.Admin();
        Assert.True(await admin.ConstanciasEmitidas.AnyAsync(x => x.Id == r.Id && x.Numero == "CONST-2026-000001"));
        // La fila de verificacion quedo escrita en la MISMA operacion y es legible por su codigo.
        var ver = await new VerificacionConstanciaRepositorio(App(inst)).ObtenerPorCodigoAsync(codigo);
        Assert.NotNull(ver);
        Assert.Equal(codigo, ver!.Codigo);
    }

    [Fact]
    public async Task CrearAsync_reintenta_una_vez_ante_colision_de_numero_y_toma_el_siguiente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cr-colision");
        var persona = await VacSiembra.Persona(d, inst, "cr-colision", null, conPrograma: false);

        // Interceptor que, en la PRIMERA grabacion del alta, simula una carrera insertando ya el CONST-2026-000001
        // (via admin, confirmado): el INSERT del repo choca contra ux_constancia_institucion_numero (23505) y el
        // reintento debe recomputar y tomar 000002.
        var ctx = new ContextoPrueba { InstitucionId = inst };
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>()
            .UseNpgsql(pg.CadenaApp)
            .AddInterceptors(new InstitucionConnectionInterceptor(ctx), new InsertarColisionUnaVez(pg.CadenaAdmin, inst, persona, 2026))
            .Options;
        await using var db = new Gente360DbContext(opciones);

        var (c, v) = Par(inst, persona, Cod());
        var r = await new ConstanciaRepositorio(db).CrearAsync(c, v, 1);
        Assert.Equal("CONST-2026-000002", r.Numero);

        await using var admin = d.Admin();
        Assert.Equal(2, await admin.ConstanciasEmitidas.CountAsync(x => x.InstitucionId == inst)); // la carrera + la del repo
    }

    [Fact]
    public async Task AnularAsync_pone_estado_anulada_y_apaga_la_verificacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cr-anula");
        var persona = await VacSiembra.Persona(d, inst, "cr-anula", null, conPrograma: false);
        var codigo = Cod();

        await using var db = App(inst);
        var (c, v) = Par(inst, persona, codigo);
        var r = await new ConstanciaRepositorio(db).CrearAsync(c, v, 1);

        await using var db2 = App(inst);
        var repo2 = new ConstanciaRepositorio(db2);
        var cargada = await repo2.ObtenerAsync(inst, r.Id);
        Assert.NotNull(cargada);
        await repo2.AnularAsync(cargada!, 7, "Cese del funcionario");

        await using var admin = d.Admin();
        var ce = await admin.ConstanciasEmitidas.AsNoTracking().SingleAsync(x => x.Id == r.Id);
        Assert.Equal(EstadoConstancia.Anulada, ce.Estado);
        Assert.Equal(7, ce.AnuladoPor);
        Assert.NotNull(ce.FechaAnulacion);
        Assert.Equal("Cese del funcionario", ce.MotivoAnulacion);
        var ver = await admin.VerificacionesConstancia.AsNoTracking().SingleAsync(x => x.Codigo == codigo);
        Assert.False(ver.Vigente);
        Assert.True(await admin.Bitacora.AnyAsync(b => b.Accion == "constancia_anulada" && b.EntidadId == r.Id.ToString()));
    }

    [Fact]
    public async Task ObtenerPorCodigoAsync_devuelve_la_fila_sin_institucion_en_el_contexto()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cr-verif");
        var persona = await VacSiembra.Persona(d, inst, "cr-verif", null, conPrograma: false);
        var codigo = Cod();

        await using var db = App(inst);
        var (c, v) = Par(inst, persona, codigo);
        await new ConstanciaRepositorio(db).CrearAsync(c, v, 1);

        // Contexto SIN institucion fijada (como el endpoint publico): verificacion_constancia no tiene RLS.
        await using var sinInst = App(null);
        var ver = await new VerificacionConstanciaRepositorio(sinInst).ObtenerPorCodigoAsync(codigo);
        Assert.NotNull(ver);
        Assert.Equal(codigo, ver!.Codigo);
        Assert.Equal(inst, ver.InstitucionId);
    }

    /// <summary>Simula una carrera: en la primera grabacion que incluye un alta de constancia inserta (via admin,
    /// fuera de la transaccion del repo) el numero que el repo acaba de calcular, forzando el 23505 una sola vez.</summary>
    private sealed class InsertarColisionUnaVez(string cadenaAdmin, long inst, long persona, int anio) : SaveChangesInterceptor
    {
        private bool _disparado;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!_disparado && eventData.Context is { } c && c.ChangeTracker.Entries<ConstanciaEmitida>().Any(e => e.State == EntityState.Added))
            {
                _disparado = true;
                var opciones = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(cadenaAdmin).Options;
                await using var admin = new Gente360DbContext(opciones);
                admin.ConstanciasEmitidas.Add(new ConstanciaEmitida
                {
                    InstitucionId = inst, PersonaId = persona, Tipo = TipoConstancia.Laboral,
                    Numero = $"CONST-{anio}-000001", Codigo = "carrera-" + Guid.NewGuid().ToString("N"),
                    HuellaSha256 = "h", ReferenciaObjeto = "obj", ContenidoSnapshotJson = "{}",
                    Estado = EstadoConstancia.Vigente, EmitidoPor = 1,
                    FechaEmision = new DateTimeOffset(anio, 6, 1, 0, 0, 0, TimeSpan.Zero),
                });
                await admin.SaveChangesAsync(ct);
            }
            return result;
        }
    }
}
