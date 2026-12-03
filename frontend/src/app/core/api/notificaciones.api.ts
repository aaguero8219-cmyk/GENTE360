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

export interface SuscripcionPush { endpoint: string; claveP256dh: string; claveAuth: string; agente?: string }

/** Web Push del usuario autenticado: clave VAPID publica y alta/baja de la suscripcion del navegador. */
@Injectable({ providedIn: 'root' })
export class PushApi {
  private readonly api = inject(ApiService);

  /** Devuelve la clave publica VAPID, o null si el servidor no la tiene configurada (204). */
  async clavePublica(): Promise<string | null> {
    const r = await this.api.get<{ clavePublica?: string } | null>('/me/push/clave-publica');
    return r?.clavePublica || null;
  }
  suscribir(s: SuscripcionPush): Promise<void> { return this.api.post('/me/push/suscripcion', s); }
  desuscribir(endpoint: string): Promise<void> { return this.api.delete('/me/push/suscripcion', { endpoint }); }
}
