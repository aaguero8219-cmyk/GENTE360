import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type UnidadMedida = 'Dias' | 'Horas';
export interface AltaTipoPermiso {
  nombre: string; codigo: string; conGoce: boolean; unidadMedida: UnidadMedida; afectaAntiguedad: boolean;
  topeAnual: number | null; requiereJustificacion: boolean; activo: boolean;
}
export interface TipoPermiso extends AltaTipoPermiso { id: number }

const B = '/permisos/config/tipos';

/** Configuracion de tipos de permiso/licencia (todo exige permisos.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class PermisosApi {
  private readonly api = inject(ApiService);

  tipos(soloActivos = false): Promise<TipoPermiso[]> { return this.api.get(B + (soloActivos ? '?soloActivos=true' : '')); }
  crearTipo(a: AltaTipoPermiso): Promise<TipoPermiso> { return this.api.post(B, a); }
  actualizarTipo(id: number, a: AltaTipoPermiso): Promise<TipoPermiso> { return this.api.put(`${B}/${id}`, a); }
}
