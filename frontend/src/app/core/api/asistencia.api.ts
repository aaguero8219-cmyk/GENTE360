import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export type TipoMarca = 'Entrada' | 'Salida';
export type OrigenMarca = 'Web' | 'Movil';
export interface UbicacionMarca { latitud: number; longitud: number; exactitudMetros?: number }
export type EstadoDia =
  | 'NoLaborable' | 'Feriado' | 'Completo' | 'Tardia' | 'SalidaTemprana' | 'TardiaYSalidaTemprana'
  | 'MarcaIncompleta' | 'AusenteJustificado' | 'AusenteInjustificado' | 'EnCurso';
export type TipoSolicitudAsistencia = 'CorreccionMarca' | 'JustificacionAusencia' | 'JustificacionTardia' | 'JustificacionSalidaTemprana';
export type EstadoSolicitudAsistencia = 'Solicitada' | 'Aprobada' | 'Rechazada' | 'Cancelada';

export interface Marca { id: number; personaId: number; fecha: string; momento: string; tipo: TipoMarca; origen: OrigenMarca; dentroDelSitio?: boolean | null }
export interface ResultadoDia {
  fecha: string; estado: EstadoDia; horaEntradaEfectiva?: string | null; horaSalidaEfectiva?: string | null;
  minutosTarde?: number | null; minutosSalidaTemprana?: number | null; cobertura?: string | null;
  entradaEsperada?: string | null; salidaEsperada?: string | null;
  toleranciaEntradaMinutos?: number | null; toleranciaSalidaMinutos?: number | null;
  /** True si la tardia/salida temprana del dia ya esta cubierta por una justificacion aprobada. */
  justificado?: boolean;
}
export interface MiAsistencia { dias: ResultadoDia[]; marcas: Marca[] }

export interface AltaSolicitudAsistencia {
  tipo: TipoSolicitudAsistencia; fecha: string; horaEntradaPropuesta?: string; horaSalidaPropuesta?: string;
  /** Texto libre: obligatorio en la correccion, opcional (detalle) en las justificaciones. */
  motivo?: string;
  /** Motivo del catalogo: obligatorio en las justificaciones. */
  motivoId?: number;
}
/** Motivo del catalogo visible para el funcionario; `aplicaA` lista los tipos de solicitud a los que aplica. */
export interface MotivoAsistenciaFuncionario { id: number; nombre: string; aplicaA: TipoSolicitudAsistencia[] }
export interface AdjuntoSolicitud { id: number; nombre: string; tamanoBytes: number; entidadTipo: string | null; entidadId: number | null }
export interface SolicitudAsistencia {
  id: number; personaId: number; fecha: string; tipo: TipoSolicitudAsistencia;
  horaEntradaPropuesta: string | null; horaSalidaPropuesta: string | null; motivo: string; motivoId?: number | null;
  /** Nombre del motivo del catalogo (aunque luego se haya desactivado). */
  motivoNombre?: string | null;
  estado: EstadoSolicitudAsistencia; resueltoPor: string | null; fechaResolucion: string | null; motivoResolucion: string | null;
}

// --- Jefatura / RH (supervision, bandeja, reportes y configuracion de jornadas) ---

export type DiaSemana = 'Lunes' | 'Martes' | 'Miercoles' | 'Jueves' | 'Viernes' | 'Sabado' | 'Domingo';

