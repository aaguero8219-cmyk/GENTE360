import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EstadoConstanciaOficial = 'Solicitada' | 'EnFirma' | 'Firmada' | 'Rechazada';

/** Solicitud de constancia OFICIAL (firmada por RH con RUBRICA). */
export interface SolicitudConstanciaOficial {
  id: number;
  personaId: number;
  /** Nombre del funcionario; solo lo trae la bandeja de RH (join con Persona). */
  nombre?: string;
  tipo: string;
  estado: EstadoConstanciaOficial | string;
  fechaSolicitud: string;
  fechaFirma?: string | null;
  tienePdfFirmado: boolean;
  motivoRechazo?: string | null;
}

/** Constancias oficiales: autoservicio (funcionario) y bandeja de RH (permiso constancias.emitir). */
@Injectable({ providedIn: 'root' })
export class ConstanciasOficialesApi {
  private readonly api = inject(ApiService);

  solicitar(tipo: string): Promise<SolicitudConstanciaOficial> {
    return this.api.post('/me/constancias/oficiales', { tipo });
  }

  mias(): Promise<SolicitudConstanciaOficial[]> {
    return this.api.get('/me/constancias/oficiales');
  }

  descargar(id: number, archivo: string): Promise<void> {
    return this.api.descargar(`/me/constancias/oficiales/${id}/pdf`, archivo);
  }

  bandeja(): Promise<SolicitudConstanciaOficial[]> {
    return this.api.get('/constancias/oficiales/bandeja');
  }

  emitir(id: number): Promise<{ urlFirma: string }> {
    return this.api.post(`/constancias/oficiales/${id}/emitir`, {});
  }

  rechazar(id: number, motivo: string): Promise<SolicitudConstanciaOficial> {
    return this.api.post(`/constancias/oficiales/${id}/rechazar`, { motivo });
  }
}
