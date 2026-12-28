using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>
/// Inc 30 §6.1/§6.2/§6.6/§6.8: estructura organizacional de una clase (estado y titular calculados a un corte), historial de
/// titulares y endpoints de ausencia. HTTP real contra Postgres con el rol de la app (RLS real).
/// </summary>
public class EstructuraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Origen = new(2020, 1, 1);
    private static readonly DateOnly Ausencia = new(2025, 1, 1);

    private sealed record Mundo(DatosTenant D, long Inst, long Clase, HttpClient C);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    /// <summary>Institucion con una clase y un cliente con manual-puestos.ver + plazas.gestionar.</summary>
    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long clase;
        await using (var db = d.Admin())
        {
            var x = new ClasePuesto { InstitucionId = inst, Codigo = "CL-" + codigo, Nombre = "Profesional " + codigo };
            db.ClasesPuesto.Add(x);
            await db.SaveChangesAsync();
            clase = x.Id;
        }
        var u = await d.Usuario(inst, $"u@{codigo}.test", false, ("manual-puestos", "ver"), ("plazas", "gestionar"));
        return new Mundo(d, inst, clase, d.Cliente(u, inst));
    }

    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? padre)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = "Unidad " + codigo, PadreId = padre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> Plaza(DatosTenant d, long inst, string numero, long? clase, long? unidad = null,
        EstadoPlaza estado = EstadoPlaza.Activa)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "TC", UnidadId = unidad, Condicion = Condicion.Propiedad,
            ClaseDePuestoId = clase, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "est-" + cedula,
            Nombre = "Nom" + cedula, PrimerApellido = "Ape", SegundoApellido = "Seg", Estado = EstadoPersona.Activo,
            FechaIngreso = Origen, FechaBaseAntiguedad = Origen, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Sembrar(DatosTenant d, long inst, long persona, long plaza, DateOnly desde, DateOnly? hasta,
        Condicion condicion = Condicion.Propiedad, bool sustitucion = false, string? ap = null)
    {
        await using var db = d.Admin();
        var n = new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "TC", Condicion = condicion, PlazaId = plaza,
            VigenciaDesde = desde, VigenciaHasta = hasta, EsSustitucion = sustitucion, NumeroAccionPersonal = ap,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private static async Task<long> AusenciaDirecta(DatosTenant d, long inst, long plaza, long persona, DateOnly desde, DateOnly? hasta = null)
    {
        await using var db = d.Admin();
        var a = new AusenciaTitularPlaza
        {
            InstitucionId = inst, PlazaId = plaza, PersonaId = persona, Desde = desde, Hasta = hasta, Motivo = "Incapacidad",
            Observacion = "obs", FechaRegistro = DateTimeOffset.UtcNow,
        };
        db.AusenciasTitularPlaza.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    private static async Task<JsonElement> Estructura(HttpClient c, long clase, string? corte = null)
    {
        var r = await c.GetAsync($"/manual-puestos/clases/{clase}/estructura" + (corte is null ? "" : $"?corte={corte}"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement Fila(JsonElement estructura, long plaza) =>
        estructura.GetProperty("puestos").EnumerateArray().Single(f => f.GetProperty("plazaId").GetInt64() == plaza);

    private static bool EsNulo(JsonElement f, string prop) => f.GetProperty(prop).ValueKind == JsonValueKind.Null;

    // ------------------------------------------------------------------ Tabla de estados (§6.2)

    [Fact]
    public async Task plaza_sin_titular_es_vacante_en_propiedad()
    {
        var m = await Preparar("est-vac");
        var padre = await Unidad(m.D, m.Inst, "PAD", null);
        var hija = await Unidad(m.D, m.Inst, "HIJ", padre);
        var plaza = await Plaza(m.D, m.Inst, "V-1", m.Clase, hija);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-01-01"), plaza);

        Assert.Equal("VacanteEnPropiedad", f.GetProperty("estado").GetString());
        Assert.Equal("V-1 Profesional est-vac", f.GetProperty("puesto").GetString());
        Assert.True(EsNulo(f, "titular"));
        Assert.True(EsNulo(f, "condicionTitular"));
        Assert.True(EsNulo(f, "propietarioAusente"));
        Assert.True(EsNulo(f, "ausenciaActiva"));
        Assert.False(f.GetProperty("congelada").GetBoolean());
        Assert.Equal(hija, f.GetProperty("unidadId").GetInt64());
        Assert.Equal("Unidad HIJ", f.GetProperty("unidad").GetString());
        Assert.Equal(padre, f.GetProperty("dependenciaId").GetInt64());
        Assert.Equal("Unidad PAD", f.GetProperty("dependencia").GetString());
    }

    [Fact]
    public async Task unidad_raiz_o_sin_unidad_no_tiene_dependencia()
    {
        var m = await Preparar("est-dep");
        var raiz = await Unidad(m.D, m.Inst, "RAIZ", null);
        var conRaiz = await Plaza(m.D, m.Inst, "D-1", m.Clase, raiz);
        var sinUnidad = await Plaza(m.D, m.Inst, "D-2", m.Clase, null);

        var e = await Estructura(m.C, m.Clase, "2026-01-01");

        var a = Fila(e, conRaiz);
        Assert.Equal("Unidad RAIZ", a.GetProperty("unidad").GetString());
        Assert.True(EsNulo(a, "dependenciaId"));
        Assert.True(EsNulo(a, "dependencia"));
        var b = Fila(e, sinUnidad);
        Assert.True(EsNulo(b, "unidadId"));
        Assert.True(EsNulo(b, "unidad"));
        Assert.True(EsNulo(b, "dependencia"));
    }

    [Fact]
    public async Task titular_en_propiedad()
    {
        var m = await Preparar("est-prop");
        var plaza = await Plaza(m.D, m.Inst, "P-1", m.Clase);
        var p = await Persona(m.D, m.Inst, "prop");
        await Sembrar(m.D, m.Inst, p, plaza, Origen, null);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-01-01"), plaza);

        Assert.Equal("Propiedad", f.GetProperty("estado").GetString());
        Assert.Equal(p, f.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal("Nomprop Ape Seg", f.GetProperty("titular").GetProperty("nombre").GetString());
        Assert.Equal("Propiedad", f.GetProperty("condicionTitular").GetString());
        Assert.True(EsNulo(f, "propietarioAusente"));
    }

    [Fact]
    public async Task titular_interino_ordinario()
    {
        var m = await Preparar("est-int");
        var plaza = await Plaza(m.D, m.Inst, "I-1", m.Clase);
        var p = await Persona(m.D, m.Inst, "int");
        await Sembrar(m.D, m.Inst, p, plaza, Origen, null, Condicion.Interino);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-01-01"), plaza);

        Assert.Equal("Interino", f.GetProperty("estado").GetString());
        Assert.Equal(p, f.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal("Interino", f.GetProperty("condicionTitular").GetString());
        Assert.True(EsNulo(f, "propietarioAusente"));
    }

    [Fact]
    public async Task confianza_y_plazo_fijo_se_muestran_interino()
    {
        var m = await Preparar("est-conf");
        var pc = await Plaza(m.D, m.Inst, "CF-1", m.Clase);
        var pf = await Plaza(m.D, m.Inst, "CF-2", m.Clase);
        await Sembrar(m.D, m.Inst, await Persona(m.D, m.Inst, "cf1"), pc, Origen, null, Condicion.Confianza);
        await Sembrar(m.D, m.Inst, await Persona(m.D, m.Inst, "cf2"), pf, Origen, null, Condicion.PlazoFijo);

        var e = await Estructura(m.C, m.Clase, "2026-01-01");

        Assert.Equal("Interino", Fila(e, pc).GetProperty("estado").GetString());
        Assert.Equal("Confianza", Fila(e, pc).GetProperty("condicionTitular").GetString());
        Assert.Equal("Interino", Fila(e, pf).GetProperty("estado").GetString());
        Assert.Equal("PlazoFijo", Fila(e, pf).GetProperty("condicionTitular").GetString());
    }

    [Fact]
    public async Task propietario_ausente_sin_sustituto_es_vacante_interina()
    {
        var m = await Preparar("est-vint");
        var plaza = await Plaza(m.D, m.Inst, "VI-1", m.Clase);
        var p = await Persona(m.D, m.Inst, "vi");
        await Sembrar(m.D, m.Inst, p, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, p, Ausencia);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-02-01"), plaza);

        Assert.Equal("VacanteInterina", f.GetProperty("estado").GetString());
        Assert.True(EsNulo(f, "titular"));
        Assert.True(EsNulo(f, "condicionTitular"));
        Assert.Equal(p, f.GetProperty("propietarioAusente").GetProperty("id").GetInt64());
        var a = f.GetProperty("ausenciaActiva");
        Assert.Equal(aus, a.GetProperty("id").GetInt64());
        Assert.Equal("2025-01-01", a.GetProperty("desde").GetString());
        Assert.True(EsNulo(a, "hasta"));
        Assert.Equal("Incapacidad", a.GetProperty("motivo").GetString());
        Assert.Equal("obs", a.GetProperty("observacion").GetString());
    }

    [Fact]
    public async Task con_sustituto_es_interino_y_muestra_propietario_ausente()
    {
        var m = await Preparar("est-sus");
        var plaza = await Plaza(m.D, m.Inst, "S-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "sp");
        var sus = await Persona(m.D, m.Inst, "ss");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        await Sembrar(m.D, m.Inst, sus, plaza, new DateOnly(2025, 2, 1), null, Condicion.Interino, sustitucion: true);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-01-01"), plaza);

        Assert.Equal("Interino", f.GetProperty("estado").GetString());
        Assert.Equal(sus, f.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal("Interino", f.GetProperty("condicionTitular").GetString());
        Assert.Equal(prop, f.GetProperty("propietarioAusente").GetProperty("id").GetInt64());
        Assert.False(EsNulo(f, "ausenciaActiva"));
    }

    [Fact]
    public async Task sustituto_sin_ordinario_es_interino_sin_propietario_ausente()
    {
        // el propietario ceso con el sustituto vigente (§12.3): Interino, sin propietario que mostrar
        var m = await Preparar("est-susord");
        var plaza = await Plaza(m.D, m.Inst, "SO-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "sop");
        var sus = await Persona(m.D, m.Inst, "sos");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, new DateOnly(2025, 6, 1));
        await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        await Sembrar(m.D, m.Inst, sus, plaza, new DateOnly(2025, 2, 1), null, Condicion.Interino, sustitucion: true);

        var f = Fila(await Estructura(m.C, m.Clase, "2026-01-01"), plaza);

        Assert.Equal("Interino", f.GetProperty("estado").GetString());
        Assert.Equal(sus, f.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.True(EsNulo(f, "propietarioAusente"));
        Assert.True(EsNulo(f, "ausenciaActiva"));
    }

    // ------------------------------------------------------------------ Transiciones (§6.8)

    [Fact]
    public async Task transiciones_por_acciones_de_personal()
    {
        var m = await Preparar("est-trans");
        var plaza = await Plaza(m.D, m.Inst, "T-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "tp");
        var interino = await Persona(m.D, m.Inst, "ti");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        async Task<JsonElement> Ver(string corte) => Fila(await Estructura(m.C, m.Clase, corte), plaza);

        Assert.Equal("Propiedad", (await Ver("2024-12-01")).GetProperty("estado").GetString());

        // Se registra la ausencia del propietario -> Vacante interina
        var reg = await m.C.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias",
            new { desde = "2025-01-01", motivo = "Incapacidad", observacion = (string?)null });
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        var ausenciaId = (await reg.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal("VacanteInterina", (await Ver("2025-01-15")).GetProperty("estado").GetString());

        // Se nombra un interino sobre la plaza con ausencia -> Interino
        await using (var db = App(m.Inst))
        {
            var (r, n) = await new NombramientoRepositorio(db).CrearAsync(m.Inst, null, new Nombramiento
            {
                PersonaId = interino, Puesto = "P", Clase = "C", Jornada = "TC", Condicion = Condicion.Interino, PlazaId = plaza,
                VigenciaDesde = new DateOnly(2025, 2, 1),
            });
            Assert.Equal(ResultadoNombramiento.Creado, r);
            Assert.True(n!.EsSustitucion);
        }
        var conSustituto = await Ver("2025-03-01");
        Assert.Equal("Interino", conSustituto.GetProperty("estado").GetString());
        Assert.Equal(interino, conSustituto.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal(prop, conSustituto.GetProperty("propietarioAusente").GetProperty("id").GetInt64());

        // Cesa el sustituto, la ausencia sigue -> Vacante interina
        await using (var db = App(m.Inst))
            Assert.Equal(ResultadoCese.Cesada,
                (await new NombramientoRepositorio(db).CesarAsync(m.Inst, null, interino, "Fin", new DateOnly(2025, 4, 1), null)).Resultado);
        Assert.Equal("VacanteInterina", (await Ver("2025-04-02")).GetProperty("estado").GetString());
        Assert.Equal("Interino", (await Ver("2025-03-01")).GetProperty("estado").GetString()); // la historia no cambia

        // Reintegro del propietario -> Propiedad
        var rei = await m.C.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/{ausenciaId}/reintegro", new { fecha = "2025-04-10" });
        Assert.Equal(HttpStatusCode.NoContent, rei.StatusCode);
        // la fecha del reintegro es el primer dia de regreso: ese dia ya es Propiedad; el anterior sigue ausente
        Assert.Equal("Propiedad", (await Ver("2025-04-10")).GetProperty("estado").GetString());
        Assert.Equal("VacanteInterina", (await Ver("2025-04-09")).GetProperty("estado").GetString());

        // Cese o traslado del propietario -> Vacante en propiedad
        await using (var db = App(m.Inst))
            Assert.Equal(ResultadoCese.Cesada,
                (await new NombramientoRepositorio(db).CesarAsync(m.Inst, null, prop, "Renuncia", new DateOnly(2025, 6, 1), null)).Resultado);
        var vacante = await Ver("2025-06-02");
        Assert.Equal("VacanteEnPropiedad", vacante.GetProperty("estado").GetString());
        Assert.True(EsNulo(vacante, "titular"));
        Assert.Equal("Propiedad", (await Ver("2025-05-01")).GetProperty("estado").GetString());

        // Cese o traslado de un interino ordinario -> Vacante en propiedad
        var otraPlaza = await Plaza(m.D, m.Inst, "T-2", m.Clase);
        var ordinario = await Persona(m.D, m.Inst, "to");
        await Sembrar(m.D, m.Inst, ordinario, otraPlaza, Origen, null, Condicion.Interino);
        Assert.Equal("Interino", Fila(await Estructura(m.C, m.Clase, "2026-01-01"), otraPlaza).GetProperty("estado").GetString());
        await using (var db = App(m.Inst))
            Assert.Equal(ResultadoCese.Cesada,
                (await new NombramientoRepositorio(db).CesarAsync(m.Inst, null, ordinario, "Fin", new DateOnly(2026, 2, 1), null)).Resultado);
        Assert.Equal("VacanteEnPropiedad", Fila(await Estructura(m.C, m.Clase, "2026-02-02"), otraPlaza).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task corte_en_el_pasado_devuelve_el_estado_de_esa_fecha()
    {
        var m = await Preparar("est-corte");
        var plaza = await Plaza(m.D, m.Inst, "K-1", m.Clase);
        var viejo = await Persona(m.D, m.Inst, "kv");
        var nuevo = await Persona(m.D, m.Inst, "kn");
        await Sembrar(m.D, m.Inst, viejo, plaza, Origen, new DateOnly(2023, 1, 1), Condicion.Interino);
        await Sembrar(m.D, m.Inst, nuevo, plaza, new DateOnly(2023, 1, 1), null);

        var pasado = Fila(await Estructura(m.C, m.Clase, "2022-06-01"), plaza);
        var frontera = Fila(await Estructura(m.C, m.Clase, "2023-01-01"), plaza); // [desde, hasta): el 2023-01-01 ya es el nuevo
        var antes = Fila(await Estructura(m.C, m.Clase, "2019-12-31"), plaza);
        var hoy = Fila(await Estructura(m.C, m.Clase), plaza); // sin corte: hoy

        Assert.Equal("Interino", pasado.GetProperty("estado").GetString());
        Assert.Equal(viejo, pasado.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal(nuevo, frontera.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.Equal("VacanteEnPropiedad", antes.GetProperty("estado").GetString());
        Assert.Equal("Propiedad", hoy.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura?corte=ayer")).StatusCode);
    }

    [Fact]
    public async Task ausencia_cerrada_o_futura_no_cuenta_en_el_corte()
    {
        var m = await Preparar("est-aus");
        var plaza = await Plaza(m.D, m.Inst, "A-1", m.Clase);
        var p = await Persona(m.D, m.Inst, "au");
        await Sembrar(m.D, m.Inst, p, plaza, Origen, null);
        await AusenciaDirecta(m.D, m.Inst, plaza, p, new DateOnly(2025, 1, 1), new DateOnly(2025, 3, 1));

        Assert.Equal("Propiedad", Fila(await Estructura(m.C, m.Clase, "2024-12-31"), plaza).GetProperty("estado").GetString());
        Assert.Equal("VacanteInterina", Fila(await Estructura(m.C, m.Clase, "2025-03-01"), plaza).GetProperty("estado").GetString());
        Assert.Equal("Propiedad", Fila(await Estructura(m.C, m.Clase, "2025-03-02"), plaza).GetProperty("estado").GetString());
    }

    // ------------------------------------------------------------------ Filas y conteos

    [Fact]
    public async Task plazas_eliminadas_no_aparecen_y_congeladas_van_marcadas()
    {
        var m = await Preparar("est-elim");
        var activa = await Plaza(m.D, m.Inst, "E-1", m.Clase);
        var congelada = await Plaza(m.D, m.Inst, "E-2", m.Clase, estado: EstadoPlaza.Congelada);
        var eliminada = await Plaza(m.D, m.Inst, "E-3", m.Clase, estado: EstadoPlaza.Eliminada);

        var e = await Estructura(m.C, m.Clase, "2026-01-01");

        var ids = e.GetProperty("puestos").EnumerateArray().Select(f => f.GetProperty("plazaId").GetInt64()).ToList();
        Assert.Contains(activa, ids);
        Assert.Contains(congelada, ids);
        Assert.DoesNotContain(eliminada, ids);
        Assert.True(Fila(e, congelada).GetProperty("congelada").GetBoolean());
        Assert.False(Fila(e, activa).GetProperty("congelada").GetBoolean());
    }

    [Fact]
    public async Task cuenta_plazas_sin_clase()
    {
        var m = await Preparar("est-sinclase");
        await Plaza(m.D, m.Inst, "SC-1", null);
        await Plaza(m.D, m.Inst, "SC-2", null);
        await Plaza(m.D, m.Inst, "SC-3", null, estado: EstadoPlaza.Eliminada);
        await Plaza(m.D, m.Inst, "SC-4", m.Clase);

        var e = await Estructura(m.C, m.Clase, "2026-01-01");

        Assert.Equal(2, e.GetProperty("plazasSinClase").GetInt32());
        Assert.Single(e.GetProperty("puestos").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.GetAsync("/manual-puestos/clases/999999999/estructura")).StatusCode);
    }

    [Fact]
    public async Task clase_con_muchas_plazas_responde_completa()
    {
        var m = await Preparar("est-muchas");
        for (var i = 0; i < 40; i++)
        {
            var plaza = await Plaza(m.D, m.Inst, "M-" + i, m.Clase);
            if (i % 2 == 0) await Sembrar(m.D, m.Inst, await Persona(m.D, m.Inst, "m" + i), plaza, Origen, null);
        }

        var e = await Estructura(m.C, m.Clase, "2026-01-01");

        var filas = e.GetProperty("puestos").EnumerateArray().ToList();
        Assert.Equal(40, filas.Count);
        Assert.Equal(20, filas.Count(f => f.GetProperty("estado").GetString() == "Propiedad"));
    }

    // ------------------------------------------------------------------ Historial de titulares (§6.6)

    [Fact]
    public async Task titulares_lista_todos_los_nombramientos_con_su_accion()
    {
        var m = await Preparar("est-tit");
        var plaza = await Plaza(m.D, m.Inst, "H-1", m.Clase);
        var viejo = await Persona(m.D, m.Inst, "hv");
        var actual = await Persona(m.D, m.Inst, "ha");
        var sust = await Persona(m.D, m.Inst, "hs");
        var nViejo = await Sembrar(m.D, m.Inst, viejo, plaza, Origen, new DateOnly(2022, 1, 1), Condicion.Interino);
        var nActual = await Sembrar(m.D, m.Inst, actual, plaza, new DateOnly(2022, 1, 1), null, ap: "AP-2022-9");
        await AusenciaDirecta(m.D, m.Inst, plaza, actual, Ausencia);
        var nSust = await Sembrar(m.D, m.Inst, sust, plaza, new DateOnly(2025, 2, 1), null, Condicion.Interino, sustitucion: true);

        long solicitudId;
        await using (var db = m.D.Admin())
        {
            var tipoAprob = new TipoAprobacion { InstitucionId = m.Inst, Nombre = "Cadena est-tit" };
            db.TiposAprobacion.Add(tipoAprob);
            await db.SaveChangesAsync();
            var tipo = new TipoAccionPersonal
            {
                InstitucionId = m.Inst, Nombre = "Nombramiento interino", Codigo = "NI", Clase = ClaseMovimiento.Reasignacion,
                TipoAprobacionId = tipoAprob.Id,
            };
            db.TiposAccionPersonal.Add(tipo);
            await db.SaveChangesAsync();
            var sol = new SolicitudAccionPersonal
            {
                InstitucionId = m.Inst, PersonaId = sust, TipoAccionPersonalId = tipo.Id, Puesto = "P", Clase = "C", Jornada = "TC",
                Condicion = Condicion.Interino, FechaEfectiva = new DateOnly(2025, 2, 1), Justificacion = "Cubre incapacidad",
                Estado = EstadoSolicitudAccion.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
                NombramientoResultanteId = nSust,
            };
            db.SolicitudesAccionPersonal.Add(sol);
            await db.SaveChangesAsync();
            solicitudId = sol.Id;
        }

        var r = await m.C.GetAsync($"/manual-puestos/puestos/{plaza}/titulares");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var lista = (await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();

        Assert.Equal([nSust, nActual, nViejo], lista.Select(x => x.GetProperty("nombramientoId").GetInt64()).ToArray()); // mas reciente primero
        var s = lista[0];
        Assert.True(s.GetProperty("sustitucion").GetBoolean());
        Assert.Equal("Interino", s.GetProperty("condicion").GetString());
        Assert.Equal(sust, s.GetProperty("persona").GetProperty("id").GetInt64());
        Assert.Equal(solicitudId, s.GetProperty("solicitudId").GetInt64());
        Assert.Equal("Nombramiento interino", s.GetProperty("tipoMovimiento").GetString());
        Assert.Equal("Cubre incapacidad", s.GetProperty("observacion").GetString());
        Assert.Equal("2025-02-01", s.GetProperty("desde").GetString());
        Assert.True(EsNulo(s, "hasta"));
        var a = lista[1];
        Assert.False(a.GetProperty("sustitucion").GetBoolean());
        Assert.Equal("AP-2022-9", a.GetProperty("numeroAccionPersonal").GetString());
        Assert.True(EsNulo(a, "solicitudId"));
        Assert.True(EsNulo(a, "tipoMovimiento"));
        Assert.True(EsNulo(a, "observacion"));
        Assert.Equal("2022-01-01", lista[2].GetProperty("hasta").GetString());
    }

    // ------------------------------------------------------------------ Aislamiento y permisos

    [Fact]
    public async Task otra_institucion_recibe_404()
    {
        var a = await Preparar("est-rls-a");
        var b = await Preparar("est-rls-b");
        var plazaA = await Plaza(a.D, a.Inst, "RA-1", a.Clase);
        await Sembrar(a.D, a.Inst, await Persona(a.D, a.Inst, "ra"), plazaA, Origen, null);

        Assert.Equal(HttpStatusCode.NotFound, (await b.C.GetAsync($"/manual-puestos/clases/{a.Clase}/estructura")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.C.GetAsync($"/manual-puestos/puestos/{plazaA}/titulares")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.C.PostAsJsonAsync($"/manual-puestos/puestos/{plazaA}/ausencias",
            new { desde = "2025-01-01", motivo = "x" })).StatusCode);
        // la propia institucion sigue viendo su plaza
        Assert.Equal(HttpStatusCode.OK, (await a.C.GetAsync($"/manual-puestos/puestos/{plazaA}/titulares")).StatusCode);
    }

    [Fact]
    public async Task sin_permiso_ver_403()
    {
        var m = await Preparar("est-403");
        var plaza = await Plaza(m.D, m.Inst, "F-1", m.Clase);
        var sinNada = m.D.Cliente(await m.D.Usuario(m.Inst, "nada@est-403.test"), m.Inst);
        var soPlazas = m.D.Cliente(await m.D.Usuario(m.Inst, "pl@est-403.test", false, ("plazas", "gestionar")), m.Inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await sinNada.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinNada.GetAsync($"/manual-puestos/puestos/{plaza}/titulares")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soPlazas.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura")).StatusCode);
    }

    [Fact]
    public async Task ausencia_sin_plazas_gestionar_403()
    {
        var m = await Preparar("est-403b");
        var plaza = await Plaza(m.D, m.Inst, "G-1", m.Clase);
        // manual-puestos.gestionar NO basta: el permiso que rige la ocupacion es plazas.gestionar
        var gestorManual = m.D.Cliente(await m.D.Usuario(m.Inst, "gm@est-403b.test", false,
            ("manual-puestos", "ver"), ("manual-puestos", "gestionar")), m.Inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await gestorManual.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias",
            new { desde = "2025-01-01", motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await gestorManual.PutAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/1",
            new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await gestorManual.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/1/reintegro",
            new { fecha = "2025-01-01" })).StatusCode);
    }

    [Fact]
    public async Task con_solo_ver_no_puede_registrar_ausencia()
    {
        var m = await Preparar("est-solover");
        var plaza = await Plaza(m.D, m.Inst, "SV-1", m.Clase);
        await Sembrar(m.D, m.Inst, await Persona(m.D, m.Inst, "sv"), plaza, Origen, null);
        var soloVer = m.D.Cliente(await m.D.Usuario(m.Inst, "sv@est-solover.test", false, ("manual-puestos", "ver")), m.Inst);

        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias",
            new { desde = "2025-01-01", motivo = "x" })).StatusCode);
        await using var db = m.D.Admin();
        Assert.False(await db.AusenciasTitularPlaza.AnyAsync(a => a.PlazaId == plaza));
    }

    // ------------------------------------------------------------------ Endpoints de ausencia: validacion y mapeo

    [Fact]
    public async Task ausencia_validacion_y_mapeo_de_resultados()
    {
        var m = await Preparar("est-aumap");
        var plaza = await Plaza(m.D, m.Inst, "AM-1", m.Clase);
        var sinClase = await Plaza(m.D, m.Inst, "AM-2", null);
        var prop = await Persona(m.D, m.Inst, "am");
        string Ruta(long p, string sub = "") => $"/manual-puestos/puestos/{p}/ausencias{sub}";

        // plaza inexistente o sin clase: 404
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PostAsJsonAsync(Ruta(999999999), new { desde = "2025-01-01", motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PostAsJsonAsync(Ruta(sinClase), new { desde = "2025-01-01", motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.GetAsync($"/manual-puestos/puestos/{sinClase}/titulares")).StatusCode);

        // cuerpo invalido: 400 (motivo vacio/largo, observacion larga, sin fecha)
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza), new { desde = "2025-01-01", motivo = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza), new { desde = "2025-01-01", motivo = new string('m', 121) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza),
            new { desde = "2025-01-01", motivo = "ok", observacion = new string('o', 1001) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza), new { motivo = "ok" })).StatusCode);

        // sin titular en propiedad: 409 con mensaje
        var sinTitular = await m.C.PostAsJsonAsync(Ruta(plaza), new { desde = "2025-01-01", motivo = "Incapacidad" });
        Assert.Equal(HttpStatusCode.Conflict, sinTitular.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace((await sinTitular.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mensaje").GetString()));

        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var ok = await m.C.PostAsJsonAsync(Ruta(plaza), new { desde = "2025-01-01", motivo = "  Incapacidad  ", observacion = "caso 1" });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var creada = await ok.Content.ReadFromJsonAsync<JsonElement>();
        var id = creada.GetProperty("id").GetInt64();
        Assert.Equal("Incapacidad", creada.GetProperty("motivo").GetString());
        Assert.Equal("2025-01-01", creada.GetProperty("desde").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await m.C.PostAsJsonAsync(Ruta(plaza), new { desde = "2025-03-01", motivo = "Otra" })).StatusCode);

        // editar
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PutAsJsonAsync(Ruta(plaza, "/" + id), new { motivo = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PutAsJsonAsync(Ruta(plaza, "/999999999"), new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await m.C.PutAsJsonAsync(Ruta(plaza, "/" + id), new { motivo = "Permiso", observacion = (string?)null })).StatusCode);
        await using (var db = m.D.Admin())
        {
            var a = await db.AusenciasTitularPlaza.SingleAsync(x => x.Id == id);
            Assert.Equal("Permiso", a.Motivo);
            Assert.Null(a.Observacion);
        }

        // reintegro: regreso no posterior al inicio -> 400; inexistente -> 404; ok -> 204; ya cerrada -> 409 (editar tambien)
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza, $"/{id}/reintegro"), new { fecha = "2024-12-31" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza, $"/{id}/reintegro"), new { fecha = "2025-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.C.PostAsJsonAsync(Ruta(plaza, $"/{id}/reintegro"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PostAsJsonAsync(Ruta(plaza, "/999999999/reintegro"), new { fecha = "2025-02-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await m.C.PostAsJsonAsync(Ruta(plaza, $"/{id}/reintegro"), new { fecha = "2025-02-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.C.PostAsJsonAsync(Ruta(plaza, $"/{id}/reintegro"), new { fecha = "2025-02-02" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.C.PutAsJsonAsync(Ruta(plaza, "/" + id), new { motivo = "tarde" })).StatusCode);
    }

    [Fact]
    public async Task reintegro_con_sustituto_vigente_es_409_con_mensaje()
    {
        var m = await Preparar("est-reisus");
        var plaza = await Plaza(m.D, m.Inst, "RS-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "rsp");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        await Sembrar(m.D, m.Inst, await Persona(m.D, m.Inst, "rss"), plaza, new DateOnly(2025, 2, 1), null, Condicion.Interino, sustitucion: true);

        var r = await m.C.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/{aus}/reintegro", new { fecha = "2025-06-01" });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("sustituto", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mensaje").GetString(),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Hoy en Costa Rica (UTC-6), la misma fecha que usa el endpoint sin corte.</summary>
    private static DateOnly HoyCR() => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);

    [Fact]
    public async Task reintegro_con_fecha_de_hoy_deja_la_plaza_en_propiedad_hoy()
    {
        var m = await Preparar("est-reihoy");
        var plaza = await Plaza(m.D, m.Inst, "RH-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "rh");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        var hoy = HoyCR();

        Assert.Equal(HttpStatusCode.NoContent, (await m.C.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/{aus}/reintegro",
            new { fecha = hoy.ToString("yyyy-MM-dd") })).StatusCode);

        var f = Fila(await Estructura(m.C, m.Clase), plaza);
        Assert.Equal("Propiedad", f.GetProperty("estado").GetString());
        Assert.Equal(prop, f.GetProperty("titular").GetProperty("id").GetInt64());
        Assert.True(EsNulo(f, "ausenciaActiva"));
        await using var adm = m.D.Admin();
        Assert.Equal(hoy.AddDays(-1), (await adm.AusenciasTitularPlaza.SingleAsync(a => a.Id == aus)).Hasta);
    }

    [Fact]
    public async Task reintegro_futuro_mantiene_la_ausencia_activa_con_hasta()
    {
        var m = await Preparar("est-reifut");
        var plaza = await Plaza(m.D, m.Inst, "RF-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "rf");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        var regreso = HoyCR().AddDays(10);

        Assert.Equal(HttpStatusCode.NoContent, (await m.C.PostAsJsonAsync($"/manual-puestos/puestos/{plaza}/ausencias/{aus}/reintegro",
            new { fecha = regreso.ToString("yyyy-MM-dd") })).StatusCode);

        var f = Fila(await Estructura(m.C, m.Clase), plaza);
        Assert.Equal("VacanteInterina", f.GetProperty("estado").GetString());
        var a = f.GetProperty("ausenciaActiva");
        Assert.Equal(aus, a.GetProperty("id").GetInt64());
        Assert.Equal(regreso.AddDays(-1).ToString("yyyy-MM-dd"), a.GetProperty("hasta").GetString());
        // el dia de regreso ya es Propiedad
        Assert.Equal("Propiedad", Fila(await Estructura(m.C, m.Clase, regreso.ToString("yyyy-MM-dd")), plaza).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task motivo_de_ausencia_solo_para_plazas_gestionar()
    {
        var m = await Preparar("est-motres");
        var plaza = await Plaza(m.D, m.Inst, "MR-1", m.Clase);
        var prop = await Persona(m.D, m.Inst, "mr");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        var soloVer = m.D.Cliente(await m.D.Usuario(m.Inst, "sv@est-motres.test", false, ("manual-puestos", "ver")), m.Inst);
        var especifico = $"/manual-puestos/puestos/{plaza}/especifico";

        // con plazas.gestionar: motivo y observacion visibles en la estructura y en el especifico
        var conPermiso = Fila(await Estructura(m.C, m.Clase), plaza).GetProperty("ausenciaActiva");
        Assert.Equal("Incapacidad", conPermiso.GetProperty("motivo").GetString());
        Assert.Equal("obs", conPermiso.GetProperty("observacion").GetString());
        var detCon = await (await m.C.GetAsync(especifico)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Incapacidad", detCon.GetProperty("puesto").GetProperty("ausenciaActiva").GetProperty("motivo").GetString());

        // solo manual-puestos.ver: id, desde y hasta si; motivo y observacion nulos
        var sinPermiso = Fila(await Estructura(soloVer, m.Clase), plaza).GetProperty("ausenciaActiva");
        Assert.Equal(aus, sinPermiso.GetProperty("id").GetInt64());
        Assert.Equal("2025-01-01", sinPermiso.GetProperty("desde").GetString());
        Assert.True(EsNulo(sinPermiso, "hasta"));
        Assert.True(EsNulo(sinPermiso, "motivo"));
        Assert.True(EsNulo(sinPermiso, "observacion"));
        var rDet = await soloVer.GetAsync(especifico);
        Assert.Equal(HttpStatusCode.OK, rDet.StatusCode);
        var aDet = (await rDet.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("puesto").GetProperty("ausenciaActiva");
        Assert.Equal(aus, aDet.GetProperty("id").GetInt64());
        Assert.True(EsNulo(aDet, "motivo"));
        Assert.True(EsNulo(aDet, "observacion"));
    }

    [Fact]
    public async Task rutas_de_ausencia_en_plaza_eliminada_son_404()
    {
        var m = await Preparar("est-auselim");
        var plaza = await Plaza(m.D, m.Inst, "AE-1", m.Clase, estado: EstadoPlaza.Eliminada);
        var prop = await Persona(m.D, m.Inst, "ae");
        await Sembrar(m.D, m.Inst, prop, plaza, Origen, null);
        var aus = await AusenciaDirecta(m.D, m.Inst, plaza, prop, Ausencia);
        var ruta = $"/manual-puestos/puestos/{plaza}/ausencias";

        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PostAsJsonAsync(ruta, new { desde = "2025-06-01", motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PutAsJsonAsync($"{ruta}/{aus}", new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.C.PostAsJsonAsync($"{ruta}/{aus}/reintegro", new { fecha = "2025-06-01" })).StatusCode);
        await using var adm = m.D.Admin();
        var a = await adm.AusenciasTitularPlaza.SingleAsync(x => x.Id == aus);
        Assert.Null(a.Hasta);
        Assert.Equal("Incapacidad", a.Motivo);
    }

    [Fact]
    public async Task estructura_indica_manual_finalizado()
    {
        var m = await Preparar("est-mfin");
        var plaza = await Plaza(m.D, m.Inst, "MF-1", m.Clase);
        var otra = await Plaza(m.D, m.Inst, "MF-2", m.Clase);
        var g = await m.D.Usuario(m.Inst, "g@est-mfin.test", false, ("manual-puestos", "ver"), ("manual-puestos", "gestionar"));
        var gestor = m.D.Cliente(g, m.Inst);
        var url = $"/manual-puestos/puestos/{plaza}/especifico";

        var e0 = await Estructura(m.C, m.Clase);
        Assert.False(Fila(e0, plaza).GetProperty("manualFinalizado").GetBoolean());
        Assert.False(Fila(e0, otra).GetProperty("manualFinalizado").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PostAsync(url + "/finalizar", null)).StatusCode);
        var e1 = await Estructura(m.C, m.Clase);
        Assert.True(Fila(e1, plaza).GetProperty("manualFinalizado").GetBoolean());
        Assert.False(Fila(e1, otra).GetProperty("manualFinalizado").GetBoolean());
        var det = await (await m.C.GetAsync(url)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(det.GetProperty("puesto").GetProperty("manualFinalizado").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PostAsync(url + "/reabrir", null)).StatusCode);
        Assert.False(Fila(await Estructura(m.C, m.Clase), plaza).GetProperty("manualFinalizado").GetBoolean());
    }
}
