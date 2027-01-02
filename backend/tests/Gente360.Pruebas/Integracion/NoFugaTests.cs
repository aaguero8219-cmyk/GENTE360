using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>Datos sembrados de UNA institucion para la suite de no-fuga (todo marcado con un texto unico).</summary>
public sealed record InstitucionSembrada(
    long Id, string Marca, HttpClient Cliente, long Persona, long PersonaCesada, long Unidad, long ClasePuesto, long TipoDocumental,
    long Documento, long Nombramiento);

/// <summary>
/// Siembra DOS instituciones (A y B) con sus propios datos: personas, nombramientos, ceses, atestados, documentos,
/// catalogos por institucion y parametrizacion. Cada dato lleva una marca unica por institucion para detectar fugas
/// en cualquier cuerpo de respuesta.
/// </summary>
public sealed class DatosDosInstituciones
{
    public InstitucionSembrada A { get; private set; } = null!;
    public InstitucionSembrada B { get; private set; } = null!;

    public static async Task<DatosDosInstituciones> Crear(PostgresFixture pg)
    {
        var d = new DatosDosInstituciones();
        d.A = await Sembrar(pg, "fuga-a-" + Guid.NewGuid().ToString("N")[..8]);
        d.B = await Sembrar(pg, "fuga-b-" + Guid.NewGuid().ToString("N")[..8]);
        return d;
    }

