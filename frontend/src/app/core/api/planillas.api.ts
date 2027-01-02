import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

/** Las cifras viajan SIEMPRE como texto con punto decimal (la API rechaza numeros JSON): nunca pasan por double. */
export type TipoParametro = 'Tasa' | 'Monto' | 'Tramos';
/** 'Anulado' solo aplica a perfiles de pago: un perfil aprobado solo se anula al revertirse un traslado a salario global. */
export type EstadoPropuesta = 'Propuesto' | 'Aprobado' | 'Rechazado' | 'Anulado';
export interface Tramo { desde: string; hasta: string | null; tasa: string }
export interface ValorParametro { tasa?: string; monto?: string; tramos?: Tramo[] }

export interface PropuestaParametro {
  codigo: string; tipo: TipoParametro; valor: ValorParametro; vigenteDesde: string; vigenteHasta: string | null; norma: string;
}

export interface Parametro {
  id: number; codigo: string; tipo: TipoParametro; valor: ValorParametro; vigenteDesde: string; vigenteHasta: string | null;
  norma: string; estado: EstadoPropuesta; propuestoPor: number; propuestoEn: string; resueltoPor: number | null; resueltoEn: string | null;
}

/** Excepcion institucional: requiereRevision = cambio el nacional del mismo codigo despues de aprobarla. */
export interface ParametroInstitucion extends Parametro { requiereRevision: boolean }

/** Valor que rige en una fecha para la institucion: su excepcion aprobada o, si no hay, el nacional aprobado. */
export interface ParametroVigente {
  codigo: string; tipo: TipoParametro; valor: ValorParametro; origen: 'Nacional' | 'Institucion'; vigenteDesde: string;
  vigenteHasta: string | null; norma: string; requiereRevision: boolean;
}

export interface ResultadoImportacion { creados: number; omitidos: number }

export type TipoInstitucionPublica = 'GobiernoCentral' | 'Autonoma' | 'Semiautonoma' | 'Municipalidad';
export type FrecuenciaPago = 'Semanal' | 'Bisemanal' | 'Quincenal' | 'Mensual';

export interface ConfiguracionPlanilla {
  tipoInstitucion: TipoInstitucionPublica | null; aguinaldoMesInicio: number | null; aguinaldoValidado: boolean;
  frecuenciaPago: FrecuenciaPago | null; redondeoDecimales: number | null;
  /** Solo con frecuencia Mensual. */
  adelantoQuincenal: boolean;
  /** Usuario que valida los creditos fiscales. */
  responsableCreditosId: number | null; responsableCreditos: string | null;
}

export interface RevisorPlanilla { id: number; nombre: string }

/** PUT: null u omitido = sin cambio; lo enviado queda validado por la institucion. */
export interface CambioConfiguracion {
  tipoInstitucion?: TipoInstitucionPublica | null; aguinaldoMesInicio?: number | null;
  frecuenciaPago?: FrecuenciaPago | null; redondeoDecimales?: number | null;
  adelantoQuincenal?: boolean; responsableCreditosId?: number;
}

export interface PendientePlanilla { codigo: string; mensaje: string; referencia?: string | null }

export interface EstadoPlanillas { moduloActivo: boolean; ver: boolean; calcular: boolean; configurar: boolean; revisar: boolean }

export type NaturalezaConcepto = 'Pago' | 'Rebajo' | 'CargaPatronal';
/** De donde llegan los datos del concepto. Todo origen distinto de General es unico y ningun plus puede usarlo. */
export type OrigenConcepto = 'General' | 'CarreraProfesional' | 'SalarioBase' | 'SalarioGlobal';
export type TipoCalculo = 'MontoMensual' | 'Porcentaje' | 'CantidadPorValor';

/** Datos versionables. Los efectos son obligatorios: la API responde 400 si alguno falta (nunca asume false). */
export interface PropuestaVersion {
  cotiza: boolean; gravaRenta: boolean; sumaAguinaldo: boolean; sumaSalarioEscolar: boolean; permiteSalarioGlobal: boolean;
  tipoCalculo: TipoCalculo; parametroCodigo: string | null; orden: number; norma: string; vigenteDesde: string; vigenteHasta: string | null;
}

