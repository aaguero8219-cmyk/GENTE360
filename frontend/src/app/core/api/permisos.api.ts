import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export type UnidadMedida = 'Dias' | 'Horas';
export interface AltaTipoPermiso {
  nombre: string; codigo: string; conGoce: boolean; unidadMedida: UnidadMedida; afectaAntiguedad: boolean;
  topeAnual: number | null; requiereJustificacion: boolean; activo: boolean;
}
export interface TipoPermiso extends AltaTipoPermiso { id: number }

const B = '/permisos/config/tipos';

/** Configuracion de tipos de permiso/licencia (todo exige permisos.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class PermisosApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  tipos(soloActivos = false): Promise<TipoPermiso[]> { return this.api.get(B + (soloActivos ? '?soloActivos=true' : '')); }
  crearTipo(a: AltaTipoPermiso): Promise<TipoPermiso> { return this.api.post(B, a); }
  actualizarTipo(id: number, a: AltaTipoPermiso): Promise<TipoPermiso> { return this.api.put(`${B}/${id}`, a); }
}

export type EstadoPermiso = 'Solicitada' | 'Aprobada' | 'Rechazada' | 'Cancelada';
export interface SaldoTipoPermiso {
  tipoPermisoId: number; nombre: string; codigo: string; conGoce: boolean; unidad: UnidadMedida;
  tope: number | null; consumido: number; disponible: number | null; tieneTope: boolean;
}
export interface SolicitudPermiso {
  id: number; personaId: number; tipoPermisoId: number; fechaDesde: string | null; fechaHasta: string | null;
  fecha: string | null; horaInicio: string | null; horaFin: string | null; cantidad: number;
  justificacion: string | null; estado: EstadoPermiso; motivoResolucion?: string | null; fechaCreacion: string;
}
export interface AltaSolicitudPermiso {
  tipoPermisoId: number; fechaDesde?: string; fechaHasta?: string; fecha?: string;
  horaInicio?: string; horaFin?: string; justificacion?: string;
}
export interface ItemBandejaPermiso {
  id: number; personaId: number; personaNombre: string; unidadId?: number | null; tipoPermisoId: number; tipoNombre: string;
  unidad: UnidadMedida; fechaInicio: string; fechaFin?: string | null; cantidad: number; fechaCreacion: string;
}
export interface PaginaBandejaPermisos { items: ItemBandejaPermiso[]; total: number }

/** Solicitudes de permisos: lado RH (expediente), autoservicio y aprobacion (la API valida permisos y alcance). */
@Injectable({ providedIn: 'root' })
export class PermisosSolicitudesApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  saldosPersona(id: number, anio?: number): Promise<SaldoTipoPermiso[]> {
    return this.api.get(`/personas/${id}/permisos/saldos` + (anio != null ? `?anio=${anio}` : ''));
  }
  solicitudesPersona(id: number): Promise<SolicitudPermiso[]> { return this.api.get(`/personas/${id}/permisos`); }
  crearPersona(id: number, a: AltaSolicitudPermiso): Promise<SolicitudPermiso> { return this.api.post(`/personas/${id}/permisos`, a); }
  cancelarPersona(id: number, sid: number): Promise<SolicitudPermiso> { return this.api.post(`/personas/${id}/permisos/${sid}/cancelar`, {}); }

  // Autoservicio (sin persona ligada la API responde 409). La lista propia va en /solicitudes: GET /me/permisos son los permisos de seguridad.
  misSaldos(anio?: number): Promise<SaldoTipoPermiso[]> { return this.api.get('/me/permisos/saldos' + (anio != null ? `?anio=${anio}` : '')); }
  misSolicitudes(): Promise<SolicitudPermiso[]> { return this.api.get('/me/permisos/solicitudes'); }
  crearMia(a: AltaSolicitudPermiso): Promise<SolicitudPermiso> { return this.api.post('/me/permisos', a); }
  cancelarMia(id: number): Promise<SolicitudPermiso> { return this.api.post(`/me/permisos/${id}/cancelar`, {}); }

  bandeja(pagina: number, tamano: number): Promise<PaginaBandejaPermisos> {
    return this.api.get(`/permisos/bandeja?pagina=${pagina}&tamano=${tamano}`);
  }
  aprobar(id: number): Promise<SolicitudPermiso> { return this.stepUp.post(`/permisos/${id}/aprobar`, {}); }
  rechazar(id: number, motivo: string): Promise<SolicitudPermiso> { return this.api.post(`/permisos/${id}/rechazar`, { motivo }); }
}
