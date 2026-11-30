import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface RolLista { id: number; nombre: string; esAdmin: boolean; activo: boolean; permisos: string[] }
export interface PermisoCatalogo { recurso: string; accion: string; clave: string }
export interface AltaRol { nombre: string; esAdmin: boolean; permisos: string[] }
export interface CambioRol extends AltaRol { activo: boolean }

/** Roles de la institucion y catalogo global de permisos (lectura roles.ver, escritura roles.editar). */
@Injectable({ providedIn: 'root' })
export class RolesApi {
  private readonly api = inject(ApiService);

  listar(): Promise<RolLista[]> { return this.api.get('/roles'); }
  permisos(): Promise<PermisoCatalogo[]> { return this.api.get('/permisos'); }
  crear(dto: AltaRol): Promise<{ id: number }> { return this.api.post('/roles', dto); }
  actualizar(id: number, dto: CambioRol): Promise<void> { return this.api.put(`/roles/${id}`, dto); }
  desactivar(id: number): Promise<void> { return this.api.delete(`/roles/${id}`); }
}
