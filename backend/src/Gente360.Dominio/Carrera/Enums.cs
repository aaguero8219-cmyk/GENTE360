namespace Gente360.Dominio.Carrera;

/// <summary>Regimen de carrera profesional de la institucion (Inc 27).</summary>
public enum RegimenCarrera { AutoridadPresupuestaria, ServicioCivil, ReglamentoPropio }

/// <summary>Activacion del modulo: Inactivo, SoloHistorico (migracion/consulta) o Completo (flujo vivo).</summary>
public enum ModoActivacionCarrera { Inactivo, SoloHistorico, Completo }

/// <summary>Origen del financiamiento de un curso (Inc 27). SinDeclarar es el valor de las filas historicas (bool false).</summary>
public enum OrigenFinanciamiento { SinDeclarar, Propio, InstitucionPublica, ActividadGratuita }

/// <summary>Procedencia de un reconocimiento de carrera: aprobado en el sistema, migrado del historico o de otra institucion.</summary>
public enum OrigenReconocimiento { Local, Migrado, OtraInstitucion }

/// <summary>Estado del reconocimiento: Vigente paga puntos; Historico ya no; Anulado nunca debio existir.</summary>
public enum EstadoReconocimiento { Vigente, Historico, Anulado }

/// <summary>Causa por la que un reconocimiento deja de estar vigente.</summary>
public enum CausaCierre { Vencimiento, TituloRequisito, PerdidaAfinidad, SalarioGlobal, FinRelacion, Anulacion }

/// <summary>Modalidad del curso que genera horas para el saldo de la persona.</summary>
public enum ModalidadCurso { Aprovechamiento, Participacion }

/// <summary>Tipo de novedad que la carrera profesional entrega a planilla (Inc 27).</summary>
public enum TipoNovedad { Alta, Baja, Cambio }

/// <summary>Estado de entrega de una novedad a planilla: solo transiciona Pendiente a Entregada.</summary>
public enum EstadoEntrega { Pendiente, Entregada }

/// <summary>Calificacion de la evaluacion anual del desempeno (insumo por CSV). Ordenada de menor a mayor: "Muy Bueno" o superior habilita el ajuste del ano siguiente (spec 11).</summary>
public enum CalificacionEvaluacion { Deficiente = 0, Regular = 1, Bueno = 2, MuyBueno = 3, Excelente = 4 }

/// <summary>Decision del control de salario global sobre unos puntos nuevos (spec 11).</summary>
public enum DecisionGlobal { Permite, NoRecibePuntos, BloqueaNuevos, PasaASalarioGlobal, RemiteAResolucion, ReferenciaVencida, SinDatos }
