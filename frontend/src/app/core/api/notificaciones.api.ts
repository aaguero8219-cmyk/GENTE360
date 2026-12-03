import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type SeveridadNotificacion = 'Info' | 'Aviso' | 'Error';

export interface Notificacion {
  id: number; tipo: string; severidad: SeveridadNotificacion; titulo: string; cuerpo: string; ruta: string;
  leida: boolean; fechaCreacion: string; entidadTipo?: string | null; entidadId?: string | null;
}
export interface NotificacionesPagina { items: Notificacion[]; total: number; pagina: number; tamano: number }

/** Notificaciones in-app del usuario autenticado (sin permiso extra; la API valida que sean propias). */
@Injectable({ providedIn: 'root' })
export class NotificacionesApi {
  private readonly api = inject(ApiService);

  listar(soloNoLeidas = false, pagina = 1, tamano = 20): Promise<NotificacionesPagina> {
    return this.api.get(`/me/notificaciones?soloNoLeidas=${soloNoLeidas}&pagina=${pagina}&tamano=${tamano}`);
  }
  conteo(): Promise<{ noLeidas: number }> { return this.api.get('/me/notificaciones/conteo'); }
  marcarLeida(id: number): Promise<void> { return this.api.post(`/me/notificaciones/${id}/leida`, {}); }
  leerTodas(): Promise<{ marcadas: number }> { return this.api.post('/me/notificaciones/leer-todas', {}); }
}
