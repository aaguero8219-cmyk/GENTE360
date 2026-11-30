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