export type ClaseRebajo = 'PensionAlimentaria' | 'Embargo' | 'Voluntario';
export interface PropuestaConcepto extends PropuestaVersion {
  codigo: string; nombre: string; naturaleza: NaturalezaConcepto; origen: OrigenConcepto; claseRebajo?: ClaseRebajo | null;
}

export interface VersionConcepto extends PropuestaVersion {
  id: number; version: number; estado: EstadoPropuesta; propuestoPor: number; propuestoEn: string;
  resueltoPor: number | null; resueltoEn: string | null;
}

export interface Concepto {
  id: number; codigo: string; nombre: string; naturaleza: NaturalezaConcepto; origen: OrigenConcepto; claseRebajo?: ClaseRebajo | null; versiones: VersionConcepto[]; vigente: VersionConcepto | null;
}

export interface ModuloPlanillas { activo: boolean; modulosJson: string }

/** Pluses salariales (RQ 08-17 / 08-18): tipo y Tabla de Estructura de Plus. */
export type TipoPlus = 'Anios' | 'Cantidad' | 'Puntos';
export type TipoDatoColumna = 'Numerico' | 'Monetario' | 'Texto' | 'MontoOPorcentaje' | 'CantidadDeMontoOPorcentaje';
export interface ColumnaPlus { id: number; nombre: string; tipoDato: TipoDatoColumna; orden: number }
/** Solo un plus Listo puede pagarse: su concepto tiene una version aprobada que rige hoy. */
export type EstadoPagoPlus = 'SinConcepto' | 'ConceptoNoVigente' | 'Listo';
export interface ConceptoVinculado { id: number; codigo: string; nombre: string; vigente: boolean }
export interface Plus {
  id: number; codigo: string; descripcion: string; tipo: TipoPlus; activo: boolean; columnas: ColumnaPlus[];
  concepto: ConceptoVinculado | null; estadoPago: EstadoPagoPlus;
}
export interface AltaPlus { codigo: string; descripcion: string; tipo: TipoPlus }
export interface EdicionPlus { descripcion: string; tipo: TipoPlus; activo: boolean }
export interface ColumnaEstructura { id?: number; nombre: string; tipoDato: TipoDatoColumna }

/** Inc 33: calendario, esquema salarial, cuenta de pago y creditos fiscales. Las fechas viajan como YYYY-MM-DD. */
export interface PeriodoPago {
  id: number; anio: number; numero: number; frecuencia: FrecuenciaPago; desde: string; hasta: string; corteNovedades: string;
  fechaAdelanto: string | null; fechaPago: string; estado: 'Abierto' | 'Cerrado';
}
export interface GeneracionPeriodos { anio: number; inicio: string | null; diasPagoAntes: number; diasCorteAntes: number }

export type EsquemaSalarial = 'Compuesto' | 'Global';
interface Insumo { id: number; respaldo: string; vigenteDesde: string; vigenteHasta: string | null; estado: EstadoPropuesta; propuestoEn: string; motivoRechazo: string | null }
export interface PerfilPago extends Insumo { esquema: EsquemaSalarial; propuestoPor: number; motivoAnulacion?: string | null }
export interface CuentaPago extends Insumo { ultimos4: string }
export type TipoCredito = 'Hijo' | 'Conyuge';
export interface CreditoFiscal extends Insumo { tipo: TipoCredito; dependiente: string | null }

export interface PersonaPlanilla { id: number; nombre: string; identificacion: string; esquema: EsquemaSalarial | null; tieneCuenta: boolean; creditos: number; pendientes: number }
export interface PaginaPersonasPlanilla { total: number; pagina: number; personas: PersonaPlanilla[] }
export interface PersonaPlanillaDetalle {
  id: number; nombre: string; identificacion: string; puesto: string | null; plaza: string | null; esquemaSugerido: EsquemaSalarial | null;
  perfiles: PerfilPago[]; cuentas: CuentaPago[]; creditos: CreditoFiscal[];
}

export interface PorRevisar {
  tipo: 'perfil' | 'cuenta' | 'credito' | 'componente' | 'rebajo' | 'lote_rebajos'; id: number; personaId: number; persona: string; detalle: string; respaldo: string;
  vigenteDesde: string; propuestoEn: string; /** Por que quien consulta no puede resolverla; null = puede. */
  impedimento: string | null; alertas: string[];
}

