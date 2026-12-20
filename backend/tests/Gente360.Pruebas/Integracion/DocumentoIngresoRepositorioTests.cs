using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class DocumentoIngresoRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<(long Inst, long Persona, long TipoDoc)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = codigo + "-1",
            Nombre = "Ana", PrimerApellido = "Mora", FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        var t = new TipoDocumental { InstitucionId = inst, Codigo = "ing-" + codigo, Nombre = "Ingreso", Activo = true };
        db.TiposDocumentales.Add(t);
        await db.SaveChangesAsync();
        return (inst, p.Id, t.Id);
    }

    private static DocumentoIngreso Registro(long inst, long persona, string tipo = TipoDocumentoIngreso.HojaDelincuencia) => new()
    {
        InstitucionId = inst, PersonaId = persona, Tipo = tipo, FechaEmision = new DateOnly(2026, 1, 1),
    };

    private static Documento Adjunto(long inst, long persona, long tipoDoc) => new()
    {
        InstitucionId = inst, PersonaId = persona, TipoDocumentalId = tipoDoc, Nombre = "hoja.pdf",
        HuellaSha256 = new string('a', 64), ReferenciaObjeto = "ref-1", TamanoBytes = 10,
        Confidencialidad = NivelConfidencialidad.Normal, Fecha = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Registrar_con_adjunto_crea_una_fila_y_bitacora()
    {
        var (inst, persona, tipoDoc) = await Entorno("dir-1");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new DocumentoIngresoRepositorio(db);
        var reg = Registro(inst, persona);
        var adj = Adjunto(inst, persona, tipoDoc);
        await repo.RegistrarAsync(inst, reg, adj, 7);

        Assert.Equal(1, await db.Documentos.CountAsync());
        var fila = await db.DocumentosIngreso.AsNoTracking().SingleAsync();
        Assert.Equal(adj.Id, fila.DocumentoId);
        Assert.Equal(EstadoDocumentoIngreso.Registrado, fila.Estado);
        Assert.Equal(7, fila.RegistradoPor);
        var b = await db.Bitacora.AsNoTracking().SingleAsync(x => x.Accion == "documento_ingreso_alta");
        Assert.Equal("documento_ingreso", b.Entidad);
        Assert.Equal(fila.Id.ToString(), b.EntidadId);
    }

    [Fact]
    public async Task Registrar_sin_adjunto_deja_DocumentoId_null()
    {
        var (inst, persona, _) = await Entorno("dir-2");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new DocumentoIngresoRepositorio(db);
        await repo.RegistrarAsync(inst, Registro(inst, persona), null, 7);
        Assert.Null((await db.DocumentosIngreso.AsNoTracking().SingleAsync()).DocumentoId);
        Assert.Equal(0, await db.Documentos.CountAsync());
    }

    [Fact]
    public async Task Anular_marca_estado_y_motivo_y_segunda_vez_YaAnulado()
    {
        var (inst, persona, _) = await Entorno("dir-3");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new DocumentoIngresoRepositorio(db);
        var reg = Registro(inst, persona);
        await repo.RegistrarAsync(inst, reg, null, 7);

        Assert.Equal(ResultadoAnulacionIngreso.Anulado, await repo.AnularAsync(inst, reg.Id, "error", 8));
        var f = await db.DocumentosIngreso.AsNoTracking().SingleAsync();
        Assert.Equal(EstadoDocumentoIngreso.Anulado, f.Estado);
        Assert.Equal("error", f.MotivoAnulacion);
        Assert.Equal(8, f.AnuladoPor);
        Assert.NotNull(f.FechaAnulacion);
        Assert.Equal(1, await db.Bitacora.CountAsync(x => x.Accion == "documento_ingreso_anulado"));
        Assert.Equal(ResultadoAnulacionIngreso.YaAnulado, await repo.AnularAsync(inst, reg.Id, "otra", 8));
        Assert.Equal(ResultadoAnulacionIngreso.NoExiste, await repo.AnularAsync(inst, 999999, "x", 8));
    }

    [Fact]
    public async Task Listar_ordena_y_filtra_por_persona()
    {
        var (inst, persona, _) = await Entorno("dir-4");
        long otra;
        await using (var a = new DatosTenant(pg).Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "dir-4-2",
                Nombre = "Luis", PrimerApellido = "Mora", FechaIngreso = new DateOnly(2020, 1, 1),
                FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            a.Personas.Add(p);
            await a.SaveChangesAsync();
            otra = p.Id;
        }
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new DocumentoIngresoRepositorio(db);
        var r1 = Registro(inst, persona, TipoDocumentoIngreso.HojaDelincuencia);
        var r2 = Registro(inst, persona, TipoDocumentoIngreso.HojaDelincuencia);
        await repo.RegistrarAsync(inst, r1, null, 7);
        await Task.Delay(20);
        await repo.RegistrarAsync(inst, r2, null, 7);
        await repo.RegistrarAsync(inst, Registro(inst, otra), null, 7);

        var lista = await repo.ListarDePersonaAsync(inst, persona);
        Assert.Equal(2, lista.Count);
        Assert.Equal(r2.Id, lista[0].Id);
        Assert.NotNull(await repo.ObtenerAsync(inst, r1.Id));
        Assert.Null(await repo.ObtenerAsync(inst, 999999));
    }
}
