import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

/** Usuario de la institucion (espejo de UsuariosEndpoints.UsuarioLista). */
export interface UsuarioLista {
  id: number;
  correo: string;
  nombre: string;
  activo: boolean;
  mfaHabilitado: boolean;
  personaId: number | null;
  personaNombre: string | null;
  roles: string[];
}

export interface AltaUsuario { correo: string; nombre: string; rolIds: number[] }

/** Acceso al API de usuarios (lista y enlace usuario-persona). */
@Injectable({ providedIn: 'root' })
export class UsuariosApi {
  private readonly api = inject(ApiService);

  listar(): Promise<UsuarioLista[]> {
    return this.api.get<UsuarioLista[]>('/usuarios');
  }

  /** Liga la persona al usuario; personaId null la desliga. */
  asignarPersona(id: number, personaId: number | null): Promise<void> {
    return this.api.put<void>(`/usuarios/${id}/persona`, { personaId });
  }

  crear(dto: AltaUsuario): Promise<{ id: number; claveTemporal: string }> {
    return this.api.post('/usuarios', dto);
  }

  editar(id: number, dto: { nombre: string; activo: boolean }): Promise<void> {
    return this.api.put(`/usuarios/${id}`, dto);
  }

  asignarRoles(id: number, rolIds: number[]): Promise<void> {
    return this.api.put(`/usuarios/${id}/roles`, { rolIds });
  }

  resetClave(id: number): Promise<{ claveTemporal: string }> {
    return this.api.post(`/usuarios/${id}/reset-clave`, {});
  }
}
