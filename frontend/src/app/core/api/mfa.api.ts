import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface EnrolamientoMfa { secretoBase32: string; uriProvisionamiento: string }

/** Autoservicio de la verificacion en dos pasos (TOTP) del usuario autenticado. */
@Injectable({ providedIn: 'root' })
export class MfaApi {
  private readonly api = inject(ApiService);

  estado(): Promise<{ habilitado: boolean }> { return this.api.get('/me/mfa'); }
  iniciar(): Promise<EnrolamientoMfa> { return this.api.post('/me/mfa/iniciar', {}); }
  confirmar(codigo: string): Promise<void> { return this.api.post('/me/mfa/confirmar', { codigo }); }
  desactivar(codigo: string): Promise<void> { return this.api.post('/me/mfa/desactivar', { codigo }); }
}
