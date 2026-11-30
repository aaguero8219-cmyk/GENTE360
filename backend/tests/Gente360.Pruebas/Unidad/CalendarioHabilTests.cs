using Gente360.Dominio.Vacaciones;

namespace Gente360.Pruebas.Unidad;

public class CalendarioHabilTests
{
    private static DateOnly F(string s) => DateOnly.Parse(s);
    private static readonly IReadOnlySet<DateOnly> SinFeriados = new HashSet<DateOnly>();

    [Fact]
    public void Semana_completa_son_cinco()
    {
        Assert.Equal(5, CalendarioHabil.DiasHabiles(F("2026-01-05"), F("2026-01-09"), SinFeriados));
        Assert.Equal(5, CalendarioHabil.DiasHabiles(F("2026-01-05"), F("2026-01-11"), SinFeriados));
    }

    [Fact]
    public void Excluye_feriados()
    {
        var feriados = new HashSet<DateOnly> { F("2026-01-07") };
        Assert.Equal(4, CalendarioHabil.DiasHabiles(F("2026-01-05"), F("2026-01-09"), feriados));
    }

    [Fact]
    public void Un_solo_dia_no_habil_es_cero()
    {
        Assert.Equal(0, CalendarioHabil.DiasHabiles(F("2026-01-10"), F("2026-01-10"), SinFeriados));
    }

    [Fact]
    public void Rango_invertido_es_cero()
    {
        Assert.Equal(0, CalendarioHabil.DiasHabiles(F("2026-01-09"), F("2026-01-05"), SinFeriados));
    }
}
