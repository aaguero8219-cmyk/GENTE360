import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from '@core/api/api';
import { StepUpService } from '@shared/step-up/step-up.service';

export type ModoActivacion = 'Inactivo' | 'SoloHistorico' | 'Completo';
export type Regimen = 'AutoridadPresupuestaria' | 'ServicioCivil' | 'ReglamentoPropio';

export interface ParametrosCarrera {
  modoActivacion: ModoActivacion; regimen: Regimen | null; tipoAprobacionId: number | null; diasAviso: number[];
  fechaCorteLey9635: string; mesesValidezSalarioReferencia: number; conservarReciboEnDevolucion?: boolean; plazoDevolucionDias?: number;
}
/** Cadena de aprobacion disponible. niveles 0 = sin pasos; ultimoPuedeResolver = alguien del ultimo nivel tiene carrera.resolver. */
export interface CadenaDisponible { id: number; nombre: string; niveles: number; ultimoPuedeResolver: boolean }
export interface ParametrosAlta {
  modoActivacion: string; regimen: string | null; tipoAprobacionId: number | null; diasAviso: number[];
  fechaCorteLey9635: string | null; mesesValidezSalarioReferencia: number | null; conservarReciboEnDevolucion: boolean; plazoDevolucionDias: number;
}

export interface ReglaCarrera {
  id: number; regimen: string; tipoAtestado: string; puntosPorUnidad: number | null; horasPorPunto: number | null;
  maxPuntosPorActividad: number | null; topeTotalCapacitacion: number | null; aniosVigencia: number; norma: string;
  vigenteDesde: string; vigenteHasta: string | null;
}
export type ReglaAlta = Omit<ReglaCarrera, 'id'>;

export interface ValorPunto { id: number; monto: number; resolucion: string; vigenteDesde: string; vigenteHasta: string | null }
export interface ValorPuntoAlta { monto: number; resolucion: string; vigenteDesde: string }

export interface LineaTiempo {
  id: number; tipo: string; origen: string; puntos: number; monto: number; rige: string; ultimoDiaPago: string | null;
  estado: string; sinVencimiento: boolean; sinVencimientoEnRevision: boolean; causaCierre: string | null;
  atestadoTipo?: string | null; atestadoId?: number | null;
}
export interface SaldoHoras { modalidad: string; horasRecibidas: number; horasUsadas: number; horasDisponibles: number; horasPerdidas: number }
export interface MiCarrera {
  personaId: number; puntosVigentes: number; montoReferenciaMensual: number; proximoVencimiento: string | null;
  saldoHoras: SaldoHoras[]; lineaTiempo: LineaTiempo[];
}

export interface FilaVigencia {
  reconocimientoId: number; personaId: number; persona: string; unidadId: number | null; unidad: string | null; tipo: string;
  puntos: number; monto: number; rige: string; ultimoDiaPago: string | null; sinVencimiento: boolean;
}
export interface Vigencia { fecha: string; totalPuntos: number; totalMonto: number; filas: FilaVigencia[] }
export interface GrupoVencimiento { mes: string; unidadId: number | null; unidad: string | null; tipo: string; cantidad: number; puntos: number; monto: number }
export interface Vencimientos { desde: string; hasta: string; totalMonto: number; grupos: GrupoVencimiento[] }

export interface ErrorFila { fila: number; mensaje: string }
export interface FilaMigracion { fila: number; resultado: string; mensaje: string | null; historico: boolean; postLey9635: boolean; generaNovedad: boolean }
export interface ResultadoMigracion {
  validas: number; creados: number; porValidar: number; existentes: number; omitidos: number; historicos: number;
  errores: ErrorFila[]; filas: FilaMigracion[]; alertas: { fila: number; mensaje: string }[];
}
export interface ResultadoSiembra { creados: number; existentes: number; porValidar: number; historicos: number; detalle: string[] }
export interface ResultadoConciliacion {
  diferencias: { cedula: string; puntosGente360: number; puntosPlanilla: number; diferencia: number }[]; errores: ErrorFila[];
}

export interface AtestadoSolicitado { tipo: 'GradoAcademico' | 'Capacitacion'; id: number }
export interface SolicitudCreada { id: number; numero: string; estado: string; fechaRecibo: string; rigeEstimado: string; advertencias?: string[] }
export interface FilaBandeja { id: number; numero: string; personaId: number; persona: string; unidadId: number | null; unidad: string | null; tipo: string; estado: string; fechaRecibo: string; leCorresponde?: boolean }

