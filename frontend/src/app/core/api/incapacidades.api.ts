import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EmisoraIncapacidad = 'CCSS' | 'INS';
export interface AltaTipoIncapacidad {
  nombre: string; codigo: string; emisora: EmisoraIncapacidad; porcentajeSubsidio: number | null;
  diasComplemento: number | null; cuentaAntiguedad: boolean; activo: boolean;
}
export interface TipoIncapacidad extends AltaTipoIncapacidad { id: number }

const B = '/incapacidades/config/tipos';

/** Configuracion de tipos de incapacidad (todo exige incapacidades.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class IncapacidadesApi {
  private readonly api = inject(ApiService);

  tipos(soloActivos = false): Promise<TipoIncapacidad[]> { return this.api.get(B + (soloActivos ? '?soloActivos=true' : '')); }
  crearTipo(a: AltaTipoIncapacidad): Promise<TipoIncapacidad> { return this.api.post(B, a); }
  actualizarTipo(id: number, a: AltaTipoIncapacidad): Promise<TipoIncapacidad> { return this.api.put(`${B}/${id}`, a); }
}

export type EstadoIncapacidad = 'Registrada' | 'Anulada';
export interface Incapacidad {
  id: number; personaId: number; tipoIncapacidadId: number; boleta: string; fechaInicio: string; fechaFin: string; dias: number;
  diagnostico: string | null; incapacidadOrigenId: number | null; observacion: string | null; estado: EstadoIncapacidad;
  fechaCreacion: string; fechaAnulacion: string | null; motivoAnulacion: string | null; periodoNoComputableId: number | null;
  tipoNombre: string; emisora: EmisoraIncapacidad;
}
export interface AltaIncapacidad {
  tipoIncapacidadId: number; fechaInicio: string; fechaFin: string; boleta: string;
  diagnostico?: string; incapacidadOrigenId?: number; observacion?: string;
}

/** Registro y consulta de incapacidades: lado RH (expediente, incapacidades.registrar) y autoservicio de solo lectura. */
@Injectable({ providedIn: 'root' })
export class IncapacidadesRegistroApi {
  private readonly api = inject(ApiService);

  /** Tipos activos para el formulario de registro (exige incapacidades.registrar, no configurar). */
  tiposActivos(): Promise<TipoIncapacidad[]> { return this.api.get('/incapacidades/tipos?soloActivos=true'); }
  listarPersona(id: number): Promise<Incapacidad[]> { return this.api.get(`/personas/${id}/incapacidades`); }
  registrar(id: number, a: AltaIncapacidad): Promise<Incapacidad> { return this.api.post(`/personas/${id}/incapacidades`, a); }
  anular(id: number, iid: number, motivo: string): Promise<Incapacidad> { return this.api.post(`/personas/${id}/incapacidades/${iid}/anular`, { motivo }); }
  mias(): Promise<Incapacidad[]> { return this.api.get('/me/incapacidades'); }
}