/** Plus reconocido a una persona (Inc 33.2). Cantidad y monto viajan como texto con punto decimal. */
export interface ComponentePlus {
  id: number; plusId: number; codigoPlus: string; tipoPlus: string; cantidad: string; monto: string | null; respaldo: string;
  vigenteDesde: string; vigenteHasta: string | null; estado: EstadoPropuesta; propuestoPor: number; propuestoEn: string; motivoRechazo: string | null;
}
export interface PropuestaComponente { plusId: number; cantidad: string; monto: string | null; respaldo: string; vigenteDesde: string }

export type EstadoNovedad = 'Recibida' | 'Sustituida' | 'Error' | 'Propuesta' | 'Aprobada' | 'Rechazada' | 'Anulada';
export interface Novedad {
  id: number; personaId: number; persona: string; origen: string; origenId: string; version: number; tipo: string; fechaRige: string;
  detalle: unknown; conceptoId: number | null; monto: string | null; cantidad: string | null; estado: EstadoNovedad; mensaje: string | null;
  registradoPor: number | null;
}
export interface FiltroNovedades { desde?: string; hasta?: string; estado?: string }
export interface RegistroNovedad { personaId: number; conceptoId: number; fechaRige: string; monto?: string; cantidad?: string; motivo: string }
export interface ResultadoSincronizacion { nuevas: number; versionadas: number; sinCambio: number; conError: number }
export type SeveridadDato = 'Bloquea' | 'Alerta';
export interface DatoFaltante { codigo: string; severidad: SeveridadDato; personaId: number | null; persona: string | null; mensaje: string; referencia: string | null }

export interface DependienteCredito { identificacion: string; nombre: string; tipo: TipoCredito }
export interface MiPlanilla {
  cuentaVigente: CuentaPago | null; cuentaPendiente: CuentaPago | null; cuentaRechazada: CuentaPago | null;
  creditos: CreditoFiscal[]; dependientes: DependienteCredito[];
}

export interface ValorPuestoEntrada { columnaId: number; modo?: 'Monto' | 'Porcentaje'; numero?: string; texto?: string }
/** Escala salarial (Inc 32). Los montos viajan como numero (colones con 2 decimales). */
export type TipoAumento = 'Monto' | 'Porcentaje';
export type EstadoEscala = 'Borrador' | 'PorAprobar' | 'Aprobada' | 'Rechazada' | 'Anulada';
export interface EscalaResumen {
  id: number; numero: number; estado: EstadoEscala; fechaAplicacion: string | null; aplicaSalarioGlobal: boolean; lineas: number;
  creadaPor: number; enviadaPor: number | null;
}
export interface LineaEscala {
  id: number; categoriaSalarialId: number; codigo: string; profesional: boolean; tipo: 'BaseMasPluses' | 'Global';
  montoBaseAnterior: number | null; montoGlobalAnterior: number | null; montoBase: number | null; montoGlobal: number | null; ajustadaAMano: boolean;
}
export interface EscalaDetalle {
  id: number; numero: number; estado: EstadoEscala; fechaAplicacion: string | null; aplicaSalarioGlobal: boolean;
  tipoAumentoProfesional: TipoAumento | null; valorAumentoProfesional: number | null;
  tipoAumentoNoProfesional: TipoAumento | null; valorAumentoNoProfesional: number | null;
  escalaBaseId: number | null; resolucion: string | null; observacion: string | null; motivoRechazo: string | null;
  creadaPor: number; creadaEn: string; enviadaPor: number | null; enviadaEn: string | null;
  resueltaPor: number | null; resueltaEn: string | null; anuladaPor: number | null; anuladaEn: string | null; lineas: LineaEscala[];
}
/** Acciones de personal de una escala aprobada (Inc 38). Montos como texto "0.00". */
export interface AccionEscala {
  accionId: number; personaId: number; persona: string; nombramientoId: number; clase: string; resultado: string; estadoAccion: string;
  esquemaAnterior: string; esquemaNuevo: string; montoAnterior: string; montoNuevo: string; compuestoAnterior: string | null;
  compuestoProyectado: string | null; montoGlobalCategoria: string | null; rigeDesde: string; aplicadoEn: string | null;
  anuladoEn: string | null; motivo: string | null;
  /** Motivo propio de la fila anulada (reversion de un aumento ya aplicado); opcional por compatibilidad. */
  motivoAnulacion?: string | null;
}
/** Persona a la que no se le genero la accion de la escala, con su motivo (sin montos). */
export interface NoGeneradaEscala { personaId: number; persona: string; nombramientoId: number; motivo: string; mensaje: string }
export interface AccionesEscala {
  escalaId: number; numero: number; generable: boolean;
  avance: { generadas: number; pendientesEnviar: number; enFirma: number; pendientesAplicar: number; aplicadas: number; anuladas: number };
  acciones: AccionEscala[];
  noGeneradas: NoGeneradaEscala[];
}
/**
 * Resultado de "Generar acciones". fallidas/personasFallidas: personas cuya accion rechazo la base al generarla
 * (motivo error_al_generar; ya cuentan en noGeneradas). Opcionales por compatibilidad con respuestas viejas.
 */
