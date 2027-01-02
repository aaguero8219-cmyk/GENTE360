using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;

namespace Gente360.Dominio.Planillas.Motor;

public enum FormaRebajo { MontoFijo, Porcentaje, ParteEmbargable }

public sealed record TramoNombramiento(long NombramientoId, DateOnly Desde, DateOnly Hasta, decimal? ProporcionJornada, decimal? BaseMensual, EsquemaSalarial? EsquemaEscala);

public sealed record ConceptoPago(long ConceptoId, string Codigo, string Nombre, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar, bool PermiteSalarioGlobal, int Orden);

public sealed record ComponenteTramo(long ComponenteId, DateOnly Desde, DateOnly Hasta, decimal? MontoMensual, EstadoPlusPuesto? EstadoInc34, ConceptoPago? Concepto);

public sealed record CarreraTramo(DateOnly Desde, DateOnly Hasta, decimal Puntos, decimal ValorPunto, ConceptoPago Concepto);

public sealed record PagoManual(long NovedadId, DateOnly FechaRige, decimal Monto, ConceptoPago Concepto);

public sealed record RebajoInsumo(long RebajoId, ConceptoPago Concepto, ClaseRebajo Clase, FormaRebajo Forma, decimal? MontoMensual, decimal? Tasa, decimal? SaldoInicial, DateOnly RecibidoEn, DateOnly Desde, DateOnly Hasta, decimal? MinimoInembargableAlRecibir);

public sealed record InsumosPersona(
    long PersonaId,
    IReadOnlyList<TramoNombramiento> Nombramientos,
    EsquemaSalarial? EsquemaPerfil,
    ConceptoPago ConceptoBase,
    IReadOnlyList<ComponenteTramo> Componentes,
    IReadOnlyList<CarreraTramo> Carrera,
    IReadOnlyList<PagoManual> PagosManuales,
    int CreditosHijo,
    int CreditosConyuge,
    bool TieneCuenta,
    IReadOnlyList<RebajoInsumo> Rebajos,
    decimal BaseRentaQuincenaAnterior = 0,
    decimal RentaRetenidaMes = 0,
    bool QuincenaAnteriorSinCalcular = false,
    string? ErrorInsumos = null,
    bool QuincenaAnteriorConError = false);
