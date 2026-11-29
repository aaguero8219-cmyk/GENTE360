import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface EntradaBitacora {
  usuarioId: number | null;
  accion: string;
  entidad: string;
  entidadId: string | null;
  valorAnterior: string | null;
  valorNuevo: string | null;
  fecha: string;
}

export interface PaginaBitacora { items: EntradaBitacora[]; total: number }

export interface FiltroBitacora { pagina?: number; tamano?: number; desde?: string; hasta?: string; entidad?: string }

/** Bitacora de seguridad (solo lectura; requiere bitacora.ver o admin). */
@Injectable({ providedIn: 'root' })
export class BitacoraApi {
  private readonly api = inject(ApiService);

  listar(f: FiltroBitacora = {}): Promise<PaginaBitacora> {
    const p = new URLSearchParams();
    for (const [k, v] of Object.entries(f)) if (v !== undefined && v !== '') p.set(k, String(v));
    const qs = p.toString();
    return this.api.get(`/bitacora${qs ? '?' + qs : ''}`);
  }
}
