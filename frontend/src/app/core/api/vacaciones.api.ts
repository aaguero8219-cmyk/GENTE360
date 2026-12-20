import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export interface Tramo { desdeMeses: number; diasHabilesPorAnio: number }
export interface Programa { id: number; nombre: string; activo: boolean; tramos: Tramo[] }
export interface AltaPrograma { nombre: string; activo: boolean; tramos: Tramo[] }
export interface Feriado { id: number; fecha: string; nombre: string; activo: boolean }
export interface AltaFeriado { fecha: string; nombre: string; activo: boolean }
export interface Aprobador { id: number; unidadId: number; personaId: number; personaNombre: string }
export interface ProgramaDePersona { programaId: number | null }

const B = '/vacaciones/config';

/** Configuracion de vacaciones (escritura con vacaciones.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class VacacionesConfigApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  programas(): Promise<Programa[]> { return this.api.get(`${B}/programas`); }
  programa(id: number): Promise<Programa> { return this.api.get(`${B}/programas/${id}`); }
  crearPrograma(a: AltaPrograma): Promise<Programa> { return this.api.post(`${B}/programas`, a); }
  actualizarPrograma(id: number, a: AltaPrograma): Promise<Programa> { return this.api.put(`${B}/programas/${id}`, a); }
  desactivarPrograma(id: number): Promise<void> { return this.api.delete(`${B}/programas/${id}`); }

  feriados(anio?: number): Promise<Feriado[]> {
    return this.api.get(`${B}/feriados` + (anio != null ? `?anio=${anio}` : ''));
  }
  crearFeriado(a: AltaFeriado): Promise<Feriado> { return this.api.post(`${B}/feriados`, a); }
  actualizarFeriado(id: number, a: AltaFeriado): Promise<Feriado> { return this.api.put(`${B}/feriados/${id}`, a); }
  desactivarFeriado(id: number): Promise<void> { return this.api.delete(`${B}/feriados/${id}`); }

  aprobadores(unidadId: number): Promise<Aprobador[]> { return this.api.get(`${B}/unidades/${unidadId}/aprobadores`); }
  agregarAprobador(unidadId: number, personaId: number): Promise<Aprobador> {
    return this.api.post(`${B}/unidades/${unidadId}/aprobadores`, { personaId });
  }
  eliminarAprobador(id: number): Promise<void> { return this.api.delete(`${B}/aprobadores/${id}`); }

  programaDePersona(personaId: number): Promise<ProgramaDePersona> { return this.api.get(`${B}/personas/${personaId}/programa`); }
  asignarPrograma(personaId: number, programaId: number | null): Promise<ProgramaDePersona> {
    return this.api.put(`${B}/personas/${personaId}/programa`, { programaId });
  }
}

export interface SolicitudVacaciones {
  id: number; personaId: number; fechaDesde: string; fechaHasta: string; diasHabiles: number;
  estado: string; observacion?: string | null;
  /** Dias de la boleta (fraccion por dia); en una hija, los dias que se reintegran. */
  dias?: DiaAlta[]; tipo?: TipoBoleta; boletaMadreId?: number | null;
}
/** Madre = boleta normal; Hija = reintegro de dias de una madre aprobada. */
export type TipoBoleta = 'Madre' | 'Hija';
export interface SaldoPeriodo {
  anioOrdinal: number; fechaInicio: string; fechaFin: string | null; cerrado: boolean;
  devengado: number; consumido: number; reintegrado: number; disponible: number;
}
export interface SaldoVacaciones {
  periodos: SaldoPeriodo[]; totalDisponible: number; reservado: number; tienePrograma: boolean; solicitudes: SolicitudVacaciones[];
}
/** Un dia de la boleta: fraccion 1 (completo) o 0.5 (medio dia). */
export interface DiaAlta { fecha: string; fraccion: number }
/** Boleta de uno o varios tramos: dias habiles marcados. */
export interface AltaSolicitud { dias: DiaAlta[] }

/** Boleta hija de reintegro: dias (de la madre) que se trabajaron; fraccion 1 o 0.5. Mueve saldo solo al aprobarse. */
export interface AltaReintegro { dias: DiaAlta[] }
export interface ItemBandejaVacaciones {
  id: number; personaNombre: string; unidadId?: number | null; fechaDesde: string; fechaHasta: string;
  diasHabiles: number; fechaCreacion: string;
  tipo?: TipoBoleta; boletaMadreId?: number | null; dias?: DiaAlta[];
}
export interface PaginaBandejaVacaciones { items: ItemBandejaVacaciones[]; total: number }