export interface Juicio { tipo: string; id: number; afin: boolean | null; fundamento: string | null }
export interface RequisitoMano { gradoRequerido: string | null; capacitaciones: string[] | null; fuente: string | null }
export type Semaforo = 'Cumple' | 'NoCumple' | 'PorRevisar';
export interface ItemEstudio { codigo: string; etiqueta: string; resultado: Semaforo | string; legal: boolean; detalle: string; atestadoTipo: string | null; atestadoId: number | null }
export interface LineaCalculo { atestadoTipo: string; atestadoId: number; nombre: string; puntos: number; horasSobrantes: number; causa: string | null }
export interface GlobalCalculo { decision: string; motivo: string; requiereActualizarReferencia: boolean; compuesto: number | null; global: number | null; excedente: number | null }
export interface CalculoEstudio { lineas: LineaCalculo[]; puntosNuevos: number; valorPunto: number; montoReferencia: number; global: GlobalCalculo }
export interface Estudio {
  solicitudId: number; numero: string; personaId: number; estado: string; origenRequisitos: string; puedeAprobar: boolean;
  bloqueos: string[]; pendientes: string[]; items: ItemEstudio[]; experiencia: { puntos: number; norma: string }; calculo: CalculoEstudio | null;
  plazoDevolucionDias?: number; cadena?: CadenaEstudio | null;
}
export interface PasoCadena { orden: number; aprobador: string; estado: string; fecha: string | null; motivo: string | null; esResolucion: boolean }
export interface CadenaEstudio { pasos: PasoCadena[]; meCorresponde: boolean; listaParaResolver: boolean; puedoResolver: boolean }

export interface FilaNovedad {
  id: number; cedula: string; nombre: string; tipo: string; puntos: number; valorPunto: number; proporcion: number; monto: number; fechaEfectiva: string;
  retroactivo: boolean; estadoEntrega: string; fechaEntrega: string | null;
}
export interface ConciliacionPlanilla { diferencias: { cedula: string; puntosEsperados: number; puntosPagados: number; diferencia: number }[]; errores: ErrorFila[] }
export interface CalcularAlta { juicios: Juicio[]; requisitoAMano: RequisitoMano | null }

export type MetodoResolucion = 'stepup' | 'firma';
export interface Resuelta { id: number; estado: string; reconocimientos?: number; puntos?: number; rige?: string | null; urlFirma?: string | null; codigo?: string | null }
export interface Denegada { id: number; estado: string; plazoRecurso: string; diasHabilesRecurso: number; motivo: string }
export interface ResultadoCargaCsv { creados: number; existentes: number; omitidos: number; errores: ErrorFila[] }

export interface RecursoPresentado { id: number; solicitudId: number; tipo: string; fecha: string; plazo: string; extemporaneo: boolean; resultado: string | null }

export interface MiSolicitud {
  id: number; numero: string; tipo: string; estado: string; fechaRecibo: string;
  atestados: { tipo: string; id: number; nombre: string; estadoVerificacion: string }[];
  motivoDevolucion: string | null; plazoDevolucion: string | null; motivoDenegacion: string | null; plazoRecurso: string | null;
  recurso: { id: number; tipo: string; fecha: string; extemporaneo: boolean; resultado: string | null; fundamento: string | null } | null;
  puntosOtorgados: number | null; rige: string | null;
}
export interface FilaRecurso {
  id: number; solicitudId: number; numero: string; personaId: number; persona: string; tipo: string; fecha: string; plazo: string; extemporaneo: boolean;
  motivo: string; motivoDenegacion: string | null; resultado: string | null; fundamento: string | null; puedeResolver: boolean; impedimento: string | null;
}

export interface CursoSim { modalidad: string; horas: number; nombre: string | null }
export interface GradoSim { nivel: string; origen: string | null; esRequisitoDelPuesto: boolean; nombre: string | null }
export interface SimularAlta { tipo: string; cursos: CursoSim[]; grados: GradoSim[] }
export interface LineaSim { atestadoTipo: string; nombre: string; puntos: number; horasSobrantes: number; causa: string | null; rige: string | null; ultimoDiaPago: string | null; norma: string | null }
export interface Simulacion {
  esSimulacion: boolean; noEsReconocimiento: boolean; aviso: string; personaId: number; tipo: string; fechaRecibo: string; puntos: number; valorPunto: number;
  proporcion: number; montoReferenciaMensual: number; rige: string | null; vencimiento: string | null; saldo: { modalidad: string; horasSobrantes: number }[]; lineas: LineaSim[]; jornadaConfirmada?: boolean;
}

