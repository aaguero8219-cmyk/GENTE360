import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';
import type { Dependiente } from './expediente.api';

export type TipoIdentificacion = 'Cedula' | 'Dimex' | 'Pasaporte';
export type EstadoActualizacion = 'Solicitada' | 'Aprobada' | 'Rechazada' | 'Cancelada';

export interface ContactoEmergencia { nombre: string; parentesco: string; telefono: string }
export interface Beneficiario { nombre: string; identificacion: string; parentesco: string; porcentaje: number }

/** Datos sensibles propuestos; todo es opcional (lo ausente no cambia). Las listas reemplazan a las vigentes. */
export interface CambiosDatos {
  nombre?: string | null; primerApellido?: string | null; segundoApellido?: string | null;
  fechaNacimiento?: string | null; tipoIdentificacion?: string | null; numeroIdentificacion?: string | null;
  contactosEmergencia?: ContactoEmergencia[] | null; beneficiarios?: Beneficiario[] | null;
  estadoCivil?: string | null; nacionalidad?: string | null; sexo?: string | null; dependientes?: Dependiente[] | null;
}

export interface SolicitudActualizacion {
  id: number; personaId: number; estado: EstadoActualizacion; cambios: CambiosDatos; valoresAnteriores: CambiosDatos;
  justificacion: string | null; fechaCreacion: string; motivoResolucion?: string | null;
}
export interface ItemBandejaActualizacion { solicitud: SolicitudActualizacion; persona: { id: number; nombre: string } }
export interface PaginaBandejaActualizaciones { items: ItemBandejaActualizacion[]; total: number }

/** El API serializa los JSON guardados en PascalCase; se normalizan las claves a camelCase (tambien
 * las del snapshot nuevo: EstadoCivil, Nacionalidad, Sexo y Dependientes, con sus objetos anidados). */
function camel(v: unknown): unknown {
  if (Array.isArray(v)) return v.map(camel);
  if (v && typeof v === 'object') {
    return Object.fromEntries(Object.entries(v as Record<string, unknown>).map(([k, x]) => [k.charAt(0).toLowerCase() + k.slice(1), camel(x)]));
  }
  return v;
}
function normalizar(s: SolicitudActualizacion): SolicitudActualizacion {
  return { ...s, cambios: (camel(s.cambios) ?? {}) as CambiosDatos, valoresAnteriores: (camel(s.valoresAnteriores) ?? {}) as CambiosDatos };
}

/** Actualizacion de datos sensibles: autoservicio (/me) y bandeja de aprobacion (la API valida permisos). */
@Injectable({ providedIn: 'root' })
export class ActualizacionesApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  async solicitar(cambios: CambiosDatos, justificacion?: string): Promise<SolicitudActualizacion> {
    return normalizar(await this.api.post<SolicitudActualizacion>('/me/actualizaciones', { cambios, justificacion }));
  }
  async misActualizaciones(): Promise<SolicitudActualizacion[]> {
    return (await this.api.get<SolicitudActualizacion[]>('/me/actualizaciones')).map(normalizar);
  }
  cancelar(id: number): Promise<SolicitudActualizacion> { return this.api.post(`/me/actualizaciones/${id}/cancelar`, {}); }

  async bandeja(pagina: number, tamano: number): Promise<PaginaBandejaActualizaciones> {
    const r = await this.api.get<PaginaBandejaActualizaciones>(`/actualizaciones/bandeja?pagina=${pagina}&tamano=${tamano}`);
    return { ...r, items: r.items.map(i => ({ ...i, solicitud: normalizar(i.solicitud) })) };
  }
  aprobar(id: number): Promise<unknown> { return this.stepUp.post(`/actualizaciones/${id}/aprobar`, {}); }
  rechazar(id: number, motivo: string): Promise<unknown> { return this.api.post(`/actualizaciones/${id}/rechazar`, { motivo }); }
}
