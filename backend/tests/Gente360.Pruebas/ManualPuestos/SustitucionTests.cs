using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>
/// Inc 30 §6.3/§6.4/§12: cobertura interina de una plaza cuyo titular en propiedad esta ausente. Repositorios reales contra
/// Postgres con el rol de la app (RLS real); las acciones de personal se aplican por el camino publico de aprobacion.
/// </summary>
public class SustitucionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Origen = new(2020, 1, 1);
    private static readonly DateOnly InicioAusencia = new(2025, 1, 1);
    private static readonly DateOnly InicioSustituto = new(2025, 2, 1);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private static async Task<long> Plaza(DatosTenant d, long inst, string numero, long? unidad = null, string clase = "C", string jornada = "TC")
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidad, Condicion = Condicion.Propiedad,
            Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula, long? unidad = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "sus-" + cedula,
            Nombre = "N" + cedula, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = Origen, FechaBaseAntiguedad = Origen, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Siembra directa (sin reglas) de un nombramiento sobre la plaza.</summary>
    private static async Task<long> Sembrar(DatosTenant d, long inst, long persona, long plaza, DateOnly desde, DateOnly? hasta,
        Condicion condicion = Condicion.Propiedad, bool sustitucion = false, long? unidad = null, string clase = "C", string jornada = "TC")
    {
        await using var db = d.Admin();
        var n = new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = clase, Jornada = jornada, UnidadId = unidad, Condicion = condicion,
            PlazaId = plaza, VigenciaDesde = desde, VigenciaHasta = hasta, EsSustitucion = sustitucion, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    /// <summary>Alta por el repositorio real (aplica la regla de sustitucion).</summary>
    private async Task<(ResultadoNombramiento, Nombramiento?)> Crear(long inst, long persona, long plaza, DateOnly desde, Condicion condicion,
        DateOnly? hasta = null)
    {
        await using var db = App(inst);
        return await new NombramientoRepositorio(db).CrearAsync(inst, null, new Nombramiento
        {
            PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "TC", Condicion = condicion, PlazaId = plaza, VigenciaDesde = desde,
            VigenciaHasta = hasta,
        });
    }

    [Fact]
    public async Task sustituto_retroactivo_en_ausencia_cerrada_no_queda_abierto()
    {
        // ausencia 2025-01-01 .. 2025-05-31 (inclusive): el titular regresa el 2025-06-01, ya cerrada sin sustituto
        var m = await PlazaConAusencia("sus-retro");
        var reintegro = new DateOnly(2025, 6, 1);
        await using (var db = App(m.Inst))
            Assert.Equal(ResultadoAusencia.Ok, await new AusenciaTitular(db).ReintegrarAsync(m.Inst, null, m.Plaza, m.Ausencia, reintegro));
        var interino = await Persona(m.D, m.Inst, "sre-int");
        var inicio = new DateOnly(2025, 3, 1);

        // abierto o terminando despues del reintegro: no puede sobrevivir a la ausencia que lo respalda
        Assert.Equal(ResultadoNombramiento.SustitutoExcedeAusencia, (await Crear(m.Inst, interino, m.Plaza, inicio, Condicion.Interino)).Item1);
        Assert.Equal(ResultadoNombramiento.SustitutoExcedeAusencia,
            (await Crear(m.Inst, interino, m.Plaza, inicio, Condicion.Interino, reintegro.AddDays(1))).Item1);
        await using (var adm = m.D.Admin())
            Assert.False(await adm.Nombramientos.AnyAsync(n => n.PersonaId == interino));

        // terminando a mas tardar el dia de regreso (vigencia semiabierta: trabaja hasta el ultimo dia ausente, la misma
        // frontera que exige ReintegrarAsync): se acepta como sustitucion
        var (r, creado) = await Crear(m.Inst, interino, m.Plaza, inicio, Condicion.Interino, reintegro);
        Assert.Equal(ResultadoNombramiento.Creado, r);
        Assert.True(creado!.EsSustitucion);
        Assert.Equal(reintegro, creado.VigenciaHasta);
    }

    private async Task<(ResultadoAusencia, AusenciaTitularPlaza?)> Registrar(long inst, long plaza, DateOnly desde, string motivo = "Incapacidad")
    {
        await using var db = App(inst);
        return await new AusenciaTitular(db).RegistrarAsync(inst, null, plaza, desde, motivo, null);
    }

    /// <summary>Plaza con titular en propiedad (desde 2020) y ausencia abierta desde 2025-01-01.</summary>
    private async Task<(DatosTenant D, long Inst, long Plaza, long Titular, long Ausencia)> PlazaConAusencia(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var plaza = await Plaza(d, inst, codigo + "-P");
        var titular = await Persona(d, inst, codigo + "-tit");
        await Sembrar(d, inst, titular, plaza, Origen, null);
        var (r, ausencia) = await Registrar(inst, plaza, InicioAusencia);
        Assert.Equal(ResultadoAusencia.Ok, r);
        return (d, inst, plaza, titular, ausencia!.Id);
    }

    // ------------------------------------------------------------------ Alta directa (NombramientoRepositorio)

    [Fact]
    public async Task sin_ausencia_la_plaza_ocupada_sigue_rechazando()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sus-noaus");
        var plaza = await Plaza(d, inst, "SN-1");
        var titular = await Persona(d, inst, "sn-tit");
        await Sembrar(d, inst, titular, plaza, Origen, null);
        var otro = await Persona(d, inst, "sn-otro");

        var (r, _) = await Crear(inst, otro, plaza, InicioSustituto, Condicion.Interino);

        Assert.Equal(ResultadoNombramiento.PlazaOcupada, r);
        await using var db = d.Admin();
        Assert.False(await db.Nombramientos.AnyAsync(n => n.PersonaId == otro));
    }

    [Fact]
    public async Task con_ausencia_un_interino_entra_como_sustitucion()
    {
        var m = await PlazaConAusencia("sus-int");
        var interino = await Persona(m.D, m.Inst, "si-int");

        var (r, creado) = await Crear(m.Inst, interino, m.Plaza, InicioSustituto, Condicion.Interino);

        Assert.Equal(ResultadoNombramiento.Creado, r);
        await using var db = m.D.Admin();
        var guardado = await db.Nombramientos.SingleAsync(n => n.Id == creado!.Id);
        Assert.True(guardado.EsSustitucion);
        Assert.Equal(m.Plaza, guardado.PlazaId);
        // el titular sigue con su nombramiento ordinario abierto
        Assert.True(await db.Nombramientos.AnyAsync(n => n.PersonaId == m.Titular && n.VigenciaHasta == null && !n.EsSustitucion));
    }

    [Fact]
    public async Task con_ausencia_un_no_interino_se_rechaza()
    {
        var m = await PlazaConAusencia("sus-noint");
        var otro = await Persona(m.D, m.Inst, "sni-otro");

        var (r, _) = await Crear(m.Inst, otro, m.Plaza, InicioSustituto, Condicion.Propiedad);

        Assert.Equal(ResultadoNombramiento.SustitutoNoInterino, r);
        await using var db = m.D.Admin();
        Assert.False(await db.Nombramientos.AnyAsync(n => n.PersonaId == otro));
    }

    [Fact]
    public async Task sustituto_no_puede_iniciar_antes_de_la_ausencia()
    {
        var m = await PlazaConAusencia("sus-antes");
        var interino = await Persona(m.D, m.Inst, "sa-int");

        var (r, _) = await Crear(m.Inst, interino, m.Plaza, InicioAusencia.AddDays(-1), Condicion.Interino);

        Assert.Equal(ResultadoNombramiento.PlazaOcupada, r); // antes de la ausencia el titular ocupa la plaza
    }

    [Fact]
    public async Task segundo_sustituto_traslapado_se_rechaza()
    {
        var m = await PlazaConAusencia("sus-dos");
        var primero = await Persona(m.D, m.Inst, "sd-1");
        var segundo = await Persona(m.D, m.Inst, "sd-2");
        Assert.Equal(ResultadoNombramiento.Creado, (await Crear(m.Inst, primero, m.Plaza, InicioSustituto, Condicion.Interino)).Item1);

        var (r, _) = await Crear(m.Inst, segundo, m.Plaza, new DateOnly(2025, 3, 1), Condicion.Interino);

        Assert.Equal(ResultadoNombramiento.SustitutoTraslapado, r);
        await using var db = m.D.Admin();
        Assert.False(await db.Nombramientos.AnyAsync(n => n.PersonaId == segundo));
    }

    [Fact]
    public async Task ordinario_nuevo_con_sustituto_sin_respaldo_se_rechaza()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sus-sinresp");
        var plaza = await Plaza(d, inst, "SR-1");
        var titular = await Persona(d, inst, "sr-tit");
        var interino = await Persona(d, inst, "sr-int");
        var nuevo = await Persona(d, inst, "sr-nuevo");
        // el propietario ceso el 2025-06-01 con la ausencia aun abierta; el sustituto sigue vigente
        await Sembrar(d, inst, titular, plaza, Origen, new DateOnly(2025, 6, 1));
        await using (var db = d.Admin())
        {
            db.AusenciasTitularPlaza.Add(new AusenciaTitularPlaza
            {
                InstitucionId = inst, PlazaId = plaza, PersonaId = titular, Desde = InicioAusencia, Motivo = "Incapacidad",
                FechaRegistro = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await Sembrar(d, inst, interino, plaza, InicioSustituto, null, Condicion.Interino, sustitucion: true);

        var (r, _) = await Crear(inst, nuevo, plaza, new DateOnly(2025, 7, 1), Condicion.Propiedad);

        Assert.Equal(ResultadoNombramiento.PlazaConSustituto, r);
        await using var db2 = d.Admin();
        Assert.False(await db2.Nombramientos.AnyAsync(n => n.PersonaId == nuevo));
    }

    // ------------------------------------------------------------------ Ausencia y reintegro

    [Fact]
    public async Task ausencia_solo_sobre_titular_en_propiedad()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sus-auspro");
        var vacia = await Plaza(d, inst, "AP-VACIA");
        var conInterino = await Plaza(d, inst, "AP-INT");
        var conPropietario = await Plaza(d, inst, "AP-PRO");
        await Sembrar(d, inst, await Persona(d, inst, "ap-int"), conInterino, Origen, null, Condicion.Interino);
        var propietario = await Persona(d, inst, "ap-pro");
        await Sembrar(d, inst, propietario, conPropietario, Origen, null);

        Assert.Equal(ResultadoAusencia.SinTitularEnPropiedad, (await Registrar(inst, vacia, InicioAusencia)).Item1);
        Assert.Equal(ResultadoAusencia.SinTitularEnPropiedad, (await Registrar(inst, conInterino, InicioAusencia)).Item1);
        Assert.Equal(ResultadoAusencia.PlazaInexistente, (await Registrar(inst, long.MaxValue, InicioAusencia)).Item1);

        var (r, ausencia) = await Registrar(inst, conPropietario, InicioAusencia);
        Assert.Equal(ResultadoAusencia.Ok, r);
        Assert.Equal(propietario, ausencia!.PersonaId);
        Assert.Null(ausencia.Hasta);

        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "plaza_ausencia_registrada"));
        Assert.Equal(1, await db.AusenciasTitularPlaza.CountAsync(a => a.InstitucionId == inst));
    }

    [Fact]
    public async Task no_dos_ausencias_abiertas()
    {
        var m = await PlazaConAusencia("sus-dosaus");

        var (r, _) = await Registrar(m.Inst, m.Plaza, new DateOnly(2025, 3, 1), "Permiso");

        Assert.Equal(ResultadoAusencia.YaHayAusenciaAbierta, r);
        await using (var db = App(m.Inst))
        {
            var servicio = new AusenciaTitular(db);
            Assert.Equal(ResultadoAusencia.AusenciaInexistente, await servicio.EditarAsync(m.Inst, null, m.Plaza, long.MaxValue, "x", null));
            Assert.Equal(ResultadoAusencia.Ok, await servicio.EditarAsync(m.Inst, null, m.Plaza, m.Ausencia, "Permiso con goce", "obs"));
        }
        await using var adm = m.D.Admin();
        var unica = await adm.AusenciasTitularPlaza.SingleAsync(a => a.InstitucionId == m.Inst);
        Assert.Equal("Permiso con goce", unica.Motivo);
        Assert.Equal("obs", unica.Observacion);
        Assert.True(await adm.Bitacora.AnyAsync(b => b.InstitucionId == m.Inst && b.Accion == "plaza_ausencia_editada"));
    }

    [Fact]
    public async Task reintegro_con_sustituto_vigente_se_rechaza()
    {
        var m = await PlazaConAusencia("sus-reinsus");
        var interino = await Persona(m.D, m.Inst, "rs-int");
        Assert.Equal(ResultadoNombramiento.Creado, (await Crear(m.Inst, interino, m.Plaza, InicioSustituto, Condicion.Interino)).Item1);

        await using (var db = App(m.Inst))
            Assert.Equal(ResultadoAusencia.SustitutoVigente,
                await new AusenciaTitular(db).ReintegrarAsync(m.Inst, null, m.Plaza, m.Ausencia, new DateOnly(2025, 6, 1)));

        await using var adm = m.D.Admin();
        Assert.Null((await adm.AusenciasTitularPlaza.SingleAsync(a => a.Id == m.Ausencia)).Hasta);
    }

    [Fact]
    public async Task reintegro_cierra_la_ausencia()
    {
        var m = await PlazaConAusencia("sus-reinok");
        var interino = await Persona(m.D, m.Inst, "ro-int");
        // sustituto ya cerrado justo en la fecha del reintegro: no bloquea
        await Sembrar(m.D, m.Inst, interino, m.Plaza, InicioSustituto, new DateOnly(2025, 6, 1), Condicion.Interino, sustitucion: true);

        await using (var db = App(m.Inst))
        {
            var servicio = new AusenciaTitular(db);
            Assert.Equal(ResultadoAusencia.FechaInvalida, await servicio.ReintegrarAsync(m.Inst, 7, m.Plaza, m.Ausencia, InicioAusencia.AddDays(-1)));
            // la fecha es el primer dia de regreso: regresar el mismo dia en que inicia la ausencia no deja dia ausente
            Assert.Equal(ResultadoAusencia.FechaInvalida, await servicio.ReintegrarAsync(m.Inst, 7, m.Plaza, m.Ausencia, InicioAusencia));
            Assert.Equal(ResultadoAusencia.AusenciaInexistente, await servicio.ReintegrarAsync(m.Inst, 7, m.Plaza, long.MaxValue, new DateOnly(2025, 6, 1)));
            Assert.Equal(ResultadoAusencia.Ok, await servicio.ReintegrarAsync(m.Inst, 7, m.Plaza, m.Ausencia, new DateOnly(2025, 6, 1)));
            Assert.Equal(ResultadoAusencia.AusenciaCerrada, await servicio.ReintegrarAsync(m.Inst, 7, m.Plaza, m.Ausencia, new DateOnly(2025, 7, 1)));
            Assert.Equal(ResultadoAusencia.AusenciaCerrada, await servicio.EditarAsync(m.Inst, 7, m.Plaza, m.Ausencia, "x", null));
        }

        await using var adm = m.D.Admin();
        var cerrada = await adm.AusenciasTitularPlaza.SingleAsync(a => a.Id == m.Ausencia);
        Assert.Equal(new DateOnly(2025, 5, 31), cerrada.Hasta); // ultimo dia ausente; el titular regresa el 2025-06-01
        Assert.Equal(7, cerrada.CerradaPor);
        Assert.NotNull(cerrada.FechaCierre);
        Assert.True(await adm.Bitacora.AnyAsync(b => b.InstitucionId == m.Inst && b.Accion == "plaza_reintegro_registrado"));
        // sin ausencia activa, la plaza vuelve a rechazar a un interino nuevo
        Assert.Equal(ResultadoNombramiento.PlazaOcupada,
            (await Crear(m.Inst, await Persona(m.D, m.Inst, "ro-otro"), m.Plaza, new DateOnly(2025, 8, 1), Condicion.Interino)).Item1);
    }

    // ------------------------------------------------------------------ Consumidores del ocupante

    [Fact]
    public async Task ausencia_de_titular_anterior_no_bloquea_al_nuevo_titular()
    {
        var m = await PlazaConAusencia("sus-huerf");
        // el propietario ausente cesa el 2025-06-01 (exclusivo) sin reintegro; un nuevo propietario entra ese dia
        await using (var adm = m.D.Admin())
        {
            var n = await adm.Nombramientos.SingleAsync(x => x.PersonaId == m.Titular && x.PlazaId == m.Plaza);
            n.VigenciaHasta = new DateOnly(2025, 6, 1);
            await adm.SaveChangesAsync();
        }
        var nuevo = await Persona(m.D, m.Inst, "sh-nuevo");
        await Sembrar(m.D, m.Inst, nuevo, m.Plaza, new DateOnly(2025, 6, 1), null);

        (ResultadoAusencia R, AusenciaTitularPlaza? A) registro;
        await using (var db = App(m.Inst))
            registro = await new AusenciaTitular(db).RegistrarAsync(m.Inst, 9, m.Plaza, new DateOnly(2025, 8, 1), "Permiso", null);

        Assert.Equal(ResultadoAusencia.Ok, registro.R);
        Assert.Equal(nuevo, registro.A!.PersonaId);
        await using var adm2 = m.D.Admin();
        var vieja = await adm2.AusenciasTitularPlaza.SingleAsync(a => a.Id == m.Ausencia);
        Assert.Equal(new DateOnly(2025, 5, 31), vieja.Hasta); // ultimo dia del nombramiento ordinario del titular anterior
        Assert.Equal(9, vieja.CerradaPor);
        Assert.NotNull(vieja.FechaCierre);
        Assert.True(await adm2.Bitacora.AnyAsync(b => b.InstitucionId == m.Inst && b.Accion == "plaza_ausencia_cerrada_por_cese"));
        Assert.Equal(1, await adm2.AusenciasTitularPlaza.CountAsync(a => a.PlazaId == m.Plaza && a.Hasta == null));
    }

    [Fact]
    public async Task ausencia_con_fecha_anterior_al_titular_actual_se_rechaza()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sus-antetit");
        var plaza = await Plaza(d, inst, "AT-1");
        var anterior = await Persona(d, inst, "at-ant");
        var actual = await Persona(d, inst, "at-act");
        await Sembrar(d, inst, anterior, plaza, Origen, new DateOnly(2025, 6, 1));
        await Sembrar(d, inst, actual, plaza, new DateOnly(2025, 6, 1), null);

        // 'desde' cae en el nombramiento del titular anterior, que ya no es titular: no se registra contra el
        Assert.Equal(ResultadoAusencia.SinTitularEnPropiedad, (await Registrar(inst, plaza, new DateOnly(2025, 3, 1))).Item1);
        await using (var adm = d.Admin())
            Assert.False(await adm.AusenciasTitularPlaza.AnyAsync(a => a.PlazaId == plaza));

        // desde el inicio del titular actual si procede
        var (r, a) = await Registrar(inst, plaza, new DateOnly(2025, 6, 1));
        Assert.Equal(ResultadoAusencia.Ok, r);
        Assert.Equal(actual, a!.PersonaId);
    }

    [Fact]
    public async Task ausencia_que_traslapa_una_cerrada_se_rechaza()
    {
        var m = await PlazaConAusencia("sus-trasl");
        await using (var db = App(m.Inst)) // regresa el 2025-06-01: la ausencia cubre hasta el 2025-05-31
            Assert.Equal(ResultadoAusencia.Ok, await new AusenciaTitular(db).ReintegrarAsync(m.Inst, null, m.Plaza, m.Ausencia, new DateOnly(2025, 6, 1)));

        Assert.Equal(ResultadoAusencia.FechaInvalida, (await Registrar(m.Inst, m.Plaza, new DateOnly(2025, 3, 1))).Item1);
        Assert.Equal(ResultadoAusencia.FechaInvalida, (await Registrar(m.Inst, m.Plaza, new DateOnly(2025, 5, 31))).Item1);
        Assert.Equal(ResultadoAusencia.FechaInvalida, (await Registrar(m.Inst, m.Plaza, new DateOnly(2024, 6, 1))).Item1);
        await using (var adm = m.D.Admin())
            Assert.Equal(1, await adm.AusenciasTitularPlaza.CountAsync(a => a.PlazaId == m.Plaza));

        Assert.Equal(ResultadoAusencia.Ok, (await Registrar(m.Inst, m.Plaza, new DateOnly(2025, 6, 1))).Item1);
    }

    [Fact]
    public async Task listado_de_plazas_con_ordinario_y_sustituto_no_falla_y_muestra_al_ordinario()
    {
        var m = await PlazaConAusencia("sus-list");
        var interino = await Persona(m.D, m.Inst, "sl-int");
        Assert.Equal(ResultadoNombramiento.Creado, (await Crear(m.Inst, interino, m.Plaza, InicioSustituto, Condicion.Interino)).Item1);
        var corte = new DateOnly(2025, 6, 1);

        await using var db = App(m.Inst);
        var repo = new PlazaRepositorio(db);
        var pagina = await repo.ListarAsync(m.Inst, new FiltroPlazas(null, null, null, null, null, 1, 50), corte);
        var fila = Assert.Single(pagina.Items, f => f.Id == m.Plaza);
        Assert.Equal(m.Titular, fila.Ocupante!.PersonaId);
        Assert.Equal(interino, fila.Ocupante.Sustituto!.PersonaId);

        var detalle = await repo.DetalleAsync(m.Inst, m.Plaza, corte);
        Assert.Equal(m.Titular, detalle!.Ocupante!.PersonaId);
        Assert.Equal(interino, detalle.Ocupante.Sustituto!.PersonaId);
    }

    [Fact]
    public async Task plaza_con_propietario_ausente_no_es_vacante_en_el_filtro()
    {
        var m = await PlazaConAusencia("sus-filtro");
        var corte = new DateOnly(2025, 6, 1);

        await using var db = App(m.Inst);
        var repo = new PlazaRepositorio(db);
        var vacantes = await repo.ListarAsync(m.Inst, new FiltroPlazas(null, null, null, null, "vacante", 1, 50), corte);
        var ocupadas = await repo.ListarAsync(m.Inst, new FiltroPlazas(null, null, null, null, "ocupada", 1, 50), corte);

        Assert.DoesNotContain(vacantes.Items, f => f.Id == m.Plaza);
        var fila = Assert.Single(ocupadas.Items, f => f.Id == m.Plaza);
        Assert.Equal(m.Titular, fila.Ocupante!.PersonaId);
        Assert.Null(fila.Ocupante.Sustituto);
    }

    // ------------------------------------------------------------------ Acciones de personal (AplicarAsync por aprobacion)

    private static readonly DateOnly Efectiva = new(2027, 1, 1);

    private record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, long? NombramientoResultanteId);
    private record PasoAlta(int Orden, long AprobadorPersonaId);
    private record IdDto(long Id);

    private sealed record Mundo(DatosTenant D, long Inst, long Hija, long Otra, HttpClient ClienteJefe, long Sub, HttpClient ClienteAp1, long Tipo);

    private async Task<Mundo> Preparar(string codigo, string claseMovimiento = "Traslado")
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, codigo + "-jefe", raiz);
        var plazaJefe = await Plaza(d, inst, codigo + "-PJ", raiz, "P1", "Tiempo completo");
        await Sembrar(d, inst, jefe, plazaJefe, Origen, null, unidad: raiz, clase: "P1", jornada: "Tiempo completo");
        var sub = await Persona(d, inst, codigo + "-sub", hija);
        var ap1 = await Persona(d, inst, codigo + "-ap1", otra);
        var cJefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe), inst);
        var cAp1 = d.Cliente(await d.UsuarioPoblacion(inst, "ap1@" + codigo + ".test", ap1), inst);
        var admin = d.Cliente(await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);

        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
            new[] { new PasoAlta(1, ap1) })).StatusCode);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = claseMovimiento + " " + sufijo, codigo = "MOV-" + sufijo, clase = claseMovimiento, tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        var tipo = (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;
        return new Mundo(d, inst, hija, otra, cJefe, sub, cAp1, tipo);
    }

    /// <summary>Propone (destino Otra/P2/Medio tiempo sobre la plaza dada) y aprueba el unico nivel: aplica el nombramiento.</summary>
    private static async Task<HttpResponseMessage> ProponerYAprobar(Mundo m, long plaza, string condicion)
    {
        var r = await m.ClienteJefe.PostAsJsonAsync("/acciones-personal", new AccionAlta(
            m.Sub, m.Tipo, "Analista", "P2", m.Otra, "Medio tiempo", condicion, Efectiva, "AP-2027-001", null, plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolDto>())!;
        return await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar");
    }

    /// <summary>Plaza destino (Otra/P2/Medio tiempo) con titular en propiedad y ausencia abierta.</summary>
    private async Task<(long Plaza, long Titular, long Ausencia)> DestinoConAusencia(Mundo m, string sufijo)
    {
        var plaza = await Plaza(m.D, m.Inst, "DEST-" + sufijo, m.Otra, "P2", "Medio tiempo");
        var titular = await Persona(m.D, m.Inst, "tit-" + sufijo, m.Otra);
        await Sembrar(m.D, m.Inst, titular, plaza, Origen, null, unidad: m.Otra, clase: "P2", jornada: "Medio tiempo");
        var (r, ausencia) = await Registrar(m.Inst, plaza, InicioAusencia);
        Assert.Equal(ResultadoAusencia.Ok, r);
        return (plaza, titular, ausencia!.Id);
    }

    [Fact]
    public async Task accion_de_personal_hacia_plaza_con_ausencia_aplica_como_sustitucion()
    {
        var m = await Preparar("sus-accint");
        var origen = await Plaza(m.D, m.Inst, "ORIG", m.Hija, "P1", "Tiempo completo");
        await Sembrar(m.D, m.Inst, m.Sub, origen, Origen, null, unidad: m.Hija, clase: "P1", jornada: "Tiempo completo");
        var destino = await DestinoConAusencia(m, "ai");

        Assert.Equal(HttpStatusCode.OK, (await ProponerYAprobar(m, destino.Plaza, "Interino")).StatusCode);

        await using var db = m.D.Admin();
        var nuevo = await db.Nombramientos.SingleAsync(n => n.PersonaId == m.Sub && n.VigenciaDesde == Efectiva);
        Assert.Equal(destino.Plaza, nuevo.PlazaId);
        Assert.True(nuevo.EsSustitucion);
        Assert.True(await db.Nombramientos.AnyAsync(n => n.PersonaId == destino.Titular && n.VigenciaHasta == null && !n.EsSustitucion));
    }

    [Fact]
    public async Task accion_de_personal_no_interina_hacia_plaza_con_ausencia_es_409_y_revierte()
    {
        var m = await Preparar("sus-accnoint");
        var origen = await Plaza(m.D, m.Inst, "ORIG", m.Hija, "P1", "Tiempo completo");
        await Sembrar(m.D, m.Inst, m.Sub, origen, Origen, null, unidad: m.Hija, clase: "P1", jornada: "Tiempo completo");
        var destino = await DestinoConAusencia(m, "an");

        var resp = await ProponerYAprobar(m, destino.Plaza, "Propiedad");

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("Interino", await resp.Content.ReadAsStringAsync());
        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == m.Sub).ToListAsync();
        var vigente = Assert.Single(noms);
        Assert.Null(vigente.VigenciaHasta); // la tx se revirtio: el vigente sigue abierto
    }

    [Fact]
    public async Task accion_de_personal_hacia_plaza_con_sustituto_sin_respaldo_es_409_y_revierte()
    {
        var m = await Preparar("sus-accsinresp");
        var origen = await Plaza(m.D, m.Inst, "ORIG", m.Hija, "P1", "Tiempo completo");
        await Sembrar(m.D, m.Inst, m.Sub, origen, Origen, null, unidad: m.Hija, clase: "P1", jornada: "Tiempo completo");
        // destino: el propietario ceso con la ausencia abierta y el sustituto sigue vigente (sin ausencia activa que lo respalde)
        var destino = await Plaza(m.D, m.Inst, "DEST-SR", m.Otra, "P2", "Medio tiempo");
        var titular = await Persona(m.D, m.Inst, "tit-sr", m.Otra);
        await Sembrar(m.D, m.Inst, titular, destino, Origen, new DateOnly(2025, 6, 1), unidad: m.Otra, clase: "P2", jornada: "Medio tiempo");
        await using (var db = m.D.Admin())
        {
            db.AusenciasTitularPlaza.Add(new AusenciaTitularPlaza
            {
                InstitucionId = m.Inst, PlazaId = destino, PersonaId = titular, Desde = InicioAusencia, Motivo = "Incapacidad",
                FechaRegistro = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var interino = await Persona(m.D, m.Inst, "int-sr", m.Otra);
        await Sembrar(m.D, m.Inst, interino, destino, InicioSustituto, null, Condicion.Interino, sustitucion: true,
            unidad: m.Otra, clase: "P2", jornada: "Medio tiempo");

        var resp = await ProponerYAprobar(m, destino, "Interino");

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("sustituto vigente sin ausencia", await resp.Content.ReadAsStringAsync());
        await using var adm = m.D.Admin();
        var vigente = Assert.Single(await adm.Nombramientos.Where(n => n.PersonaId == m.Sub).ToListAsync());
        Assert.Null(vigente.VigenciaHasta); // la tx se revirtio
    }

    [Fact]
    public async Task accion_sobre_el_propietario_ausente_en_su_misma_plaza_queda_ordinaria_y_la_ausencia_sigue_activa()
    {
        var m = await Preparar("sus-accprop", "Reasignacion"); // misma unidad: reasignacion de puesto sobre su propia plaza
        // el Sub es el propietario ausente de la plaza, cubierto por un interino sustituto
        var plaza = await Plaza(m.D, m.Inst, "PROPIA", m.Otra, "P2", "Medio tiempo");
        await Sembrar(m.D, m.Inst, m.Sub, plaza, Origen, null, unidad: m.Otra, clase: "P2", jornada: "Medio tiempo");
        var (ra, ausencia) = await Registrar(m.Inst, plaza, InicioAusencia);
        Assert.Equal(ResultadoAusencia.Ok, ra);
        var interino = await Persona(m.D, m.Inst, "sus-accprop-int", m.Otra);
        await using (var app = App(m.Inst))
        {
            var (rs, sust) = await new NombramientoRepositorio(app).CrearAsync(m.Inst, null, new Nombramiento
            {
                PersonaId = interino, Puesto = "P", Clase = "P2", Jornada = "Medio tiempo", UnidadId = m.Otra, Condicion = Condicion.Interino,
                PlazaId = plaza, VigenciaDesde = InicioSustituto,
            });
            Assert.Equal(ResultadoNombramiento.Creado, rs);
            Assert.True(sust!.EsSustitucion);
        }

        // accion sobre el propio propietario, en su misma plaza, con condicion Propiedad (no se le exige Interino)
        Assert.Equal(HttpStatusCode.OK, (await ProponerYAprobar(m, plaza, "Propiedad")).StatusCode);

        await using var db = m.D.Admin();
        var nuevo = await db.Nombramientos.SingleAsync(n => n.PersonaId == m.Sub && n.VigenciaDesde == Efectiva);
        Assert.False(nuevo.EsSustitucion);
        Assert.Equal(plaza, nuevo.PlazaId);
        Assert.Null(nuevo.VigenciaHasta);
        // la ausencia sigue abierta y respaldada: la persona conserva un ordinario vigente sobre la plaza
        Assert.Null((await db.AusenciasTitularPlaza.SingleAsync(a => a.Id == ausencia!.Id)).Hasta);
        Assert.True(await db.Nombramientos.AnyAsync(n => n.PersonaId == interino && n.EsSustitucion && n.VigenciaHasta == null));
        // la ausencia sigue ACTIVA despues de la accion: otro interino se evalua como sustitucion (y choca con el sustituto
        // vigente); si la ausencia se hubiera apagado, chocaria con el ordinario (PlazaOcupada).
        var otro = await Persona(m.D, m.Inst, "sus-accprop-x", m.Otra);
        await using var app2 = App(m.Inst);
        var (rx, _) = await new NombramientoRepositorio(app2).CrearAsync(m.Inst, null, new Nombramiento
        {
            PersonaId = otro, Puesto = "P", Clase = "P2", Jornada = "Medio tiempo", UnidadId = m.Otra, Condicion = Condicion.Interino,
            PlazaId = plaza, VigenciaDesde = new DateOnly(2027, 2, 1),
        });
        Assert.Equal(ResultadoNombramiento.SustitutoTraslapado, rx);
    }
}
