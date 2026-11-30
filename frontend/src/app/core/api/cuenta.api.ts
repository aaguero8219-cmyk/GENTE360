import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

/** Autoservicio de la cuenta del usuario autenticado. */
@Injectable({ providedIn: 'root' })
export class CuentaApi {
  private readonly api = inject(ApiService);

  /** Cambia la clave; el API devuelve un token nuevo (sin la marca de cambio obligatorio). */
  cambiarClave(claveActual: string, claveNueva: string): Promise<{ token: string }> {
    return this.api.post<{ token: string }>('/me/clave', { claveActual, claveNueva });
  }
}