    private static async Task<InstitucionSembrada> Sembrar(PostgresFixture pg, string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var marca = "MARCA" + codigo.Replace("-", "").ToUpperInvariant();
        var usuario = await datos.Usuario(inst, $"admin@{codigo}.test", admin: true);
        var c = datos.Cliente(usuario, inst);

        async Task<long> Crear(string url, object cuerpo)
        {
            var r = await c.PostAsJsonAsync(url, cuerpo);
            Assert.True(r.StatusCode == HttpStatusCode.Created, $"{url} -> {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        }

        // catalogos por institucion
        var unidad = await Crear("/catalogos/unidades", new { codigo = "U-" + marca, nombre = "Unidad " + marca });
        var clase = await Crear("/catalogos/clases-puesto", new { codigo = "C-" + marca, nombre = "Clase " + marca });
        var tipo = await Crear("/catalogos/tipos-documentales", new { codigo = "T-" + marca, nombre = "Tipo " + marca });

        // personas
        object Persona(string num) => new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = num + marca, nombre = "Nombre" + marca,
            primerApellido = "Apellido" + marca, fechaIngreso = "2020-01-01", unidadId = unidad,
        };
        var persona = await Crear("/personas", Persona("1-"));
        var cesada = await Crear("/personas", Persona("2-"));

        // nombramientos (cada alta ocupa una plaza vacante que calza en Unidad/Clase/Jornada)
        var plazaPersona = await NombramientosTests.SembrarPlaza(datos, inst, "PL-1-" + marca, unidadId: unidad, clase: "Clase" + marca, jornada: "Completa");
        var plazaCesada = await NombramientosTests.SembrarPlaza(datos, inst, "PL-2-" + marca, unidadId: null, clase: "Clase", jornada: "Completa");
        var nomb = await Crear($"/personas/{persona}/nombramientos", new
        {
            puesto = "Puesto" + marca, clase = "Clase" + marca, especialidad = "TI", unidadId = unidad, jornada = "Completa",
            condicion = "Propiedad", numeroAccionPersonal = "AP-" + marca, vigenciaDesde = "2020-01-01", plazaId = plazaPersona,
        });
        await Crear($"/personas/{cesada}/nombramientos", new
        {
            puesto = "PuestoCese" + marca, clase = "Clase", especialidad = "TI", jornada = "Completa", condicion = "Propiedad",
            numeroAccionPersonal = "APC-" + marca, vigenciaDesde = "2020-01-01", plazaId = plazaCesada,
        });
        var rc = await c.PostAsJsonAsync($"/personas/{cesada}/cese", new { motivo = "Renuncia", fecha = "2025-03-31", numeroAccionPersonal = "CESE-" + marca });
        Assert.Equal(HttpStatusCode.Created, rc.StatusCode);

        // atestados (de varios tipos)
        await Crear($"/personas/{persona}/atestados/capacitaciones", new
        {
            nombre = "Capacitacion" + marca, entidadOrganizadora = "INA", modalidad = "Aprovechamiento", horas = 8m,
            fechaInicio = "2024-03-01", fechaFin = "2024-03-05", areaTematica = "Seguridad", financiamiento = "InstitucionPublica",
            certificado = "CERT-" + marca,
        });
        await Crear($"/personas/{persona}/atestados/certificaciones", new
        {
            nombre = "Certificacion" + marca, entidadEmisora = "ISC2", fechaEmision = "2022-01-01", fechaVencimiento = "2030-01-01",
            enlaceVerificacionEmisor = "https://isc2.example/v/" + marca,
        });
        await Crear($"/personas/{persona}/atestados/experiencias", new
        {
            empleador = "Empleador" + marca, puesto = "Analista", tipo = "Profesional", interna = false, sectorPublico = true,
            fechaInicio = "2010-01-01", fechaFin = "2014-01-01", descripcion = "Desarrollo", constancia = "CONST-" + marca,
        });

        // grado academico e idioma (catalogos globales de nivel/institucion educativa/pais)
        long nivel, ieduc, pais;
        await using (var adm = datos.Admin())
        {
            nivel = await adm.NivelesAcademicos.Select(x => x.Id).FirstAsync();
            ieduc = await adm.InstitucionesEducativas.Select(x => x.Id).FirstAsync();
            pais = await adm.Paises.Select(x => x.Id).FirstAsync();
        }
        await Crear($"/personas/{persona}/atestados/grados", new
        {
            nivelAcademicoId = nivel, institucionEducativaId = ieduc, paisId = pais, carrera = "Carrera" + marca, enfasis = "Redes",
            titulo = "Titulo" + marca, fechaObtencion = "2015-12-01", numeroTituloRegistro = "REG-" + marca,
            reconocimientoEquiparacion = "RE-9", incorporacionColegio = "CPIC",
        });
        await Crear($"/personas/{persona}/atestados/idiomas", new
        {
            nombre = "Idioma" + marca, nivel = "B2", colegio = "Colegio", numeroCarne = "T-1", estadoColegiatura = "Activo",
            fechaVencimientoColegiatura = "2030-01-01",
        });
        // un usuario con permiso concreto puebla rol_permiso
        await datos.Usuario(inst, $"lector@{codigo}.test", permisos: ("personas", "ver"));

        // documento (archivo fisico fuera de la base)
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.4 " + marca));
        parte.Headers.ContentType = new("application/pdf");
        f.Add(parte, "archivo", $"doc-{marca}.pdf");
        f.Add(new StringContent(tipo.ToString()), "tipoDocumentalId");
        f.Add(new StringContent("Documento" + marca), "nombre");
        var rd = await c.PostAsync($"/personas/{persona}/documentos", f);
        Assert.True(rd.StatusCode == HttpStatusCode.Created, await rd.Content.ReadAsStringAsync());
        var doc = (await rd.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        // notificaciones (inc 12): una fila valida por tabla para que el barrido RLS cubra estas cuatro tablas
        // (no solo las excluya). Se siembran por contexto admin (sin RLS) respetando las FK: la entrega cuelga de la notificacion.
        await using (var adm = datos.Admin())
        {
            var noti = new Notificacion
            {
                InstitucionId = inst, UsuarioId = usuario, Tipo = "evt", Severidad = SeveridadNotificacion.Info,
                Titulo = "Noti" + marca, Cuerpo = "C", Ruta = "/inicio", ClaveDedup = "dedup-" + marca,
                Leida = false, FechaCreacion = DateTimeOffset.UtcNow,
            };
            adm.Notificaciones.Add(noti);
            await adm.SaveChangesAsync();
            adm.EntregasNotificacion.Add(new EntregaNotificacion
            {
                InstitucionId = inst, NotificacionId = noti.Id, Canal = CanalEntrega.Correo,
                Estado = EstadoEntrega.Pendiente, Intentos = 0, FechaCreacion = DateTimeOffset.UtcNow,
            });
            adm.SuscripcionesPush.Add(new SuscripcionPush
            {
                InstitucionId = inst, UsuarioId = usuario, Endpoint = "https://push.test/" + marca,
                ClaveP256dh = "k", ClaveAuth = "a", Agente = "test", Activa = true, FechaCreacion = DateTimeOffset.UtcNow,
            });
            adm.CursoresNotificacion.Add(new CursorNotificacion
            {
                InstitucionId = inst, UltimaBitacoraId = 0, FechaActualizacion = DateTimeOffset.UtcNow,
            });
            await adm.SaveChangesAsync();
        }

        // planilla (Inc 28): una fila por tabla institucional del esquema planilla para que el barrido RLS las ejercite
        // (configuracion, excepcion, concepto y su version). Por conexion admin (sin RLS); sin valores reales.
        await using (var adm = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await adm.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                @"INSERT INTO planilla.configuracion_planilla (institucion_id, aguinaldo_validado, actualizado_por, actualizado_en)
                    VALUES (@i, false, @u, now());
                  INSERT INTO planilla.parametro_institucion (institucion_id, codigo, tipo, valor, vigente_desde, norma, estado, propuesto_por, propuesto_en)
                    VALUES (@i, @cod, 'Monto', '{""monto"":""1.00""}', DATE '2040-01-01', @m, 'Propuesto', @u, now());
                  WITH c AS (
                    INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, creado_por, creado_en)
                    VALUES (@i, @cod, @m, 'Pago', @u, now()) RETURNING id)
                  INSERT INTO planilla.concepto_version (institucion_id, concepto_id, version, cotiza, grava_renta, suma_aguinaldo,
                      suma_salario_escolar, permite_salario_global, tipo_calculo, orden, norma, vigente_desde, estado, propuesto_por, propuesto_en)
                    SELECT @i, id, 1, true, true, true, true, false, 'MontoMensual', 1, @m, DATE '2040-01-01', 'Propuesto', @u, now() FROM c;
                  WITH p AS (
                    INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
                    VALUES (@i, @cod, @m, 'Anios', true, @u, now()) RETURNING id)
                  INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, respaldo, vigente_desde, estado, propuesto_por, propuesto_en)
                    SELECT @i, @pe, id, 1, @m, DATE '2040-01-01', 'Propuesto', @u, now() FROM p;
                  INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige, detalle,
                      estado, registrado_en)
                    VALUES (@i, @pe, 'Nombramiento', @cod, 1, repeat('a', 64), 'Ingreso', DATE '2040-01-15', '{}', 'Recibida', now());", adm);
            cmd.Parameters.AddWithValue("i", inst);
            cmd.Parameters.AddWithValue("u", usuario);
            cmd.Parameters.AddWithValue("cod", "NF_" + marca);
            cmd.Parameters.AddWithValue("m", "Norma" + marca);
            cmd.Parameters.AddWithValue("pe", persona);
            await cmd.ExecuteNonQueryAsync();
        }

