import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface TramoColectiva { fechaDesde: string; fechaHasta: string }
export interface AltaColectiva { nombre: string; tramos: TramoColectiva[]; personaIds: number[] }
export interface ExcluidoColectiva { personaId: number; motivo: string }
export interface BoletaColectiva {
  id: number; personaId: number; personaNombre: string; fechaDesde: string; fechaHasta: string; diasHabiles: number; estado: string;
}
export interface ResultadoSolicitudColectiva { estado: string; generadas: BoletaColectiva[]; excluidos: ExcluidoColectiva[] }
export interface ResumenColectiva {
  id: number; nombre: string; estado: string; generadoPor: number; fechaCreacion: string; aprobadoPor: number | null;
  fechaResolucion: string | null; funcionarios: number; tramos: TramoColectiva[];
}
export interface DetalleColectiva {
  id: number; nombre: string; estado: string; generadoPor: number; fechaCreacion: string; aprobadoPor: number | null;
  fechaResolucion: string | null; observacion: string | null; tramos: TramoColectiva[]; personaIds: number[];
  boletas: BoletaColectiva[]; excluidos: ExcluidoColectiva[];
}

const B = '/vacaciones/colectivas';

/** Proceso colectivo de vacaciones de la UTH (generar/solicitar: vacaciones.colectiva.generar; aprobar/rechazar: vacaciones.colectiva.aprobar). */
@Injectable({ providedIn: 'root' })
export class VacacionesColectivasApi {
  private readonly api = inject(ApiService);

  listar(): Promise<ResumenColectiva[]> { return this.api.get(B); }
  detalle(id: number): Promise<DetalleColectiva> { return this.api.get(`${B}/${id}`); }
  crear(a: AltaColectiva): Promise<DetalleColectiva> { return this.api.post(B, a); }
  solicitar(id: number): Promise<ResultadoSolicitudColectiva> { return this.api.post(`${B}/${id}/solicitar`, {}); }
  aprobar(id: number): Promise<DetalleColectiva> { return this.api.post(`${B}/${id}/aprobar`, {}); }
  rechazar(id: number, motivo?: string): Promise<DetalleColectiva> { return this.api.post(`${B}/${id}/rechazar`, { motivo: motivo ?? null }); }
}
