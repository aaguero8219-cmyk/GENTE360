import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type TipoMarca = 'Entrada' | 'Salida';
export type OrigenMarca = 'Web' | 'Movil';
export type EstadoDia =
  | 'NoLaborable' | 'Feriado' | 'Completo' | 'Tardia' | 'SalidaTemprana' | 'TardiaYSalidaTemprana'
  | 'MarcaIncompleta' | 'AusenteJustificado' | 'AusenteInjustificado' | 'EnCurso';
export type TipoSolicitudAsistencia = 'CorreccionMarca' | 'JustificacionAusencia';
export type EstadoSolicitudAsistencia = 'Solicitada' | 'Aprobada' | 'Rechazada' | 'Cancelada';

export interface Marca { id: number; personaId: number; fecha: string; momento: string; tipo: TipoMarca; origen: OrigenMarca }
export interface ResultadoDia {
  fecha: string; estado: EstadoDia; horaEntradaEfectiva?: string | null; horaSalidaEfectiva?: string | null;
  minutosTarde?: number | null; minutosSalidaTemprana?: number | null; cobertura?: string | null;
}
export interface MiAsistencia { dias: ResultadoDia[]; marcas: Marca[] }

export interface AltaSolicitudAsistencia {
  tipo: TipoSolicitudAsistencia; fecha: string; horaEntradaPropuesta?: string; horaSalidaPropuesta?: string; motivo: string;
}
export interface SolicitudAsistencia {
  id: number; personaId: number; fecha: string; tipo: TipoSolicitudAsistencia;
  horaEntradaPropuesta: string | null; horaSalidaPropuesta: string | null; motivo: string;
  estado: EstadoSolicitudAsistencia; resueltoPor: string | null; fechaResolucion: string | null; motivoResolucion: string | null;
}

const B = '/me/asistencia';

/** Autoservicio de asistencia: la persona se deriva del usuario autenticado (sin persona ligada la API responde 409). */
@Injectable({ providedIn: 'root' })
export class AsistenciaApi {
  private readonly api = inject(ApiService);

  marcar(tipo: TipoMarca, origen: OrigenMarca = 'Web'): Promise<Marca> { return this.api.post(`${B}/marcas`, { tipo, origen }); }
  miAsistencia(desde: string, hasta: string): Promise<MiAsistencia> { return this.api.get(`${B}?desde=${desde}&hasta=${hasta}`); }
  crearSolicitud(a: AltaSolicitudAsistencia): Promise<SolicitudAsistencia> { return this.api.post(`${B}/solicitudes`, a); }
  misSolicitudes(): Promise<SolicitudAsistencia[]> { return this.api.get(`${B}/solicitudes`); }
  cancelarSolicitud(id: number): Promise<SolicitudAsistencia> { return this.api.post(`${B}/solicitudes/${id}/cancelar`, {}); }
}
