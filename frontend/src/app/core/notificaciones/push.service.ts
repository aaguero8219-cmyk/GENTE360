import { Injectable, inject, signal } from '@angular/core';
import { PushApi } from '@core/api/notificaciones.api';

export type EstadoPush = 'no-soportado' | 'denegado' | 'inactivo' | 'activo' | 'sin-configurar';

/** Convierte la clave VAPID publica (base64url) al Uint8Array que exige pushManager.subscribe. */
export function urlBase64ToUint8Array(base64Url: string): Uint8Array<ArrayBuffer> {
  const relleno = '='.repeat((4 - (base64Url.length % 4)) % 4);
  const b64 = (base64Url + relleno).replace(/-/g, '+').replace(/_/g, '/');
  const bin = atob(b64);
  const salida = new Uint8Array(new ArrayBuffer(bin.length));
  for (let i = 0; i < bin.length; i++) salida[i] = bin.charCodeAt(i);
  return salida;
}

/**
 * Suscripcion Web Push con Service Worker propio (/sw-push.js). Nunca lanza por falta de soporte o permiso:
 * expone el resultado en `estado`. El SW se registra de forma perezosa al activar; no se suscribe solo.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly api = inject(PushApi);

  readonly estado = signal<EstadoPush>(this.soportado() ? 'inactivo' : 'no-soportado');
  readonly error = signal('');

  soportado(): boolean {
    return typeof navigator !== 'undefined' && typeof window !== 'undefined'
      && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  }

  /** Refleja el estado real (permiso y suscripcion existente) sin pedir nada al usuario. */
  async inicializar(): Promise<void> {
    if (!this.soportado()) { this.estado.set('no-soportado'); return; }
    if (Notification.permission === 'denied') { this.estado.set('denegado'); return; }
    try {
      const reg = await navigator.serviceWorker.getRegistration('/sw-push.js');
      const sub = await reg?.pushManager.getSubscription();
      this.estado.set(sub ? 'activo' : 'inactivo');
    } catch { this.estado.set('inactivo'); }
  }

  async activar(): Promise<void> {
    this.error.set('');
    if (!this.soportado()) { this.estado.set('no-soportado'); return; }
    let sub: PushSubscription | undefined;
    try {
      const permiso = await Notification.requestPermission();
      if (permiso !== 'granted') { this.estado.set(permiso === 'denied' ? 'denegado' : 'inactivo'); return; }
      const clave = await this.api.clavePublica();
      if (!clave) { this.estado.set('sin-configurar'); return; }
      const reg = await navigator.serviceWorker.register('/sw-push.js');
      await navigator.serviceWorker.ready;
      sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(clave) });
      const json = sub.toJSON();
      await this.api.suscribir({
        endpoint: sub.endpoint,
        claveP256dh: json.keys?.['p256dh'] ?? '',
        claveAuth: json.keys?.['auth'] ?? '',
        agente: navigator.userAgent,
      });
      this.estado.set('activo');
    } catch {
      // Si el POST fallo DESPUES de suscribir, se deshace la suscripcion del navegador:
      // el servidor nunca la registro y quedaria huerfana (recibiria push que nadie procesa).
      if (sub) { try { await sub.unsubscribe(); } catch { /* ya invalida: nada que hacer */ } }
      this.error.set('No se pudo activar las notificaciones en este navegador.');
      this.estado.set('inactivo');
    }
  }

  async desactivar(): Promise<void> {
    this.error.set('');
    if (!this.soportado()) { this.estado.set('no-soportado'); return; }
    try {
      const reg = await navigator.serviceWorker.getRegistration('/sw-push.js');
      const sub = await reg?.pushManager.getSubscription();
      if (sub) {
        await this.api.desuscribir(sub.endpoint);
        await sub.unsubscribe();
      }
      this.estado.set('inactivo');
    } catch {
      this.error.set('No se pudo desactivar las notificaciones.');
    }
  }
}
