import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface ItemCatalogo { id: number; nombre: string }
export interface TipoDocumental { id: number; codigo: string; nombre: string; activo: boolean }

/** Catalogos de solo lectura usados por los formularios del expediente. */
@Injectable({ providedIn: 'root' })
export class CatalogosApi {
  private readonly api = inject(ApiService);

  niveles(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/niveles-academicos'); }
  instituciones(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/instituciones-educativas'); }
  paises(): Promise<ItemCatalogo[]> { return this.api.get('/catalogos/paises'); }
  tiposDocumentales(): Promise<TipoDocumental[]> { return this.api.get('/catalogos/tipos-documentales'); }
}