/** Saldo y solicitudes de vacaciones por persona (la API valida permisos y alcance). */
@Injectable({ providedIn: 'root' })
export class VacacionesApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  saldoPersona(id: number, fecha?: string): Promise<SaldoVacaciones> {
    return this.api.get(`/personas/${id}/vacaciones/saldo` + (fecha ? `?fecha=${fecha}` : ''));
  }
  crearSolicitudPersona(id: number, a: AltaSolicitud): Promise<SolicitudVacaciones> {
    return this.api.post(`/personas/${id}/vacaciones`, a);
  }
  crearReintegroPersona(personaId: number, madreId: number, a: AltaReintegro): Promise<SolicitudVacaciones> {
    return this.api.post(`/personas/${personaId}/vacaciones/${madreId}/reintegro`, a);
  }
  crearReintegroMio(madreId: number, a: AltaReintegro): Promise<SolicitudVacaciones> {
    return this.api.post(`/me/vacaciones/${madreId}/reintegro`, a);
  }
  aprobar(solicitudId: number): Promise<SolicitudVacaciones> { return this.stepUp.post(`/vacaciones/${solicitudId}/aprobar`, {}); }
  rechazar(solicitudId: number, motivo: string): Promise<SolicitudVacaciones> { return this.api.post(`/vacaciones/${solicitudId}/rechazar`, { motivo }); }
  cancelar(solicitudId: number): Promise<SolicitudVacaciones> { return this.api.post(`/vacaciones/${solicitudId}/cancelar`, {}); }

  // Autoservicio (persona ligada al usuario; sin ella la API responde 409).
  miSaldo(): Promise<SaldoVacaciones> { return this.api.get('/me/vacaciones/saldo'); }
  misSolicitudes(): Promise<SolicitudVacaciones[]> { return this.api.get('/me/vacaciones'); }
  crearMia(a: AltaSolicitud): Promise<SolicitudVacaciones> { return this.api.post('/me/vacaciones', a); }
  cancelarMia(id: number): Promise<SolicitudVacaciones> { return this.api.post(`/me/vacaciones/${id}/cancelar`, {}); }
  bandeja(pagina: number, tamano: number): Promise<PaginaBandejaVacaciones> {
    return this.api.get(`/vacaciones/bandeja?pagina=${pagina}&tamano=${tamano}`);
  }
}

// ---- Procesos colectivos de la UTH (permisos vacaciones.colectiva.generar / vacaciones.colectiva.aprobar) ----
export interface TramoColectivo { fechaDesde: string; fechaHasta: string }
export interface AltaColectiva { nombre: string; tramos: TramoColectivo[]; personaIds: number[] }
export interface ExcluidoColectiva { personaId: number; motivo: string }
export interface BoletaColectiva {
  id: number; personaId: number; personaNombre: string; fechaDesde: string; fechaHasta: string; diasHabiles: number; estado: string;
}
export type EstadoColectiva = 'Borrador' | 'Solicitado' | 'Aprobado' | 'Rechazado';
export interface ResumenColectiva {
  id: number; nombre: string; estado: string; generadoPor: number; fechaCreacion: string; aprobadoPor?: number | null;
  fechaResolucion?: string | null; funcionarios: number; tramos: TramoColectivo[];
}
export interface DetalleColectiva {
  id: number; nombre: string; estado: string; generadoPor: number; fechaCreacion: string; aprobadoPor?: number | null;
  fechaResolucion?: string | null; observacion?: string | null; tramos: TramoColectivo[]; personaIds: number[];
  boletas: BoletaColectiva[]; excluidos: ExcluidoColectiva[];
}
export interface ResultadoSolicitudColectiva { estado: string; generadas: BoletaColectiva[]; excluidos: ExcluidoColectiva[] }

/** Procesos colectivos de vacaciones: la API aplica la separacion de deberes (409) y los permisos (403). */
@Injectable({ providedIn: 'root' })
export class VacacionesColectivasApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  listar(): Promise<ResumenColectiva[]> { return this.api.get('/vacaciones/colectivas'); }
  detalle(id: number): Promise<DetalleColectiva> { return this.api.get(`/vacaciones/colectivas/${id}`); }
  generar(a: AltaColectiva): Promise<DetalleColectiva> { return this.api.post('/vacaciones/colectivas', a); }
  solicitar(id: number): Promise<ResultadoSolicitudColectiva> { return this.api.post(`/vacaciones/colectivas/${id}/solicitar`, {}); }
  aprobar(id: number): Promise<DetalleColectiva> { return this.stepUp.post(`/vacaciones/colectivas/${id}/aprobar`, {}); }
  rechazar(id: number, motivo: string): Promise<DetalleColectiva> { return this.api.post(`/vacaciones/colectivas/${id}/rechazar`, { motivo }); }
}
