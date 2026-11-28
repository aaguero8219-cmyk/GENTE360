import { Injectable, computed, signal } from '@angular/core';

export const CLAVE_TOKEN = 'g360_token';

export interface UsuarioSesion {
  sub: string;
  /** null = usuario de plataforma (sin institucion). */
  institucionId: string | null;
  roles: string[];
}

function leerToken(): string | null {
  try { return localStorage.getItem(CLAVE_TOKEN); } catch { return null; }
}

/** Decodifica el payload del JWT solo para la UI; la API es quien valida. */
function decodificar(token: string): UsuarioSesion | null {
  try {
    const parte = token.split('.')[1];
    if (!parte) return null;
    const b64 = parte.replace(/-/g, '+').replace(/_/g, '/');
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    const p = JSON.parse(new TextDecoder().decode(bytes)) as Record<string, unknown>;
    if (typeof p['sub'] !== 'string') return null;
    const rol = p['role'];
    const roles = Array.isArray(rol) ? rol.map(String) : rol ? [String(rol)] : [];
    const inst = p['institucion_id'];
    return { sub: p['sub'], institucionId: inst ? String(inst) : null, roles };
  } catch {
    return null;
  }
}

/** Sesion del usuario: token persistido y usuario derivado del JWT. */
@Injectable({ providedIn: 'root' })
export class SesionStore {
  readonly token = signal<string | null>(leerToken());
  readonly usuario = computed(() => {
    const t = this.token();
    return t ? decodificar(t) : null;
  });

  entrar(token: string): void {
    this.token.set(token);
    try { localStorage.setItem(CLAVE_TOKEN, token); } catch { /* sin almacenamiento */ }
  }

  salir(): void {
    this.token.set(null);
    try { localStorage.removeItem(CLAVE_TOKEN); } catch { /* sin almacenamiento */ }
  }
}