export interface SolicitudBandeja {
  id: number; personaId: number; unidadId: number | null; fecha: string; tipo: TipoSolicitudAsistencia;
  horaEntradaPropuesta: string | null; horaSalidaPropuesta: string | null; motivo: string; estado: EstadoSolicitudAsistencia;
  resueltoPor: string | null; fechaResolucion: string | null; motivoResolucion: string | null;
  motivoId?: number | null; motivoNombre?: string | null; personaNombre?: string | null;
}
/** Marca real del dia vista por quien resuelve: ubicacion, sitio y distancia en metros al centro del sitio (si hay dato). */
export interface MarcaContexto {
  id: number; tipo: TipoMarca; origen: OrigenMarca; momento: string;
  latitud?: number | null; longitud?: number | null; exactitudMetros?: number | null; dentroDelSitio?: boolean | null;
  sitioTrabajoId?: number | null; distanciaMetros?: number | null;
}
/** Estado calculado del dia; `fuente` indica si sale del snapshot o de la calculadora en vivo. */
export interface DiaContexto {
  estado: EstadoDia; fuente: 'Snapshot' | 'EnVivo'; horaEntradaEfectiva?: string | null; horaSalidaEfectiva?: string | null;
  minutosTarde?: number | null; minutosSalidaTemprana?: number | null; cobertura?: string | null; justificado: boolean;
}
export interface JornadaContexto {
  entradaEsperada?: string | null; salidaEsperada?: string | null;
  toleranciaEntradaMinutos?: number | null; toleranciaSalidaMinutos?: number | null;
}
export interface SitioContexto { id: number; nombre: string; latitud: number; longitud: number; radioMetros: number }
export interface AdjuntoContexto { id: number; nombre: string; tamanoBytes: number }
/** Contexto real del dia de una solicitud para quien la resuelve (GET /asistencia/solicitudes/{id}/contexto). */
export interface ContextoSolicitud {
  solicitud: SolicitudBandeja; personaNombre: string; dia: DiaContexto; jornada: JornadaContexto;
  marcas: MarcaContexto[]; sitio: SitioContexto | null; ubicacion: UbicacionDia; adjuntos: AdjuntoContexto[];
}
/** Ubicacion agregada del dia segun la geocerca de sus marcas: Fuera si alguna cayo fuera, Dentro si todas con dato dentro, Sin si no hay dato. */
export type UbicacionDia = 'Dentro' | 'Fuera' | 'Sin';
export interface MarcaEquipo {
  id: number; tipo: TipoMarca; origen: OrigenMarca; momento: string;
  latitud?: number | null; longitud?: number | null; exactitudMetros?: number | null; dentroDelSitio?: boolean | null;
}
/** Dia de una persona servido del snapshot; `enVivo` solo es true para hoy cuando su snapshot aun no existe. */
export interface DiaEquipo {
  fecha: string; diaSemana: DiaSemana; estado: EstadoDia; horaEntradaEfectiva?: string | null; horaSalidaEfectiva?: string | null;
  minutosTarde?: number | null; minutosSalidaTemprana?: number | null; cobertura?: string | null;
  justificado: boolean; ubicacion: UbicacionDia; enVivo: boolean; marcas: MarcaEquipo[];
}
export interface TotalesEquipo {
  tardias: number; salidasTempranas: number; ausenciasJustificadas: number; ausenciasInjustificadas: number;
  marcasIncompletas: number; diasFueraDelSitio: number;
}
export interface EquipoPersonaAsistencia { personaId: number; nombre: string; unidadId: number | null; dias: DiaEquipo[]; totales: TotalesEquipo }
export interface EquipoAsistenciaPagina { items: EquipoPersonaAsistencia[]; total: number; pagina: number; tamano: number }
export interface ResumenPersona {
  personaId: number; nombre: string; unidadId: number | null; tardias: number; salidasTempranas: number;
  ausenciasJustificadas: number; ausenciasInjustificadas: number; marcasIncompletas: number;
}
export interface ResumenUnidad {
  unidadId: number | null; personas: number; tardias: number; salidasTempranas: number;
  ausenciasJustificadas: number; ausenciasInjustificadas: number; marcasIncompletas: number;
}
export interface ResumenAsistencia { desde: string; hasta: string; personas: ResumenPersona[]; unidades: ResumenUnidad[] }

export interface DiaJornada {
  diaSemana: DiaSemana; esLaborable: boolean; horaEntrada: string; horaSalida: string;
  inicioAlmuerzo: string | null; finAlmuerzo: string | null;
}
export interface Jornada {
  id: number; nombre: string; codigo: string; toleranciaEntradaMinutos: number; toleranciaSalidaMinutos: number;
  activo: boolean; dias: DiaJornada[];
  /** Fraccion de tiempo completo confirmada (1 = completo); null = sin confirmar. */
  proporcion?: number | null;
}
export interface AltaJornada { nombre: string; codigo: string; toleranciaEntradaMinutos: number; toleranciaSalidaMinutos: number; dias: DiaJornada[]; proporcion: number | null }
export interface CambioJornada { nombre: string; toleranciaEntradaMinutos: number; toleranciaSalidaMinutos: number; activo: boolean; dias: DiaJornada[]; proporcion: number | null }
export interface AsignacionJornada { id: number; personaId: number; jornadaId: number; vigenciaDesde: string; vigenciaHasta: string | null }
export interface SitioTrabajo { id: number; nombre: string; latitud: number; longitud: number; radioMetros: number; activo: boolean }
export interface AltaSitio { nombre: string; latitud: number; longitud: number; radioMetros: number }
export interface CambioSitio extends AltaSitio { activo: boolean }
/** Asigna el sitio a una unidad o a una persona (exactamente una). */
export interface AsignarSitio { unidadId: number | null; personaId: number | null; vigenciaDesde: string; vigenciaHasta: string | null }
export interface AsignacionSitio { id: number; sitioTrabajoId: number; unidadId: number | null; personaId: number | null; vigenciaDesde: string; vigenciaHasta: string | null }
export interface AltaAsignacionJornada { jornadaId: number; vigenciaDesde: string; vigenciaHasta: string | null }

const B = '/me/asistencia';
const A = '/asistencia';

