import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { ConstanciaMeta } from './autoservicio.api';

/** Constancias emitidas por RH sobre una persona (permiso constancias.emitir). */
@Injectable({ providedIn: 'root' })
export class ConstanciasApi {
  private readonly api = inject(ApiService);

  emitir(personaId: number, tipo: string): Promise<ConstanciaMeta> {
    return this.api.post(`/personas/${personaId}/constancias`, { tipo });
  }

  listar(personaId: number): Promise<ConstanciaMeta[]> {
    return this.api.get(`/personas/${personaId}/constancias`);
  }

  descargar(personaId: number, cid: number, nombre: string): Promise<void> {
    return this.api.descargar(`/personas/${personaId}/constancias/${cid}/pdf`, nombre);
  }

  anular(personaId: number, cid: number, motivo: string): Promise<void> {
    return this.api.post(`/personas/${personaId}/constancias/${cid}/anular`, { motivo });
  }
}