/** Carrera Profesional (Inc 27): consulta, configuracion, migracion y reportes. Lectura de parametros: autenticado; el resto por permiso. */
@Injectable({ providedIn: 'root' })
export class CarreraService {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  /** Modo de activacion de la institucion (alimenta el menu). Null = aun no cargado o sin acceso. */
  readonly modo = signal<ModoActivacion | null>(null);
  readonly moduloActivo = computed(() => this.modo() !== null && this.modo() !== 'Inactivo');

  async cargarModo(): Promise<void> {
    try { this.modo.set((await this.parametros()).modoActivacion); } catch { this.modo.set(null); }
  }

  miCarrera(): Promise<MiCarrera> { return this.api.get('/me/carrera'); }
  /** Carrera de otra persona (carrera.ver + alcance de poblacion). */
  carreraDe(personaId: number): Promise<MiCarrera> { return this.api.get(`/personas/${personaId}/carrera`); }
  marcarSinVencimiento(reconocimientoId: number, normaSustento: string, documentoSustentoId: number): Promise<{ estado: 'Marcado' | 'EnRevision' }> {
    return this.api.post(`/carrera/reconocimientos/${reconocimientoId}/marcar-sin-vencimiento`, { normaSustento, documentoSustentoId });
  }

  // Novedades para planilla (carrera.gestionar). Consultar no marca nada; exportar entrega las filas.
  novedades(periodo: string, incluirEntregadas: boolean): Promise<FilaNovedad[]> { return this.api.get(`/carrera/novedades${this.filtroNovedades(periodo, incluirEntregadas)}`); }
  exportarNovedades(periodo: string, incluirEntregadas: boolean): Promise<void> {
    return this.api.descargar(`/carrera/novedades/export${this.filtroNovedades(periodo, incluirEntregadas)}`, `novedades-carrera-${periodo || 'todas'}.csv`);
  }
  conciliarNovedades(datos: FormData): Promise<ConciliacionPlanilla> { return this.api.post('/carrera/novedades/conciliar', datos); }
  private filtroNovedades(periodo: string, incluirEntregadas: boolean): string {
    return `?incluirEntregadas=${incluirEntregadas}${periodo ? `&periodo=${encodeURIComponent(periodo)}` : ''}`;
  }

  parametros(): Promise<ParametrosCarrera> { return this.api.get('/carrera/parametros'); }
  cadenas(): Promise<CadenaDisponible[]> { return this.api.get('/carrera/parametros/cadenas'); }
  async guardarParametros(a: ParametrosAlta): Promise<ParametrosCarrera> {
    const p = await this.api.put<ParametrosCarrera>('/carrera/parametros', a);
    this.modo.set(p.modoActivacion);
    return p;
  }

  reglas(): Promise<ReglaCarrera[]> { return this.api.get('/carrera/reglas'); }
  crearRegla(a: ReglaAlta): Promise<ReglaCarrera> { return this.api.post('/carrera/reglas', a); }
  editarRegla(id: number, a: ReglaAlta): Promise<ReglaCarrera> { return this.api.put(`/carrera/reglas/${id}`, a); }

  valoresPunto(): Promise<ValorPunto[]> { return this.api.get('/carrera/valor-punto'); }
  crearValorPunto(a: ValorPuntoAlta): Promise<ValorPunto> { return this.api.post('/carrera/valor-punto', a); }

  sembrar(): Promise<ResultadoSiembra> { return this.api.post('/carrera/migracion/sembrar', {}); }
  validar(datos: FormData): Promise<ResultadoMigracion> { return this.api.post('/carrera/migracion/validar', datos); }
  aplicar(datos: FormData): Promise<ResultadoMigracion> { return this.api.post('/carrera/migracion/aplicar', datos); }
  conciliar(datos: FormData): Promise<ResultadoConciliacion> { return this.api.post('/carrera/migracion/conciliar', datos); }

