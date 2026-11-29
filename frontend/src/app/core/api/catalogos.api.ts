import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface ItemCatalogo { id: number; nombre: string }
export interface TipoDocumental { id: number; codigo: string; nombre: string; activo: boolean }
export interface ClasePuesto { id: number; codigo: string; nombre: string; activo: boolean }
export interface Unidad {
  id: number; codigo: string; nombre: string; padreId: number | null; jefaturaPersonaId: number | null; activo: boolean;
}
export interface AltaSimple { codigo: string; nombre: string; activo: boolean }
export interface AltaUnidad extends AltaSimple { padreId: number | null }

/** Catalogos: globales de solo lectura y catalogos de la institucion (escritura con catalogos.editar). */
@Injectable({ providedIn: 'root' })
export class CatalogosApi {
  private readonly api = inject(ApiService);

  niveles(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/niveles-academicos'); }
  instituciones(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/instituciones-educativas'); }
  paises(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/paises'); }

  unidades(): Promise<Unidad[]> { return this.api.get('/catalogos/unidades'); }
  crearUnidad(a: AltaUnidad): Promise<Unidad> { return this.api.post('/catalogos/unidades', a); }
  actualizarUnidad(id: number, a: AltaUnidad): Promise<Unidad> { return this.api.put(`/catalogos/unidades/${id}`, a); }
  desactivarUnidad(id: number): Promise<void> { return this.api.delete(`/catalogos/unidades/${id}`); }

  clasesPuesto(): Promise<ClasePuesto[]> { return this.api.get('/catalogos/clases-puesto'); }
  crearClasePuesto(a: AltaSimple): Promise<ClasePuesto> { return this.api.post('/catalogos/clases-puesto', a); }
  actualizarClasePuesto(id: number, a: AltaSimple): Promise<ClasePuesto> { return this.api.put(`/catalogos/clases-puesto/${id}`, a); }
  desactivarClasePuesto(id: number): Promise<void> { return this.api.delete(`/catalogos/clases-puesto/${id}`); }

  tiposDocumentales(): Promise<TipoDocumental[]> { return this.api.get('/catalogos/tipos-documentales'); }
  crearTipoDocumental(a: AltaSimple): Promise<TipoDocumental> { return this.api.post('/catalogos/tipos-documentales', a); }
  actualizarTipoDocumental(id: number, a: AltaSimple): Promise<TipoDocumental> { return this.api.put(`/catalogos/tipos-documentales/${id}`, a); }
  desactivarTipoDocumental(id: number): Promise<void> { return this.api.delete(`/catalogos/tipos-documentales/${id}`); }
}
