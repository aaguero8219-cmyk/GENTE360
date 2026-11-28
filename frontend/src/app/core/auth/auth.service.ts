import { Injectable, inject, signal } from '@angular/core';
import { ApiService } from '@core/api/api';
import { SesionStore } from './sesion.store';

export interface RespuestaLogin { requiereMfa: boolean; reto?: string; token?: string }

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ApiService);
  private readonly sesion = inject(SesionStore);

  /** Reto MFA vigente entre /login y /mfa (solo en memoria). */
  readonly retoPendiente = signal<string | null>(null);

  async login(correo: string, contrasena: string, codigoInstitucion?: string): Promise<RespuestaLogin> {
    const cuerpo: Record<string, string> = { correo, contrasena };
    if (codigoInstitucion) cuerpo['codigoInstitucion'] = codigoInstitucion;
    const res = await this.api.post<RespuestaLogin>('/auth/login', cuerpo);
    if (res.requiereMfa) {
      this.retoPendiente.set(res.reto ?? null);
    } else if (res.token) {
      this.sesion.entrar(res.token);
    }
    return res;
  }

  async confirmarMfa(reto: string, codigo: string): Promise<{ token: string }> {
    const res = await this.api.post<{ token: string }>('/auth/mfa', { reto, codigo });
    this.sesion.entrar(res.token);
    this.retoPendiente.set(null);
    return res;
  }
}