  // Entrega 2: solicitud, estudio, resolucion y cargas CSV
  crearSolicitud(tipo: string, atestados: AtestadoSolicitado[]): Promise<SolicitudCreada> { return this.api.post('/carrera/solicitudes', { tipo, atestados }); }
  bandeja(): Promise<FilaBandeja[]> { return this.api.get('/carrera/solicitudes/bandeja'); }
  estudio(id: number): Promise<Estudio> { return this.api.get(`/carrera/solicitudes/${id}/estudio`); }
  calcular(id: number, a: CalcularAlta): Promise<Estudio> { return this.api.post(`/carrera/solicitudes/${id}/estudio/calcular`, a); }
  devolver(id: number, motivo: string, plazoDias: number | null): Promise<{ id: number; estado: string; plazo: string }> {
    return this.api.post(`/carrera/solicitudes/${id}/devolver`, { motivo, plazoDias });
  }
  /** Reabre un atestado verificado de una solicitud devuelta para que la persona lo corrija (atestados.verificar). */
  pedirCorreccion(personaId: number, tipo: string, id: number, motivo: string): Promise<unknown> {
    return this.api.post(`/personas/${personaId}/atestados/${tipo === 'GradoAcademico' ? 'grados' : 'capacitaciones'}/${id}/subsanacion`, { motivo });
  }
  reenviar(id: number): Promise<{ id: number; estado: string; fechaRecibo: string; reciboConservado: boolean }> { return this.api.post(`/carrera/solicitudes/${id}/reenviar`, {}); }
  /** Aprobar con clave (step-up: el dialogo adjunta X-StepUp-*). */
  resolverPorClave(id: number, a: CalcularAlta): Promise<Resuelta> { return this.stepUp.post(`/carrera/solicitudes/${id}/resolver`, { metodo: 'stepup', juicios: a.juicios, requisitoAMano: a.requisitoAMano }); }
  /** Aprobar por firma digital RUBRICA: la solicitud pasa a EnFirma y trae urlFirma. */
  resolverPorFirma(id: number, a: CalcularAlta): Promise<Resuelta> { return this.api.post(`/carrera/solicitudes/${id}/resolver`, { metodo: 'firma', juicios: a.juicios, requisitoAMano: a.requisitoAMano }); }
  aprobarPaso(id: number, puntosVistos: number | null): Promise<{ orden: number; listaParaResolver: boolean }> { return this.api.post(`/carrera/solicitudes/${id}/pasos/aprobar`, { puntosVistos }); }
  rechazarPaso(id: number, motivo: string): Promise<{ orden: number }> { return this.api.post(`/carrera/solicitudes/${id}/pasos/rechazar`, { motivo }); }
  denegar(id: number, motivo: string): Promise<Denegada> { return this.api.post(`/carrera/solicitudes/${id}/denegar`, { motivo }); }
  /** PDF de la resolucion archivado en el expediente del beneficiario (se baja por /personas/{id}/documentos/{docId}). */
  descargarDocumento(personaId: number, docId: number, nombre: string): Promise<void> { return this.api.descargar(`/personas/${personaId}/documentos/${docId}`, nombre); }
  documentosPersona(personaId: number): Promise<{ id: number; nombre: string }[]> { return this.api.get(`/personas/${personaId}/documentos`); }
  cargarEvaluaciones(datos: FormData): Promise<ResultadoCargaCsv> { return this.api.post('/carrera/evaluaciones/cargar', datos); }
  cargarSalarios(datos: FormData): Promise<ResultadoCargaCsv> { return this.api.post('/carrera/salario-referencia/cargar', datos); }

  // Entrega 3: recurso en linea, simulador y constancia
  presentarRecurso(solicitudId: number, tipo: string, motivo: string): Promise<RecursoPresentado> { return this.api.post(`/carrera/solicitudes/${solicitudId}/recurso`, { tipo, motivo }); }
  misSolicitudes(): Promise<MiSolicitud[]> { return this.api.get('/me/carrera/solicitudes'); }
  recursos(estado: 'pendiente' | 'resuelto'): Promise<FilaRecurso[]> { return this.api.get(`/carrera/recursos?estado=${estado}`); }
  rechazarRecurso(id: number, fundamento: string): Promise<{ resultado: string }> { return this.api.post(`/carrera/recursos/${id}/resolver`, { resultado: 'Rechazado', fundamento }); }
  /** Acoger consolida el reconocimiento: pide la clave (step-up). */
  acogerRecurso(id: number, fundamento: string): Promise<{ resultado: string }> { return this.stepUp.post(`/carrera/recursos/${id}/resolver`, { resultado: 'Acogido', fundamento }); }
  simular(a: SimularAlta): Promise<Simulacion> { return this.api.post('/carrera/simular', a); }

  vigencia(fecha: string): Promise<Vigencia> { return this.api.get(`/carrera/reportes/vigencia?fecha=${encodeURIComponent(fecha)}`); }
  vencimientos(desde: string, hasta: string): Promise<Vencimientos> {
    return this.api.get(`/carrera/reportes/vencimientos?desde=${encodeURIComponent(desde)}&hasta=${encodeURIComponent(hasta)}`);
  }
}
