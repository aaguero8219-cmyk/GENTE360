using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>
/// Inc 27.1: el tramite de carrera de principio a fin SOLO por la API, con cuatro cuentas. Existe porque las pruebas del Inc 27 escribian directamente en
/// la base datos que ninguna pantalla podia crear (la jornada del nombramiento) y no notaron que ninguna solicitud se podia aprobar.
/// Siembra directa permitida: institucion, usuarios y roles, y el catalogo global de instituciones educativas.
/// </summary>
public class TramiteCompletoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> peticion, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var r = await peticion;
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{r.RequestMessage!.Method} {r.RequestMessage.RequestUri!.PathAndQuery} -> {(int)r.StatusCode}: {texto}");
        return texto.Length > 0 && texto[0] is '{' or '[' ? JsonDocument.Parse(texto).RootElement.Clone() : default;
    }

    private static MultipartFormDataContent Archivo(string nombre, string contenido, params (string Campo, string Valor)[] campos)
    {
        var f = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(contenido)), "archivo", nombre } };
        foreach (var (c, v) in campos) f.Add(new StringContent(v), c);
        return f;
    }

    private static long Id(JsonElement e) => e.GetProperty("id").GetInt64();

    [Fact]
    public Task Tramite_completo_solo_por_api() => Recorrer("tram-comp", 1m, "1.0000", "6819.00");

    [Fact]
    public Task Tramite_de_medio_tiempo_entrega_proporcion_050() => Recorrer("tram-medio", 0.5m, "0.5000", "3409.50");

    private async Task Recorrer(string codigo, decimal proporcion, string proporcionCsv, string montoCsv)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var config = d.Cliente(await d.Usuario(inst, $"config@{codigo}.test", admin: true), inst);
        long edu;
        await using (var db = d.Admin())
        {
            var e = new InstitucionEducativa { Nombre = "Universidad " + Guid.NewGuid().ToString("N") };
            db.InstitucionesEducativas.Add(e);
            await db.SaveChangesAsync();
            edu = e.Id;
        }

        // 1) Configuracion del modulo.
        await Ok(config.PutAsJsonAsync("/carrera/parametros", new { modoActivacion = "Completo", regimen = "AutoridadPresupuestaria" }));
        await Ok(config.PostAsJsonAsync("/carrera/reglas", new { regimen = "AutoridadPresupuestaria", tipoAtestado = "Aprovechamiento", horasPorPunto = 40, maxPuntosPorActividad = 5,
            aniosVigencia = 5, norma = "Decreto 42945-H", vigenteDesde = "2020-01-01" }), HttpStatusCode.Created);
        await Ok(config.PostAsJsonAsync("/carrera/valor-punto", new { monto = 2273, resolucion = "RES-PRUEBA", vigenteDesde = "2020-01-01" }), HttpStatusCode.Created);

        // 2) Puesto, jornada confirmada, plaza, persona y nombramiento.
        var categoria = Id(await Ok(config.PostAsJsonAsync("/catalogos/categorias-salariales", new { codigoCategoria = "PROF", tipo = "BaseMasPluses", salarioBase = 900000, montoGlobal = 5000000,
            vigenteDesde = "2020-01-01" }), HttpStatusCode.Created));
        await Ok(config.PostAsJsonAsync("/catalogos/clases-puesto", new { codigo = "PROF1", nombre = "Profesional 1", estrato = "Profesional", categoriaSalarialId = categoria, vigenteDesde = "2020-01-01" }), HttpStatusCode.Created);
        var jornada = Id(await Ok(config.PostAsJsonAsync("/asistencia/config/jornadas", new { nombre = "Ordinaria", codigo = "ORD", toleranciaEntradaMinutos = 0, toleranciaSalidaMinutos = 0, proporcion,
            dias = new[] { new { diaSemana = "Lunes", esLaborable = true, horaEntrada = "08:00:00", horaSalida = "16:00:00" } } }), HttpStatusCode.Created));
        var plaza = Id(await Ok(config.PostAsJsonAsync("/plazas", new { numero = "P-1", clase = "Profesional 1", jornada = "Ordinaria", condicion = "Propiedad", justificacion = "Alta", fecha = "2020-01-01" }), HttpStatusCode.Created));
        var persona = Id(await Ok(config.PostAsJsonAsync("/personas", new { tipoIdentificacion = "Cedula", numeroIdentificacion = "1-1234-" + (proporcion == 1m ? "0001" : "0002"), nombre = "Ana",
            primerApellido = "Prueba", fechaIngreso = "2020-01-01", fechaBaseAntiguedad = "2020-01-01" }), HttpStatusCode.Created));
        await Ok(config.PostAsJsonAsync($"/personas/{persona}/nombramientos", new { puesto = "Analista", clase = "Profesional 1", jornada = "Ordinaria", jornadaId = jornada, condicion = "Propiedad",
            vigenciaDesde = "2020-01-01", plazaId = plaza }), HttpStatusCode.Created);

        var cedula = "1-1234-" + (proporcion == 1m ? "0001" : "0002");
        var funcionario = d.Cliente(await d.UsuarioPoblacion(inst, $"ana@{codigo}.test", persona), inst);
        var analista = d.Cliente(await d.Usuario(inst, $"analista@{codigo}.test", false, ("personas", "ver"), ("atestados", "verificar"), ("carrera", "gestionar")), inst);
        var resolutor = d.Cliente(await d.Usuario(inst, $"resuelve@{codigo}.test", false, ("personas", "ver"), ("carrera", "resolver")), inst);

        // 3) Insumos por CSV.
        var ev = await Ok(analista.PostAsync("/carrera/evaluaciones/cargar", Archivo("e.csv", $"cedula,anio,calificacion,fuente\n{cedula},{hoy.Year - 1},Excelente,RH\n")));
        Assert.True(ev.GetProperty("creados").GetInt32() == 1, ev.ToString());
        var sr = await Ok(analista.PostAsync("/carrera/salario-referencia/cargar", Archivo("s.csv", $"cedula,salario_compuesto_total,fecha_corte,fuente\n{cedula},1000000,{hoy:yyyy-MM-dd},planilla\n")));
        Assert.True(sr.GetProperty("creados").GetInt32() == 1, sr.ToString());

        // 4) La persona registra su bachillerato y un curso que pago, y adjunta el certificado (olvida el comprobante).
        var niveles = await Ok(funcionario.GetAsync("/catalogos/niveles-academicos"));
        var bachillerato = niveles.EnumerateArray().First(n => n.GetProperty("nombre").GetString()!.StartsWith("Bachiller", StringComparison.Ordinal)).GetProperty("id").GetInt64();
        var grado = Id(await Ok(funcionario.PostAsJsonAsync("/me/atestados/grados", new { nivelAcademicoId = bachillerato, institucionEducativaId = edu, carrera = "Administracion", titulo = "Bachiller",
            fechaObtencion = "2015-01-01", numeroTituloRegistro = "T-1" }), HttpStatusCode.Created));
        var datosCurso = new { nombre = "Gestion de proyectos", entidadOrganizadora = "Universidad", modalidad = "Aprovechamiento", horas = 130, fechaInicio = "2025-03-01", fechaFin = "2025-06-01", financiamiento = "Propio" };
        var curso = Id(await Ok(funcionario.PostAsJsonAsync("/me/atestados/capacitaciones", datosCurso), HttpStatusCode.Created));
        var certificado = await Ok(funcionario.PostAsync($"/me/atestados/capacitaciones/{curso}/documentos", Archivo("certificado.pdf", "%PDF-1", ("clase", "certificado"))), HttpStatusCode.Created);

        // 5) Verificacion por RH, que ve el respaldo en el expediente.
        var respaldos = await Ok(analista.GetAsync($"/personas/{persona}/documentos?entidadTipo=capacitaciones&entidadId={curso}"));
        Assert.Equal(Id(certificado), Id(respaldos.EnumerateArray().Single()));
        await Ok(analista.PostAprobarAsync($"/personas/{persona}/atestados/grados/{grado}/verificar"));
        await Ok(analista.PostAprobarAsync($"/personas/{persona}/atestados/capacitaciones/{curso}/verificar"));

        // 6) Solicitud: se recibe con la advertencia del comprobante.
        var creada = await Ok(funcionario.PostAsJsonAsync("/carrera/solicitudes", new { tipo = "Ajuste", atestados = new[] { new { tipo = "Capacitacion", id = curso } } }), HttpStatusCode.Created);
        var sol = Id(creada);
        Assert.Contains("comprobante", creada.GetProperty("advertencias").EnumerateArray().Single().GetString());

        // 7) El analista detecta el faltante y devuelve; reabre el atestado para que la persona lo corrija.
        var estudio = await Ok(analista.GetAsync($"/carrera/solicitudes/{sol}/estudio"));
        Assert.Equal("NoCumple", Item(estudio, "ComprobantePago"));
        Assert.Equal("Cumple", Item(estudio, "Jornada"));
        await Ok(analista.PostAsJsonAsync($"/carrera/solicitudes/{sol}/devolver", new { motivo = "Adjunte el comprobante de pago." }));
        await Ok(analista.PostAsJsonAsync($"/personas/{persona}/atestados/capacitaciones/{curso}/subsanacion", new { motivo = "Falta el comprobante." }));
        var devuelta = (await Ok(funcionario.GetAsync("/me/carrera/solicitudes"))).EnumerateArray().Single();
        Assert.Equal(("Devuelta", "Adjunte el comprobante de pago."), (devuelta.GetProperty("estado").GetString(), devuelta.GetProperty("motivoDevolucion").GetString()));

        // 8) La persona corrige y reenvia; RH verifica de nuevo. Sin esa verificacion el estudio no deja aprobar.
        await Ok(funcionario.PostAsync($"/me/atestados/capacitaciones/{curso}/documentos", Archivo("comprobante.pdf", "%PDF-2", ("clase", "comprobante"))), HttpStatusCode.Created);
        await Ok(funcionario.PostAsync($"/me/atestados/capacitaciones/{curso}/reenviar", null), HttpStatusCode.NoContent);
        await Ok(funcionario.PostAsync($"/carrera/solicitudes/{sol}/reenviar", null));
        Assert.Equal("PorRevisar", Item(await Ok(analista.GetAsync($"/carrera/solicitudes/{sol}/estudio")), "Verificacion"));
        await Ok(analista.PostAprobarAsync($"/personas/{persona}/atestados/capacitaciones/{curso}/verificar"));

        // 9) Estudio: requisito del puesto a mano (la clase no tiene manual) y afinidad.
        var calculado = await Ok(analista.PostAsJsonAsync($"/carrera/solicitudes/{sol}/estudio/calcular", new
        {
            juicios = new[] { new { tipo = "Capacitacion", id = curso, afin = true, fundamento = "Afin a las funciones del puesto." } },
            requisitoAMano = new { gradoRequerido = "Licenciatura", capacitaciones = Array.Empty<string>(), fuente = "Manual institucional, clase PROF1" },
        }));
        Assert.True(calculado.GetProperty("puedeAprobar").GetBoolean(), calculado.ToString());
        Assert.Equal(3m, calculado.GetProperty("calculo").GetProperty("puntosNuevos").GetDecimal());
        Assert.Equal(10m, calculado.GetProperty("calculo").GetProperty("lineas")[0].GetProperty("horasSobrantes").GetDecimal());

        // 10) Quien resuelve ve el caso en la bandeja y aprueba con su clave.
        Assert.Contains((await Ok(resolutor.GetAsync("/carrera/solicitudes/bandeja"))).EnumerateArray(), f => Id(f) == sol);
        await Ok(resolutor.GetAsync($"/carrera/solicitudes/{sol}/estudio"));
        var resuelta = await Ok(resolutor.PostAprobarJsonAsync($"/carrera/solicitudes/{sol}/resolver", new { metodo = "stepup" }));
        Assert.Equal("Resuelta", resuelta.GetProperty("estado").GetString());

        // 11) La persona ve su reconocimiento: rige del semestre siguiente y cinco anios de vigencia.
        var rige = hoy.Month <= 6 ? new DateOnly(hoy.Year, 7, 1) : new DateOnly(hoy.Year + 1, 1, 1);
        var mia = await Ok(funcionario.GetAsync($"/me/carrera/solicitudes/{sol}"));
        Assert.Equal((3m, rige.ToString("yyyy-MM-dd")), (mia.GetProperty("puntosOtorgados").GetDecimal(), mia.GetProperty("rige").GetString()));
        var linea = (await Ok(funcionario.GetAsync("/me/carrera"))).GetProperty("lineaTiempo").EnumerateArray().Single();
        Assert.Equal(3m, linea.GetProperty("puntos").GetDecimal());
        Assert.Equal((rige.ToString("yyyy-MM-dd"), rige.AddYears(5).AddDays(-1).ToString("yyyy-MM-dd")), (linea.GetProperty("rige").GetString(), linea.GetProperty("ultimoDiaPago").GetString()));

        // 12) La novedad que recibe planilla.
        var csv = await (await analista.GetAsync($"/carrera/novedades/export?periodo={rige:yyyy-MM}")).Content.ReadAsStringAsync();
        var fila = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Single(l => l.Contains(cedula));
        Assert.Contains($",Alta,3", fila);
        Assert.Contains($",{proporcionCsv},{montoCsv},{rige:yyyy-MM-dd}", fila);
    }

    private static string Item(JsonElement estudio, string codigo) =>
        estudio.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("codigo").GetString() == codigo).GetProperty("resultado").GetString()!;
}