export interface GeneracionAccionesEscala {
  generadas: number; yaExistian: number; noGeneradas: number; fallidas?: number; personasFallidas?: NoGeneradaEscala[];
}

/** Texto del motivo de una persona sin accion: error_al_generar se explica aqui (con como reintentar); el resto, el mensaje del servidor. */
export const MOTIVO_NO_GENERADA: Readonly<Record<string, string>> = {
  error_al_generar:
    'No se pudo registrar la acci\u00f3n de la persona: la base de datos rechaz\u00f3 sus datos. Revise sus datos salariales y vuelva a ' +
    'pulsar \u00abGenerar acciones\u00bb; si persiste, avise a soporte.',
};
export function textoMotivoNoGenerada(n: Pick<NoGeneradaEscala, 'motivo' | 'mensaje'>): string {
  return MOTIVO_NO_GENERADA[n.motivo] ?? (n.mensaje || n.motivo);
}
export interface ArmadoEscala {
  fechaAplicacion: string | null; aplicaSalarioGlobal: boolean; tipoProfesional: TipoAumento | null; valorProfesional: number | null;
  tipoNoProfesional: TipoAumento | null; valorNoProfesional: number | null; resolucion: string | null; observacion: string | null;
}

export type FormaRebajo = 'MontoFijo' | 'Porcentaje' | 'ParteEmbargable';
/** Rebaja de la persona (Inc 35). Monto, tasa (decimal, 0.05 = 5 %) y saldo viajan como texto con punto decimal. */
export interface RebajoPersona {
  id: number; conceptoId: number; codigoConcepto: string; clase: ClaseRebajo | null; forma: FormaRebajo; monto: string | null; tasa: string | null;
  saldoInicial: string | null; beneficiarioNombre: string; beneficiarioIdentificacion: string; referencia: string | null; recibidoEn: string;
  respaldo: string; vigenteDesde: string; vigenteHasta: string | null; estado: EstadoPropuesta; propuestoPor: number; propuestoEn: string;
  motivoRechazo: string | null; loteId: number | null;
}
export interface PropuestaRebajo {
  conceptoId: number; forma: FormaRebajo; monto: string | null; tasa: string | null; saldoInicial: string | null; beneficiarioNombre: string;
  beneficiarioIdentificacion: string; referencia: string | null; recibidoEn: string; respaldo: string; vigenteDesde: string; vigenteHasta: string | null;
}
/** Rebaja de un lote, con la persona a la que se le descuenta: lo que quien revisa necesita ver para aprobar el lote. */
export interface RebajoLote extends RebajoPersona { personaId: number; persona: string; personaIdentificacion: string }
export interface ErrorFilaLote { fila: number; columna: string; mensaje: string }
export interface LoteRebajos {
  id: number; nombreArchivo: string; filasLeidas: number; filasValidas: number; filasError: number; estado: 'Cargado' | 'Aprobado' | 'Rechazado';
  cargadoPor: number; cargadoEn: string; resueltoPor: number | null; resueltoEn: string | null; motivoRechazo: string | null; errores: ErrorFilaLote[];
}

