using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;

namespace Gente360.Pruebas.Unidad;

public sealed class ActualizacionDominioTests
{
    [Fact]
    public void Enum_tiene_los_cuatro_estados() =>
        Assert.Equal(new[] { "Solicitada", "Aprobada", "Rechazada", "Cancelada" },
            Enum.GetNames<EstadoSolicitudActualizacion>());

    [Fact]
    public void Solicitud_nace_Solicitada() =>
        Assert.Equal(EstadoSolicitudActualizacion.Solicitada, new SolicitudActualizacionDatos().Estado);

    [Fact]
    public void CambiosDatos_serializa_y_deserializa_solo_lo_presente()
    {
        var c = new CambiosDatos("Ana", null, null, new DateOnly(1990, 5, 1), null, null,
            new[] { new ContactoEmergencia("Luis", "Padre", "8888") }, null);
        var json = JsonSerializer.Serialize(c);
        var r = JsonSerializer.Deserialize<CambiosDatos>(json)!;
        Assert.Equal("Ana", r.Nombre);
        Assert.Null(r.PrimerApellido);
        Assert.Equal(new DateOnly(1990, 5, 1), r.FechaNacimiento);
        Assert.Single(r.ContactosEmergencia!);
        Assert.Null(r.Beneficiarios);
    }

    [Theory]
    [InlineData(60, 40, true)]
    [InlineData(60, 50, false)]
    [InlineData(100, 0, true)]
    public void Porcentajes_de_beneficiarios(int a, int b, bool esperado)
    {
        var c = new CambiosDatos(null, null, null, null, null, null, null,
            new[] { new Beneficiario("A", "1", "Hijo", a), new Beneficiario("B", "2", "Hijo", b) });
        Assert.Equal(esperado, c.PorcentajesBeneficiariosValidos());
        Assert.True(new CambiosDatos(null, null, null, null, null, null, null, null).PorcentajesBeneficiariosValidos());
    }

    [Fact]
    public void Interfaces_existen()
    {
        Assert.True(typeof(ISolicitudActualizacionRepositorio).IsInterface);
        Assert.NotNull(typeof(IPersonaRepositorio).GetMethod("ActualizarDatosAsync"));
    }
}
