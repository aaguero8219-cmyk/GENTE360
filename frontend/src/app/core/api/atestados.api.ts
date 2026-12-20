import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export interface ItemBandeja {
  tipo: string; id: number; personaId: number; personaNombre: string; titulo: string;
  estado: string; enRevisionPor?: number | null; fechaCreacion: string;
}

export interface PaginaBandeja { items: ItemBandeja[]; total: number }

/** La bandeja devuelve el tipo en singular; las rutas de accion usan el plural. */
const PLURAL: Record<string, string> = {
  grado: 'grados', certificacion: 'certificaciones', capacitacion: 'capacitaciones',
  experiencia: 'experiencias', idioma: 'idiomas',
};

/** Verificacion documental de atestados (requiere atestados.verificar). */
@Injectable({ providedIn: 'root' })
export class AtestadosApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  bandeja(pagina: number, tamano: number): Promise<PaginaBandeja> {
    return this.api.get(`/atestados/bandeja?pagina=${pagina}&tamano=${tamano}`);
  }

  private ruta(personaId: number, tipo: string, id: number, accion: string): string {
    return `/personas/${personaId}/atestados/${PLURAL[tipo] ?? tipo}/${id}/${accion}`;
  }

  async tomar(personaId: number, tipo: string, id: number): Promise<void> {
    await this.api.post(this.ruta(personaId, tipo, id, 'tomar'), null);
  }

  async verificar(personaId: number, tipo: string, id: number): Promise<void> {
    await this.stepUp.post(this.ruta(personaId, tipo, id, 'verificar'), null);
  }

  async rechazar(personaId: number, tipo: string, id: number, motivo: string): Promise<void> {
    await this.api.post(this.ruta(personaId, tipo, id, 'rechazar'), { motivo });
  }

  async subsanar(personaId: number, tipo: string, id: number, motivo: string): Promise<void> {
    await this.api.post(this.ruta(personaId, tipo, id, 'subsanacion'), { motivo });
  }
}