export type EstadoCorrida = 'Pendiente' | 'EnProceso' | 'Terminada' | 'Sustituida' | 'Anulada' | 'Fallida';
export interface Corrida {
  id: number; periodoId: number; estado: EstadoCorrida; total: number; listas: number; versionMotor: string; solicitadaPor: number; solicitadaEn: string;
  iniciadaEn: string | null; terminadaEn: string | null; anuladaPor: number | null; anuladaEn: string | null; intentos: number;
  codigoError: string | null; mensajeError: string | null; proximoIntentoEn: string | null;
}
export interface AlertaResultado { codigo: string; mensaje: string }
/** Todas las cifras son texto con punto decimal: el front las muestra, nunca las calcula. */
export interface ResultadoResumen {
  id: number; personaId: number; nombre: string; identificacion: string; bruto: string; rebajasLey: string; otrasRebajas: string; neto: string;
  cargasPatronales: string; conError: boolean; codigoError: string | null; mensajeError: string | null; requiereRevision: boolean; alertas: AlertaResultado[];
}
export interface TotalesCorrida {
  personas: number; conError: number; requierenRevision: number; bruto: string; cargasPersona: string; renta: string; rebajasLey: string;
  otrasRebajas: string; neto: string; cargasPatronales: string;
}
export interface PaginaResultados { corrida: Corrida; pagina: number; tamanoPagina: number; totalFiltrado: number; totales: TotalesCorrida; resultados: ResultadoResumen[] }
export interface LineaResultado {
  orden: number; clase: string; origen: string; descripcion: string; base: string | null; cantidad: string | null; tasa: string | null; monto: string;
  montoSolicitado: string | null; explicacion: string; cotiza: boolean; gravaRenta: boolean; sumaAguinaldo: boolean; sumaSalarioEscolar: boolean; diferencia: string | null;
}
export interface GrupoLineas { clase: string; lineas: LineaResultado[]; total: string }
export interface DetalleResultado {
  id: number; corridaId: number; estadoCorrida: EstadoCorrida; periodoId: number; personaId: number; nombre: string; identificacion: string; bruto: string;
  cargasPersona: string; renta: string; otrasRebajas: string; neto: string; cargasPatronales: string; conError: boolean; codigoError: string | null;
  mensajeError: string | null; requiereRevision: boolean; alertas: AlertaResultado[]; grupos: GrupoLineas[]; corridaAnteriorId: number | null;
  lineasRetiradas: LineaResultado[];
}

