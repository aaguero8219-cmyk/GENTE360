import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

/** Resultado de la verificacion publica de una constancia (GET /publico/constancias/{codigo}). */
export interface VerificacionPublica {
  institucion: string; persona: string; tipo: string; fechaEmision: string; estado: string; huella: string;
}

/** Verificacion publica: funciona sin sesion (el interceptor no agrega cabecera si no hay token). */
@Injectable({ providedIn: 'root' })
export class ConstanciasPublicoApi {
  private readonly api = inject(ApiService);

  /** Devuelve null cuando el codigo no existe (404). */
  async verificar(codigo: string): Promise<VerificacionPublica | null> {
    try {
      return await this.api.get<VerificacionPublica>('/publico/constancias/' + encodeURIComponent(codigo));
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 404) return null;
      throw e;
    }
  }
}
