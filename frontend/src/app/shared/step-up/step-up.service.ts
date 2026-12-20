import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { ApiService } from '@core/api/api';
import { MfaApi } from '@core/api/mfa.api';
import { textoDelApi } from '@core/api/errores-api';

export type MetodoStepUp = 'clave' | 'totp';
export type ModoStepUp = 'Clave' | 'ClaveOTotp';
export interface CredencialStepUp { metodo: MetodoStepUp; codigo: string }

/** Solicitud abierta del dialogo (la pinta StepUpDialogComponent). */
export interface SolicitudStepUp {
  /** Se muestra cuando la credencial anterior fue rechazada. */
  error: string;
  puedeTotp: boolean;
  resolver: (c: CredencialStepUp | null) => void;
}

/** Cancelacion silenciosa: el usuario cerro el dialogo de re-verificacion. */
export class StepUpCancelado extends Error {
  constructor() { super('step_up_cancelado'); }
}

/**
 * Re-verificacion del aprobador (Inc 22). Abre el dialogo, obtiene la credencial y la adjunta
 * como X-StepUp-Metodo / X-StepUp-Codigo a la aprobacion; si el backend responde step_up_invalido
 * vuelve a pedirla una vez. Si el usuario cancela, la promesa se rechaza con StepUpCancelado.
 */
@Injectable({ providedIn: 'root' })
export class StepUpService {
  private readonly api = inject(ApiService);
  private readonly mfa = inject(MfaApi);

  /** Solicitud en curso (null = dialogo cerrado). */
  readonly solicitud = signal<SolicitudStepUp | null>(null);

  private modoCache: ModoStepUp | null = null;
  private mfaCache: boolean | null = null;

  /** Modo de la institucion (cacheado en la sesion; forzar=true relee). */
  async modo(forzar = false): Promise<ModoStepUp> {
    if (forzar || !this.modoCache) {
      const r = await this.api.get<{ modo: ModoStepUp }>('/aprobaciones/config/step-up');
      this.modoCache = r.modo === 'ClaveOTotp' ? 'ClaveOTotp' : 'Clave';
    }
    return this.modoCache;
  }

  async guardarModo(modo: ModoStepUp): Promise<ModoStepUp> {
    const r = await this.api.put<{ modo: ModoStepUp }>('/aprobaciones/config/step-up', { modo });
    this.modoCache = r?.modo === 'ClaveOTotp' ? 'ClaveOTotp' : modo;
    return this.modoCache;
  }

  /** TOTP solo se ofrece si la institucion lo permite y el usuario tiene MFA habilitado. */
  private async puedeTotp(): Promise<boolean> {
    try {
      if ((await this.modo()) !== 'ClaveOTotp') return false;
      if (this.mfaCache === null) this.mfaCache = (await this.mfa.estado()).habilitado;
      return this.mfaCache;
    } catch {
      return false;
    }
  }

  /** Abre el dialogo y devuelve la credencial, o null si se cancela. */
  async pedir(error = ''): Promise<CredencialStepUp | null> {
    const puedeTotp = await this.puedeTotp();
    return new Promise<CredencialStepUp | null>((resolve) => {
      this.solicitud.set({
        error, puedeTotp,
        resolver: (c) => { this.solicitud.set(null); resolve(c); },
      });
    });
  }

  /** POST de una aprobacion con step-up. Reintenta una vez ante step_up_invalido. */
  async post<T>(ruta: string, cuerpo: unknown): Promise<T> {
    let cred = await this.pedir();
    if (!cred) throw new StepUpCancelado();
    for (let intento = 0; ; intento++) {
      try {
        return await this.api.post<T>(ruta, cuerpo, { 'X-StepUp-Metodo': cred.metodo, 'X-StepUp-Codigo': cred.codigo });
      } catch (e) {
        if (intento >= 1 || !(e instanceof HttpErrorResponse) || !esStepUp(e, 'step_up_invalido')) throw e;
        cred = await this.pedir('La credencial no es v\u00e1lida. Intente de nuevo.');
        if (!cred) throw new StepUpCancelado();
      }
    }
  }
}

function esStepUp(e: HttpErrorResponse, codigo: string): boolean {
  return e.status === 400 && (textoDelApi(e).includes(codigo) || JSON.stringify(e.error ?? '').includes(codigo));
}