/** Cimientos de planilla (Inc 28): normativa nacional (plataforma), configuracion, excepciones y conceptos (institucion). */
@Injectable({ providedIn: 'root' })
export class PlanillasApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  estado(): Promise<EstadoPlanillas> { return this.api.get('/planillas/estado'); }

  // Normativa nacional: solo administracion de la plataforma.
  normativa(): Promise<Parametro[]> { return this.api.get('/plataforma/planillas/parametros'); }
  proponerNacional(p: PropuestaParametro): Promise<Parametro> { return this.api.post('/plataforma/planillas/parametros', p); }
  importarNacionales(lista: PropuestaParametro[]): Promise<ResultadoImportacion> {
    return this.api.post('/plataforma/planillas/parametros/importar', lista);
  }
  aprobarNacional(id: number): Promise<Parametro> { return this.api.post(`/plataforma/planillas/parametros/${id}/aprobar`, null); }
  rechazarNacional(id: number): Promise<Parametro> { return this.api.post(`/plataforma/planillas/parametros/${id}/rechazar`, null); }

  // Activacion del modulo en una institucion (plataforma), con sus dos personas custodias.
  activarModulo(institucionId: number, activo: boolean, custodios: string[]): Promise<ModuloPlanillas> {
    return this.api.put(`/plataforma/instituciones/${institucionId}/modulos/planillas`, { activo, custodios });
  }

  // Configuracion institucional.
  configuracion(): Promise<ConfiguracionPlanilla> { return this.api.get('/planillas/configuracion'); }
  guardarConfiguracion(c: CambioConfiguracion): Promise<ConfiguracionPlanilla> { return this.api.put('/planillas/configuracion', c); }
  revisores(): Promise<RevisorPlanilla[]> { return this.api.get('/planillas/configuracion/revisores'); }
  pendientes(): Promise<PendientePlanilla[]> { return this.api.get('/planillas/configuracion/pendientes'); }

  // Excepciones institucionales a los parametros nacionales.
  /** fecha YYYY-MM-DD; sin fecha, la API usa hoy en Costa Rica. */
  vigentes(fecha?: string): Promise<ParametroVigente[]> {
    return this.api.get(`/planillas/parametros/vigentes${fecha ? `?fecha=${encodeURIComponent(fecha)}` : ''}`);
  }
  excepciones(): Promise<ParametroInstitucion[]> { return this.api.get('/planillas/parametros'); }
  proponerExcepcion(p: PropuestaParametro): Promise<ParametroInstitucion> { return this.api.post('/planillas/parametros', p); }
  aprobarExcepcion(id: number): Promise<ParametroInstitucion> { return this.api.post(`/planillas/parametros/${id}/aprobar`, null); }
  rechazarExcepcion(id: number): Promise<ParametroInstitucion> { return this.api.post(`/planillas/parametros/${id}/rechazar`, null); }

  // Conceptos versionados.
  conceptos(): Promise<Concepto[]> { return this.api.get('/planillas/conceptos'); }
  crearConcepto(p: PropuestaConcepto): Promise<Concepto> { return this.api.post('/planillas/conceptos', p); }
  proponerVersion(conceptoId: number, p: PropuestaVersion): Promise<VersionConcepto> {
    return this.api.post(`/planillas/conceptos/${conceptoId}/versiones`, p);
  }
  aprobarVersion(id: number): Promise<VersionConcepto> { return this.api.post(`/planillas/conceptos/versiones/${id}/aprobar`, null); }
  rechazarVersion(id: number): Promise<VersionConcepto> { return this.api.post(`/planillas/conceptos/versiones/${id}/rechazar`, null); }

  // Calendario de pagos.
  periodos(anio?: number): Promise<PeriodoPago[]> { return this.api.get(`/planillas/periodos${anio ? `?anio=${anio}` : ''}`); }
  generarPeriodos(g: GeneracionPeriodos): Promise<PeriodoPago[]> { return this.api.post('/planillas/periodos/generar', g); }
  ajustarPeriodo(id: number, corteNovedades: string, fechaPago: string, fechaAdelanto: string | null): Promise<PeriodoPago> {
    return this.api.put(`/planillas/periodos/${id}`, { corteNovedades, fechaPago, fechaAdelanto });
  }

  // Personas de planilla y revision de insumos.
  personas(q: string, pagina: number): Promise<PaginaPersonasPlanilla> {
    return this.api.get(`/planillas/personas?q=${encodeURIComponent(q)}&pagina=${pagina}`);
  }
  persona(id: number): Promise<PersonaPlanillaDetalle> { return this.api.get(`/planillas/personas/${id}`); }
  proponerPerfil(id: number, esquema: EsquemaSalarial, respaldo: string, vigenteDesde: string): Promise<PerfilPago> {
    return this.api.post(`/planillas/personas/${id}/perfiles`, { esquema, respaldo, vigenteDesde });
  }
  porRevisar(): Promise<PorRevisar[]> { return this.api.get('/planillas/revision'); }
  /** propuestoEn identifica la version revisada; iban solo aplica a cuentas (se copia del documento de respaldo). */
  aprobarInsumo(x: PorRevisar, iban: string | null): Promise<void> {
    // Un lote de rebajas se resuelve completo, por su propia ruta (sin propuestoEn ni persona).
    if (x.tipo === 'lote_rebajos') return this.aprobarLote(x.id);
    return this.api.post(`/planillas/revision/${x.tipo}/${x.id}/aprobar`, { propuestoEn: x.propuestoEn, iban });
  }
  rechazarInsumo(x: PorRevisar, motivo: string): Promise<void> {
    if (x.tipo === 'lote_rebajos') return this.rechazarLote(x.id, motivo);
    return this.api.post(`/planillas/revision/${x.tipo}/${x.id}/rechazar`, { propuestoEn: x.propuestoEn, motivo });
  }

  // Pluses reconocidos a la persona. Aprobar y rechazar van por la bandeja (porRevisar).
  componentes(personaId: number): Promise<ComponentePlus[]> { return this.api.get(`/planillas/personas/${personaId}/componentes`); }
  proponerComponente(personaId: number, p: PropuestaComponente): Promise<ComponentePlus> {
    return this.api.post(`/planillas/personas/${personaId}/componentes`, p);
  }
  /** hasta es EXCLUSIVO (primer dia sin el plus). */
  cerrarComponente(id: number, hasta: string): Promise<ComponentePlus> { return this.api.post(`/planillas/componentes/${id}/cerrar`, { hasta }); }

  // Novedades y datos faltantes.
  novedades(f: FiltroNovedades = {}): Promise<Novedad[]> {
    const q = new URLSearchParams();
    if (f.desde) q.set('desde', f.desde);
    if (f.hasta) q.set('hasta', f.hasta);
    if (f.estado) q.set('estado', f.estado);
    const t = q.toString();
    return this.api.get(`/planillas/novedades${t ? '?' + t : ''}`);
  }
  registrarNovedad(r: RegistroNovedad): Promise<Novedad> { return this.api.post('/planillas/novedades', r); }
  sincronizarNovedades(): Promise<ResultadoSincronizacion> { return this.api.post('/planillas/novedades/sincronizar', null); }
  anularNovedad(id: number): Promise<Novedad> { return this.api.post(`/planillas/novedades/${id}/anular`, null); }
  aprobarNovedad(id: number): Promise<Novedad> { return this.api.post(`/planillas/novedades/${id}/aprobar`, null); }
  rechazarNovedad(id: number): Promise<Novedad> { return this.api.post(`/planillas/novedades/${id}/rechazar`, null); }
  datosFaltantes(): Promise<DatoFaltante[]> { return this.api.get('/planillas/datos-faltantes'); }

  // Autoservicio: solo datos de quien consulta. La cuenta exige confirmar la clave.
  miPlanilla(): Promise<MiPlanilla> { return this.api.get('/planillas/mi-planilla'); }
  registrarCuenta(iban: string, respaldo: string): Promise<CuentaPago> { return this.stepUp.post('/planillas/mi-planilla/cuenta', { iban, respaldo }); }
  declararCredito(d: DependienteCredito, respaldo: string, vigenteDesde: string): Promise<CreditoFiscal> {
    return this.api.post('/planillas/mi-planilla/creditos', { tipo: d.tipo, identificacion: d.identificacion, respaldo, vigenteDesde });
  }
  cerrarCredito(id: number, hasta: string): Promise<CreditoFiscal> { return this.api.post(`/planillas/mi-planilla/creditos/${id}/cerrar`, { hasta }); }

  // Pluses salariales y su estructura.
  pluses(): Promise<Plus[]> { return this.api.get('/planillas/pluses'); }
  plus(id: number): Promise<Plus> { return this.api.get(`/planillas/pluses/${id}`); }
  crearPlus(body: AltaPlus): Promise<Plus> { return this.api.post('/planillas/pluses', body); }
  editarPlus(id: number, body: EdicionPlus): Promise<Plus> { return this.api.put(`/planillas/pluses/${id}`, body); }
  vincularConcepto(id: number, conceptoId: number): Promise<Plus> { return this.api.put(`/planillas/pluses/${id}/concepto`, { conceptoId }); }
  quitarConcepto(id: number): Promise<Plus> { return this.api.delete(`/planillas/pluses/${id}/concepto`); }
  /** Reemplaza TODA la estructura; el servidor asigna el orden segun la posicion. [] la vacia. */
  guardarEstructura(id: number, columnas: ColumnaEstructura[]): Promise<Plus> {
    return this.api.put(`/planillas/pluses/${id}/estructura`, { columnas });
  }

  // Valores de un plus en un puesto (Inc 34).
  guardarValoresPuesto(plazaId: number, plusId: number, c: { vigenteDesde: string; valores: ValorPuestoEntrada[] }): Promise<void> {
    return this.api.put(`/planillas/puestos/${plazaId}/pluses/${plusId}/valores`, c);
  }
  /** hasta es EXCLUSIVO (primer dia sin el valor); igual al inicio = anular. Cuerpo { hasta }. */
  cerrarValorPuesto(plazaId: number, plusId: number, valorId: number, hasta: string): Promise<void> {
    return this.api.post(`/planillas/puestos/${plazaId}/pluses/${plusId}/valores/${valorId}/cerrar`, { hasta });
  }
  // Escala salarial (Inc 32). Aprobar y rechazar exigen confirmar la clave (step-up).
  escalas(): Promise<EscalaResumen[]> { return this.api.get('/planillas/escalas'); }
  escala(id: number): Promise<EscalaDetalle> { return this.api.get(`/planillas/escalas/${id}`); }
  armarEscala(d: ArmadoEscala): Promise<EscalaDetalle> { return this.api.post('/planillas/escalas', d); }
  editarEscala(id: number, d: ArmadoEscala): Promise<EscalaDetalle> { return this.api.put(`/planillas/escalas/${id}`, d); }
  ajustarLinea(id: number, lineaId: number, d: { montoBase: number | null; montoGlobal: number | null }): Promise<EscalaDetalle> {
    return this.api.put(`/planillas/escalas/${id}/lineas/${lineaId}`, d);
  }
  enviarEscala(id: number): Promise<EscalaDetalle> { return this.api.post(`/planillas/escalas/${id}/enviar`, null); }
  anularEscala(id: number): Promise<EscalaDetalle> { return this.api.post(`/planillas/escalas/${id}/anular`, null); }
  aprobarEscala(id: number): Promise<EscalaDetalle> { return this.stepUp.post(`/planillas/escalas/${id}/aprobar`, {}); }
  rechazarEscala(id: number, motivo: string): Promise<EscalaDetalle> { return this.stepUp.post(`/planillas/escalas/${id}/rechazar`, { motivo }); }

  // Rebajas de la persona (Inc 35). Aprobar o rechazar una suelta va por la bandeja (porRevisar); un lote, por su ruta.
  rebajos(personaId: number): Promise<RebajoPersona[]> { return this.api.get(`/planillas/personas/${personaId}/rebajos`); }
  proponerRebajo(personaId: number, p: PropuestaRebajo): Promise<RebajoPersona> { return this.api.post(`/planillas/personas/${personaId}/rebajos`, p); }
  /** hasta es EXCLUSIVO (primer dia sin la rebaja). */
  cerrarRebajo(id: number, hasta: string): Promise<RebajoPersona> { return this.api.post(`/planillas/rebajos/${id}/cerrar`, { hasta }); }
  lote(id: number): Promise<LoteRebajos> { return this.api.get(`/planillas/rebajos/lotes/${id}`); }
  rebajosLote(id: number): Promise<RebajoLote[]> { return this.api.get(`/planillas/rebajos/lotes/${id}/rebajos`); }
  cargarLote(archivo: File): Promise<LoteRebajos> {
    const datos = new FormData();
    datos.append('archivo', archivo);
    return this.api.post('/planillas/rebajos/lotes', datos);
  }
  aprobarLote(id: number): Promise<void> { return this.api.post(`/planillas/revision/rebajos/lotes/${id}/aprobar`, {}); }
  rechazarLote(id: number, motivo: string): Promise<void> { return this.api.post(`/planillas/revision/rebajos/lotes/${id}/rechazar`, { motivo }); }
  plantillaRebajos(): Promise<void> { return this.api.descargar('/planillas/rebajos/plantilla', 'plantilla-rebajos.csv'); }

  // Corridas de precalculo (Inc 35). Ninguna ruta paga.
  corridas(periodoId?: number): Promise<Corrida[]> { return this.api.get(`/planillas/corridas${periodoId ? `?periodoId=${periodoId}` : ''}`); }
  lanzarCorrida(periodoId: number): Promise<Corrida> { return this.api.post('/planillas/corridas', { periodoId }); }
  anularCorrida(id: number): Promise<Corrida> { return this.api.post(`/planillas/corridas/${id}/anular`, null); }
  resultados(corridaId: number, pagina: number, alerta?: string): Promise<PaginaResultados> {
    const q = new URLSearchParams({ pagina: String(pagina) });
    if (alerta) q.set('alerta', alerta);
    return this.api.get(`/planillas/corridas/${corridaId}/resultados?${q}`);
  }
  resultado(id: number): Promise<DetalleResultado> { return this.api.get(`/planillas/resultados/${id}`); }

  // Acciones de personal de la escala (Inc 38): ver con planilla.ver; generar con planilla.calcular.
  accionesEscala(id: number): Promise<AccionesEscala> { return this.api.get(`/planillas/escalas/${id}/acciones`); }
  generarAccionesEscala(id: number): Promise<GeneracionAccionesEscala> {
    return this.api.post(`/planillas/escalas/${id}/acciones/generar`, null);
  }
}