/** Autoservicio de asistencia: la persona se deriva del usuario autenticado (sin persona ligada la API responde 409). */
@Injectable({ providedIn: 'root' })
export class AsistenciaApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  marcar(tipo: TipoMarca, origen: OrigenMarca = 'Web', ubicacion?: UbicacionMarca): Promise<Marca> {
    return this.api.post(`${B}/marcas`, { tipo, origen, ...(ubicacion ?? {}) });
  }
  miAsistencia(desde: string, hasta: string): Promise<MiAsistencia> { return this.api.get(`${B}?desde=${desde}&hasta=${hasta}`); }
  crearSolicitud(a: AltaSolicitudAsistencia): Promise<SolicitudAsistencia> { return this.api.post(`${B}/solicitudes`, a); }
  misSolicitudes(): Promise<SolicitudAsistencia[]> { return this.api.get(`${B}/solicitudes`); }
  motivos(): Promise<MotivoAsistenciaFuncionario[]> { return this.api.get(`${B}/motivos`); }
  /** Adjunta un archivo de respaldo (multipart, campo `archivo`) a una solicitud propia pendiente. */
  subirAdjunto(solicitudId: number, datos: FormData): Promise<AdjuntoSolicitud> { return this.api.post(`${B}/solicitudes/${solicitudId}/adjuntos`, datos); }
  cancelarSolicitud(id: number): Promise<SolicitudAsistencia> { return this.api.post(`${B}/solicitudes/${id}/cancelar`, {}); }

  // --- Jefatura / RH: el alcance (equipo vs institucion) lo resuelve el servidor ---

  equipo(desde: string, hasta: string, unidadId?: number | null, pagina = 1, tamano = 20): Promise<EquipoAsistenciaPagina> {
    const u = unidadId ? `&unidadId=${unidadId}` : '';
    return this.api.get(`${A}/equipo?desde=${desde}&hasta=${hasta}${u}&pagina=${pagina}&tamano=${tamano}`);
  }
  resumen(desde: string, hasta: string, unidadId?: number | null): Promise<ResumenAsistencia> {
    const u = unidadId ? `&unidadId=${unidadId}` : '';
    return this.api.get(`${A}/reportes/resumen?desde=${desde}&hasta=${hasta}${u}`);
  }
  bandeja(estado?: EstadoSolicitudAsistencia): Promise<SolicitudBandeja[]> {
    return this.api.get(`${A}/solicitudes${estado ? `?estado=${estado}` : ''}`);
  }
  /** Historico: solicitudes ya resueltas (aprobadas y rechazadas) de su alcance, la mas reciente primero. */
  bandejaHistorico(): Promise<SolicitudBandeja[]> { return this.api.get(`${A}/solicitudes?historico=true`); }
  /** Contexto real del dia (marcas, estado, jornada, ubicacion y adjuntos) de una solicitud de su alcance. */
  contexto(id: number): Promise<ContextoSolicitud> { return this.api.get(`${A}/solicitudes/${id}/contexto`); }
  /** Descarga autenticada de un adjunto de la solicitud (quien la puede resolver; no requiere acceso al expediente). */
  descargarAdjunto(solicitudId: number, docId: number, nombre: string): Promise<void> {
    return this.api.descargar(`${A}/solicitudes/${solicitudId}/adjuntos/${docId}`, nombre);
  }
  aprobar(id: number, motivoResolucion?: string): Promise<SolicitudAsistencia> {
    return this.stepUp.post(`${A}/solicitudes/${id}/aprobar`, motivoResolucion ? { motivoResolucion } : {});
  }
  /** El motivo es obligatorio: el servidor lo exige. */
  rechazar(id: number, motivoResolucion: string): Promise<SolicitudAsistencia> {
    return this.api.post(`${A}/solicitudes/${id}/rechazar`, { motivoResolucion });
  }

  // --- RH: configuracion de jornadas (permiso asistencia.configurar) ---

  jornadas(): Promise<Jornada[]> { return this.api.get(`${A}/config/jornadas`); }
  crearJornada(a: AltaJornada): Promise<Jornada> { return this.api.post(`${A}/config/jornadas`, a); }
  actualizarJornada(id: number, c: CambioJornada): Promise<Jornada> { return this.api.put(`${A}/config/jornadas/${id}`, c); }
  asignarJornada(personaId: number, a: AltaAsignacionJornada): Promise<AsignacionJornada> {
    return this.api.post(`${A}/config/personas/${personaId}/jornada`, a);
  }
  terminarJornada(personaId: number, hasta: string): Promise<AsignacionJornada> {
    return this.api.post(`${A}/config/personas/${personaId}/jornada/terminar`, { hasta });
  }

  // --- RH: sitios de trabajo (permiso asistencia.configurar) ---

  sitios(): Promise<SitioTrabajo[]> { return this.api.get(`${A}/config/sitios`); }
  crearSitio(a: AltaSitio): Promise<SitioTrabajo> { return this.api.post(`${A}/config/sitios`, a); }
  actualizarSitio(id: number, c: CambioSitio): Promise<SitioTrabajo> { return this.api.put(`${A}/config/sitios/${id}`, c); }
  asignarSitio(id: number, a: AsignarSitio): Promise<AsignacionSitio> { return this.api.post(`${A}/config/sitios/${id}/asignar`, a); }
}
