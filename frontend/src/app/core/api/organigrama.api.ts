import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface TipoUnidad { id: number; codigo: string; nombre: string; nivelDefault: number; orden: number; activo: boolean }
export interface AltaTipoUnidad { codigo: string; nombre: string; nivelDefault: number; orden: number; activo: boolean }

export interface JefaturaUnidad {
  id: number; unidadId: number; personaId: number; vigenciaDesde: string; vigenciaHasta: string | null; observacion: string | null;
}
export interface AltaJefatura { personaId: number; desde: string; hasta?: string | null; observacion?: string | null }

export type AlcanceDelegacion = 'Todos' | 'PorTramite';
export type MotivoDelegacion = 'Vacaciones' | 'Incapacidad' | 'Permiso' | 'Recargo' | 'Permanente';
export interface Delegacion {
  id: number; personaDeleganteId: number; personaSuplenteId: number; alcance: AlcanceDelegacion; tipoTramite: string | null;
  vigenciaDesde: string; vigenciaHasta: string | null; motivo: MotivoDelegacion; origen: 'Manual' | 'AutoAusencia';
  limiteMonto: number | null; observacion: string | null;
}
export interface AltaDelegacion {
  delegante: number; suplente: number; alcance: AlcanceDelegacion; tipoTramite?: string | null;
  desde: string; hasta?: string | null; motivo: MotivoDelegacion; limiteMonto?: number | null; observacion?: string | null;
}

export interface NodoArbol {
  id: number; codigo: string; nombre: string; padreId: number | null; tipo: { codigo: string; nombre: string } | null;
  nivelJerarquico: number; jefatura: { personaId: number; nombre: string } | null; hijos: NodoArbol[];
}
export interface Hueco { unidadId: number; codigo: string; nombre: string; tipo: 'SinJefatura' | 'SinTipo' | string }

export interface PasoCadena {
  orden: number; unidadId: number | null; rol: string; personaTitularId: number | null; personaEfectivaId: number | null;
  esSuplente: boolean; nota: string | null;
}
export interface CadenaResuelta { tramite: string; solicitanteId: number; fecha: string; pasos: PasoCadena[]; tieneHuecos: boolean }

export interface SnapshotCadena {
  id: number; entidadTipo: string; entidadId: number; fechaResolucion: string; cadena: unknown;
  registradoPor: number | null; fechaCreacion: string;
}

/** Organigrama funcional: tipos de unidad, jefaturas con vigencia, delegaciones y cadena de aprobadores. */
@Injectable({ providedIn: 'root' })
export class OrganigramaApi {
  private readonly api = inject(ApiService);

  tiposUnidad(): Promise<TipoUnidad[]> { return this.api.get('/organigrama/tipos-unidad'); }
  crearTipo(a: AltaTipoUnidad): Promise<TipoUnidad> { return this.api.post('/organigrama/tipos-unidad', a); }
  actualizarTipo(id: number, a: AltaTipoUnidad): Promise<TipoUnidad> { return this.api.put(`/organigrama/tipos-unidad/${id}`, a); }
  desactivarTipo(id: number): Promise<void> { return this.api.delete(`/organigrama/tipos-unidad/${id}`); }

  jefaturas(unidadId: number): Promise<JefaturaUnidad[]> { return this.api.get(`/organigrama/unidades/${unidadId}/jefaturas`); }
  asignarJefatura(unidadId: number, body: AltaJefatura): Promise<JefaturaUnidad> {
    return this.api.post(`/organigrama/unidades/${unidadId}/jefaturas`, body);
  }
  cerrarJefatura(id: number, hasta?: string): Promise<void> {
    return this.api.delete(`/organigrama/jefaturas/${id}` + (hasta ? `?hasta=${encodeURIComponent(hasta)}` : ''));
  }

  delegaciones(personaId?: number): Promise<Delegacion[]> {
    return this.api.get('/organigrama/delegaciones' + (personaId ? `?persona=${personaId}` : ''));
  }
  crearDelegacion(body: AltaDelegacion): Promise<Delegacion> { return this.api.post('/organigrama/delegaciones', body); }
  eliminarDelegacion(id: number): Promise<void> { return this.api.delete(`/organigrama/delegaciones/${id}`); }

  arbol(): Promise<NodoArbol[]> { return this.api.get('/organigrama/arbol'); }
  huecos(): Promise<Hueco[]> { return this.api.get('/organigrama/huecos'); }
  cadenaAprobadores(tramite: string, solicitante: number, fecha?: string): Promise<CadenaResuelta> {
    const p = new URLSearchParams({ tramite, solicitante: String(solicitante) });
    if (fecha) p.set('fecha', fecha);
    return this.api.get('/aprobadores?' + p.toString());
  }
  snapshots(entidadTipo: string, entidadId: number): Promise<SnapshotCadena[]> {
    return this.api.get(`/organigrama/snapshots?entidadTipo=${encodeURIComponent(entidadTipo)}&entidadId=${entidadId}`);
  }
}
