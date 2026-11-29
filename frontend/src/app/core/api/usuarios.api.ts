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
}
