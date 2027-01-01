using Gente360.Dominio.Expediente.AccionesPersonal;

namespace Gente360.Pruebas.Unidad.AccionesPersonal;

/// <summary>Inc 38 (§7.4): ni el remitente ni la persona destinataria firman la accion; se sustituyen por su suplente o se bloquea el envio.</summary>
public class CadenaEnvioTests
{
    private const long Jefa = 10, Rh = 20, Suplente = 30, Destinataria = 40, Remitente = 50;

    private static readonly IReadOnlyDictionary<long, long> SinSuplentes = new Dictionary<long, long>();

    private static IReadOnlyList<PasoEnvio> Cadena(params (int Orden, long Aprobador)[] pasos) =>
        pasos.Select(p => new PasoEnvio(p.Orden, p.Aprobador)).ToList();

    [Fact]
    public void sin_conflicto_devuelve_los_pasos()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh)), Remitente, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.Ninguno, conflicto);
        Assert.Equal(Cadena((1, Jefa), (2, Rh)), pasos);
    }

    [Fact]
    public void sin_remitente_con_persona_solo_mira_a_la_destinataria()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh)), null, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.Ninguno, conflicto);
        Assert.Equal(2, pasos.Count);
    }

    [Fact]
    public void remitente_en_el_paso_2_con_suplente_se_sustituye()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh)), Rh, Destinataria,
            new Dictionary<long, long> { [Rh] = Suplente });
        Assert.Equal(ConflictoEnvio.Ninguno, conflicto);
        Assert.Equal(Cadena((1, Jefa), (2, Suplente)), pasos);
    }

    [Fact]
    public void remitente_sin_suplente_es_conflicto()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh)), Rh, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.RemitenteEnCadena, conflicto);
        Assert.Empty(pasos);
    }

    [Fact]
    public void destinataria_en_la_cadena_es_conflicto()
    {
        var (_, conflicto) = CadenaEnvio.Resolver(Cadena((1, Destinataria), (2, Rh)), Remitente, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.DestinatarioEnCadena, conflicto);
    }

    [Fact]
    public void destinataria_con_suplente_se_sustituye()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Destinataria), (2, Rh)), Remitente, Destinataria,
            new Dictionary<long, long> { [Destinataria] = Suplente });
        Assert.Equal(ConflictoEnvio.Ninguno, conflicto);
        Assert.Equal(Cadena((1, Suplente), (2, Rh)), pasos);
    }

    [Fact]
    public void remitente_y_destinataria_sin_suplente_reporta_primero_al_remitente()
    {
        var (_, conflicto) = CadenaEnvio.Resolver(Cadena((1, Destinataria), (2, Rh)), Rh, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.RemitenteEnCadena, conflicto);
    }

    [Fact]
    public void suplente_que_es_la_destinataria_es_conflicto()
    {
        var (_, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh)), Rh, Destinataria,
            new Dictionary<long, long> { [Rh] = Destinataria });
        Assert.Equal(ConflictoEnvio.RemitenteEnCadena, conflicto);
    }

    [Fact]
    public void suplente_que_es_el_remitente_es_conflicto()
    {
        var (_, conflicto) = CadenaEnvio.Resolver(Cadena((1, Destinataria), (2, Rh)), Remitente, Destinataria,
            new Dictionary<long, long> { [Destinataria] = Remitente });
        Assert.Equal(ConflictoEnvio.DestinatarioEnCadena, conflicto);
    }

    [Fact]
    public void lista_vacia_es_sin_pasos()
    {
        var (pasos, conflicto) = CadenaEnvio.Resolver([], Remitente, Destinataria, SinSuplentes);
        Assert.Equal(ConflictoEnvio.SinPasos, conflicto);
        Assert.Empty(pasos);
    }

    [Fact]
    public void sustitucion_que_repite_aprobador_en_el_mismo_orden_deja_un_solo_paso()
    {
        // Paso 2 con dos aprobadores (Rh y Suplente): Rh es el remitente y su suplente ya esta en el mismo orden.
        var (pasos, conflicto) = CadenaEnvio.Resolver(Cadena((1, Jefa), (2, Rh), (2, Suplente)), Rh, Destinataria,
            new Dictionary<long, long> { [Rh] = Suplente });
        Assert.Equal(ConflictoEnvio.Ninguno, conflicto);
        Assert.Equal(Cadena((1, Jefa), (2, Suplente)), pasos);
    }
}