        // parametrizacion (marca, terminologia, modulos)
        await CodigoPut(c, "/parametrizacion/marca", $"{{\"nombre\":\"{marca}\"}}");
        Assert.True((await c.PutAsJsonAsync("/parametrizacion/terminologia", JsonDocument.Parse($"{{\"persona\":\"{marca}\"}}").RootElement)).IsSuccessStatusCode);
        Assert.True((await c.PutAsJsonAsync("/parametrizacion/modulos", JsonDocument.Parse($"[\"{marca}\"]").RootElement)).IsSuccessStatusCode);

        return new InstitucionSembrada(inst, marca, c, persona, cesada, unidad, clase, tipo, doc, nomb);
    }

    private static async Task<HttpStatusCode> CodigoPut(HttpClient c, string url, string json)
    {
        var r = await c.PutAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return r.StatusCode;
    }
}

/// <summary>RNF-MT-04: ningun endpoint filtra datos de una institucion a otra, y la RLS lo impide por si sola.</summary>
public class NoFugaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<string> Cuerpo(HttpClient c, string url, HttpStatusCode? esperado = null)
    {
        var r = await c.GetAsync(url);
        if (esperado is not null) Assert.True(r.StatusCode == esperado, $"GET {url} -> {(int)r.StatusCode}, se esperaba {(int)esperado}");
        return await r.Content.ReadAsStringAsync();
    }

    private static void SinMarca(string cuerpo, string marcaAjena, string donde) =>
        Assert.False(cuerpo.Contains(marcaAjena, StringComparison.OrdinalIgnoreCase), $"FUGA en {donde}: aparece {marcaAjena}");

    [Fact]
    public async Task Ninguna_institucion_ve_datos_de_la_otra_en_ninguna_lectura()
    {
        var d = await DatosDosInstituciones.Crear(pg);
        await Verificar(d.A, d.B);
        await Verificar(d.B, d.A);
    }

    private static async Task Verificar(InstitucionSembrada yo, InstitucionSembrada otra)
    {
        var c = yo.Cliente;
        var ajena = otra.Marca;

        // control positivo: lo propio SI se ve
        Assert.Contains(yo.Marca, await Cuerpo(c, $"/personas/{yo.Persona}", HttpStatusCode.OK));
        Assert.Contains(yo.Marca, await Cuerpo(c, $"/personas/{yo.Persona}/nombramientos", HttpStatusCode.OK));
        Assert.Contains(yo.Marca, await Cuerpo(c, $"/personas/{yo.Persona}/atestados", HttpStatusCode.OK));
        Assert.Contains(yo.Marca, await Cuerpo(c, $"/personas/{yo.Persona}/documentos", HttpStatusCode.OK));
        Assert.Contains(yo.Marca, await Cuerpo(c, "/catalogos/unidades", HttpStatusCode.OK));
        Assert.Contains(yo.Marca, await Cuerpo(c, "/parametrizacion/marca", HttpStatusCode.OK));

        // listados: nunca incluyen filas de la otra institucion
        // endpoints que DEBEN contener la marca propia (control positivo: no pasan en vacio)
        var conMarcaPropia = new HashSet<string>
        {
            "/personas", "/personas?tamano=100", $"/personas?q={yo.Marca}", "/personas?q=Nombre",
            "/catalogos/unidades", "/catalogos/clases-puesto", "/catalogos/tipos-documentales",
            "/parametrizacion/marca", "/parametrizacion/terminologia", "/parametrizacion/modulos",
            $"/personas/{yo.Persona}/nombramientos", $"/personas/{yo.Persona}/nombramientos/vigente",
            $"/personas/{yo.Persona}/atestados", $"/personas/{yo.Persona}/documentos",
            $"/personas/{yo.Persona}/expediente", $"/personas/{yo.Persona}/linea-tiempo",
            $"/personas/{yo.PersonaCesada}/expediente", $"/personas/{yo.PersonaCesada}/linea-tiempo",
        };
        foreach (var url in new[]
        {
            "/personas", "/personas?tamano=100", $"/personas?q={ajena}", $"/personas?q={yo.Marca}", "/personas?q=Nombre", "/personas?estado=Activo", "/personas?estado=Pasivo",
            $"/personas?unidadId={otra.Unidad}",
            "/catalogos/unidades", "/catalogos/clases-puesto", "/catalogos/tipos-documentales",
            "/catalogos/paises", "/catalogos/niveles-academicos", "/catalogos/instituciones-educativas",
            $"/catalogos/unidades/{yo.Unidad}/descendientes",
            "/parametrizacion/marca", "/parametrizacion/terminologia", "/parametrizacion/modulos",
            $"/personas/{yo.Persona}/nombramientos", $"/personas/{yo.Persona}/nombramientos/vigente",
            $"/personas/{yo.Persona}/atestados", $"/personas/{yo.Persona}/documentos",
            $"/personas/{yo.Persona}/expediente", $"/personas/{yo.Persona}/linea-tiempo", $"/personas/{yo.Persona}/antiguedad",
            $"/personas/{yo.PersonaCesada}/expediente", $"/personas/{yo.PersonaCesada}/linea-tiempo",
        })
        {
            var cuerpo = await Cuerpo(c, url, HttpStatusCode.OK);
            SinMarca(cuerpo, ajena, url);
            SinMarca(cuerpo, $"\"institucionId\":{otra.Id}", url + " (id numerico)");
            if (conMarcaPropia.Contains(url)) Assert.Contains(yo.Marca, cuerpo);
        }

        // buscar lo propio por marca SI devuelve a la persona
        Assert.Contains(yo.Persona.ToString(), await Cuerpo(c, $"/personas?q={yo.Marca}", HttpStatusCode.OK));

        // GET de un recurso concreto de la otra institucion: 404 (o 403), jamas el dato
        var recursosAjenos = new[]
        {
            $"/personas/{otra.Persona}", $"/personas/{otra.PersonaCesada}",
            $"/personas/{otra.Persona}/nombramientos", $"/personas/{otra.Persona}/nombramientos/vigente",
            $"/personas/{otra.Persona}/atestados", $"/personas/{otra.Persona}/documentos",
            $"/personas/{otra.Persona}/expediente", $"/personas/{otra.Persona}/linea-tiempo",
            $"/personas/{otra.PersonaCesada}/expediente", $"/personas/{otra.PersonaCesada}/linea-tiempo",
            $"/personas/{otra.Persona}/antiguedad",
            $"/catalogos/unidades/{otra.Unidad}", $"/catalogos/unidades/{otra.Unidad}/descendientes",
            $"/catalogos/clases-puesto/{otra.ClasePuesto}", $"/catalogos/tipos-documentales/{otra.TipoDocumental}",
        };
        foreach (var url in recursosAjenos)
        {
            var r = await c.GetAsync(url);
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden,
                $"FUGA: GET {url} con el token de otra institucion -> {(int)r.StatusCode}");
            SinMarca(await r.Content.ReadAsStringAsync(), ajena, url);
        }

        // un id ajeno tampoco se puede escribir (plazaId presente solo para pasar la validacion; la persona ajena se rechaza antes de mirar la plaza)
        var w = await c.PostAsJsonAsync($"/personas/{otra.Persona}/nombramientos", new
        {
            puesto = "Intruso", clase = "x", especialidad = "x", jornada = "Completa", condicion = "Propiedad",
            numeroAccionPersonal = "AP-X", vigenciaDesde = "2021-01-01", plazaId = 1L,
        });
        Assert.Equal(HttpStatusCode.NotFound, w.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{otra.Persona}/cese",
            new { motivo = "Renuncia", fecha = "2025-01-01", numeroAccionPersonal = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/catalogos/unidades/{otra.Unidad}")).StatusCode);
    }

    [Fact]
    public async Task Un_identificador_de_la_otra_institucion_no_se_acepta_como_referencia()
    {
        var d = await DatosDosInstituciones.Crear(pg);
        // persona de A apuntando a la unidad de B
        var r = await d.A.Cliente.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "9-" + d.A.Marca, nombre = "X", primerApellido = "Y",
            fechaIngreso = "2020-01-01", unidadId = d.B.Unidad,
        });
        Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, $"unidad ajena aceptada: {(int)r.StatusCode}");
    }

    /// <summary>
    /// Simula un endpoint que OLVIDO el filtro explicito de institucion: consulta directa con el rol gente360_app
    /// fijando app.institucion_id = A. La RLS por si sola debe impedir ver filas de B en TODA tabla con institucion_id.
    /// </summary>
    /// <summary>Tablas con institucion_id que la siembra de esta suite NO puebla (vacaciones tiene su propia prueba RLS en VacacionesEsquemaTests; permisos en PermisosRepositorioTests; constancias en ConstanciasEsquemaTests; actualizacion de datos en ActualizacionEsquemaTests): el barrido RLS no las prueba (vacuas).</summary>
    private static readonly string[] TablasSinSembrar = ["institucion_demo_rls", "periodo_no_computable", "programa_vacaciones", "tramo_vacaciones", "feriado", "aprobador_vacaciones", "solicitud_vacaciones", "tipo_permiso", "solicitud_permiso", "tipo_incapacidad", "incapacidad", "tipo_aprobacion", "paso_aprobacion_tipo", "tipo_accion_personal", "solicitud_accion_personal", "aprobacion_accion", "movimiento_plaza", "constancia_emitida", "solicitud_actualizacion_datos", "solicitud_constancia_oficial", "solicitud_firma", "jornada", "jornada_dia", "asignacion_jornada", "marca", "solicitud_asistencia", "parametros_hora_extra", "parametros_step_up", "tipo_aprobacion_horas_extra", "paso_aprobacion_horas_extra", "solicitud_hora_extra", "detalle_hora_extra", "aprobacion_hora_extra", "periodo_vacaciones", "dia_vacaciones", "movimiento_vacaciones", "proceso_colectivo_vacaciones", "tramo_proceso_colectivo", "participante_proceso_colectivo", "dependiente_familiar", "reconocimiento_anualidad", "condicion_discapacidad", "documento_ingreso", "categoria_salarial", "especialidad_puesto", "tipo_unidad", "jefatura_unidad", "delegacion_aprobacion", "snapshot_cadena_aprobacion", "seleccion_reclutamiento", "evento_reclutamiento_recibido", "catalogo_grado_academico", "descripcion_puesto", "item_descripcion_puesto", "cambio_historial_manual_puesto", "historial_manual_puesto", "parametros_manual_puestos", "parametros_carrera", "regla_carrera", "valor_punto_carrera", "reconocimiento_carrera", "saldo_horas_carrera", "novedad_carrera", "solicitud_carrera", "evaluacion_anual", "salario_referencia", "solicitud_carrera_atestado", "resolucion_carrera_linea", "solicitud_carrera_juicio", "aprobacion_carrera", "recurso_carrera", "acceso_reservado", "custodio_acceso", "sitio_trabajo", "asignacion_sitio", "motivo_asistencia", "dia_asistencia", "planilla.columna_estructura_plus", "planilla.periodo_pago", "planilla.perfil_pago", "planilla.cuenta_pago", "planilla.credito_fiscal", "ausencia_titular_plaza", "manual_puesto_especifico", "requisito_puesto_especifico", "planilla.plus_puesto", "planilla.escala_salarial", "planilla.escala_salarial_linea", "planilla.valor_plus_puesto", "planilla.salario_reconocido", "planilla.rebajo_persona", "planilla.lote_rebajos", "planilla.lote_rebajos_error", "planilla.corrida", "planilla.resultado_persona", "planilla.resultado_linea", "planilla.resultado_alerta"];

    private static (string Esquema, string Tabla) Partir(string nombre) =>
        nombre.Contains('.') ? (nombre[..nombre.IndexOf('.')], nombre[(nombre.IndexOf('.') + 1)..]) : ("public", nombre);

    private static string Calificada(string nombre)
    {
        var (e, t) = Partir(nombre);
        return $"\"{e}\".\"{t}\"";
    }

    [Fact]
    public async Task Rls_por_si_sola_impide_ver_filas_de_otra_institucion_sin_filtro_de_aplicacion()
    {
        var d = await DatosDosInstituciones.Crear(pg);

        List<string> tablas;
        await using (var admin = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await admin.OpenAsync();
            tablas = [];
            await using var cmd = new NpgsqlCommand(
                @"SELECT c.table_schema, c.table_name FROM information_schema.columns c
                  JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
                  WHERE c.table_schema IN ('public', 'planilla') AND c.column_name = 'institucion_id' AND t.table_type = 'BASE TABLE'
                  ORDER BY 1, 2", admin);
            await using var rd = await cmd.ExecuteReaderAsync();
            // verificacion_constancia: SIN RLS a proposito (dise\u00f1o 5.1.3) -- registro publico de verificacion de constancias, leido entre instituciones por codigo; solo columnas publicas.
            // Las tablas de public se nombran sin prefijo; las de planilla, "planilla.<tabla>".
            while (await rd.ReadAsync())
            {
                var n = rd.GetString(0) == "public" ? rd.GetString(1) : rd.GetString(0) + "." + rd.GetString(1);
                if (n != "verificacion_constancia") tablas.Add(n);
            }
        }
        Assert.Contains("persona", tablas);
        Assert.Contains("nombramiento", tablas);
        Assert.Contains("documento", tablas);

        // RLS habilitada y FORZADA a nivel de tabla: si no, el barrido daria 0 filas de forma trivial
        var sinRls = new List<string>();
        await using (var admin = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await admin.OpenAsync();
            foreach (var t in tablas)
            {
                await using var q = new NpgsqlCommand("SELECT relrowsecurity FROM pg_class WHERE oid = (quote_ident(@s) || '.' || quote_ident(@t))::regclass", admin);
                var (esq, tab) = Partir(t);
                q.Parameters.AddWithValue("s", esq);
                q.Parameters.AddWithValue("t", tab);
                if (!(bool)(await q.ExecuteScalarAsync())!) sinRls.Add(t);
            }
        }
        Assert.True(sinRls.Count == 0, "Tablas con institucion_id SIN RLS habilitada: " + string.Join(", ", sinRls));

        // control: con admin (sin RLS) cada tabla barrida debe tener filas de AMBAS instituciones; si no, el "0 filas" seria vacuo.
        // Las tablas que la siembra no puebla se listan explicitamente (no probadas por este barrido).
        var vacuas = new List<string>();
        async Task<long> Contar(NpgsqlConnection cn, string tabla, long inst)
        {
            await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM {Calificada(tabla)} WHERE institucion_id = @i", cn);
            cmd.Parameters.AddWithValue("i", inst);
            return (long)(await cmd.ExecuteScalarAsync())!;
        }
        await using (var admin = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await admin.OpenAsync();
            foreach (var t in tablas)
                if (await Contar(admin, t, d.A.Id) == 0 || await Contar(admin, t, d.B.Id) == 0) vacuas.Add(t);
        }
        Assert.Equal(TablasSinSembrar.Order(), vacuas.Order()); // lo no probado queda declarado y revisable
        tablas = tablas.Where(t => !vacuas.Contains(t)).ToList();

        foreach (var (yo, otra) in new[] { (d.A, d.B), (d.B, d.A) })
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn))
            {
                set.Parameters.AddWithValue("v", yo.Id.ToString());
                await set.ExecuteNonQueryAsync();
            }
            foreach (var t in tablas)
            {
                // sin ningun filtro de aplicacion: SELECT crudo, solo pedimos las de la otra institucion
                Assert.True(await Contar(cn, t, otra.Id) == 0, $"FUGA por RLS: la tabla {t} devuelve filas de otra institucion");
                // y TODO lo visible es de la propia (o plataforma)
                await using var todo = new NpgsqlCommand(
                    $"SELECT count(*) FROM {Calificada(t)} WHERE institucion_id IS NOT NULL AND institucion_id <> @i", cn);
                todo.Parameters.AddWithValue("i", yo.Id);
                Assert.Equal(0L, (long)(await todo.ExecuteScalarAsync())!);
            }
            // y con el contexto vacio la app no ve filas de tenant
            await using (var reset = new NpgsqlCommand("SELECT set_config('app.institucion_id', '', false)", cn))
                await reset.ExecuteNonQueryAsync();
            foreach (var t in new[] { "persona", "nombramiento", "documento" })
                Assert.Equal(0L, await Contar(cn, t, otra.Id));
        }
    }

    /// <summary>
    /// Tablas NACIONALES del esquema planilla: no llevan institucion_id (las lee toda institucion), por eso el barrido de
    /// arriba no las ve. Se declaran aqui una por una y cada una debe tener RLS habilitada con escritura solo de plataforma.
    /// Una tabla nueva de planilla sin institucion_id y sin declarar rompe esta prueba.
    /// </summary>
    private static readonly string[] TablasNacionalesPlanilla = ["parametro_nacional"];

    [Fact]
    public async Task Tablas_de_planilla_sin_institucion_son_solo_las_nacionales_declaradas_y_nadie_elimina()
    {
        await using var admin = new NpgsqlConnection(pg.CadenaAdmin);
        await admin.OpenAsync();
        async Task<List<string>> Lista(string sql)
        {
            var r = new List<string>();
            await using var cmd = new NpgsqlCommand(sql, admin);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) r.Add(rd.GetString(0));
            return r;
        }

        var sinInstitucion = await Lista(
            @"SELECT t.table_name::text FROM information_schema.tables t
              WHERE t.table_schema = 'planilla' AND t.table_type = 'BASE TABLE' AND t.table_name <> '__ef_migrations_planillas'
                AND NOT EXISTS (SELECT 1 FROM information_schema.columns c
                                WHERE c.table_schema = t.table_schema AND c.table_name = t.table_name AND c.column_name = 'institucion_id')
              ORDER BY 1");
        Assert.Equal(TablasNacionalesPlanilla.Order(), sinInstitucion.Order());

        foreach (var t in TablasNacionalesPlanilla)
        {
            Assert.Equal(new[] { "alta_plataforma", "cambio_plataforma", "lectura_general" }, await Lista(
                $"SELECT policyname::text FROM pg_policies WHERE schemaname = 'planilla' AND tablename = '{t}' ORDER BY 1"));
            Assert.Equal(new[] { "true" }, await Lista($"SELECT relrowsecurity::text FROM pg_class WHERE oid = 'planilla.{t}'::regclass"));
        }

        // Ninguna tabla de planilla otorga DELETE (ni TRUNCATE) al rol de la app.
        var conBorrado = await Lista(
            @"SELECT c.relname::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = 'planilla' AND c.relkind IN ('r', 'p')
                AND (has_table_privilege('gente360_app', c.oid, 'DELETE') OR has_table_privilege('gente360_app', c.oid, 'TRUNCATE'))");
        Assert.Empty(conBorrado);
        Assert.Contains("parametro_nacional", await Lista(
            @"SELECT c.relname::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = 'planilla' AND has_table_privilege('gente360_app', c.oid, 'INSERT')")); // control: la consulta si ve grants
    }

    [Fact]
    public async Task Sin_token_o_con_institucion_inexistente_no_se_obtiene_nada()
    {
        var d = await DatosDosInstituciones.Crear(pg);
        var anonimo = new FabricaApi(pg.CadenaApp).CreateClient();
        foreach (var url in new[] { "/personas", $"/personas/{d.A.Persona}", "/catalogos/unidades", "/parametrizacion/marca" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync(url)).StatusCode);

        // usuario de A que declara la institucion de B (cabecera manipulada): no ve datos de B
        var datos = new DatosTenant(pg);
        var u = await datos.Usuario(d.A.Id, $"mix@{d.A.Marca}.test", admin: true);
        var mixto = datos.Cliente(u, d.B.Id);
        var r = await mixto.GetAsync($"/personas/{d.B.Persona}");
        Assert.True(r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound, $"-> {(int)r.StatusCode}");
        SinMarca(await r.Content.ReadAsStringAsync(), d.B.Marca, "usuario A con institucion B");
    }
}
