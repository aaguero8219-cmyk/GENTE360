import { Injectable, computed, signal } from '@angular/core';

export const CLAVE_TOKEN = 'g360_token';

export interface UsuarioSesion {
  sub: string;
  /** null = usuario de plataforma (sin institucion). */
  institucionId: string | null;
  roles: string[];
  /** Permisos opcionales del claim "permisos" (la API sigue siendo la autoridad). */
  permisos?: string[];
  /** La cuenta debe cambiar su clave (claim debe_cambiar_clave); ausente si no aplica. */
  debeCambiarClave?: boolean;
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
    const per = p['permisos'];
    const usuario: UsuarioSesion = { sub: p['sub'], institucionId: inst ? String(inst) : null, roles };
    if (Array.isArray(per)) usuario.permisos = per.map(String);
    const dcc = p['debe_cambiar_clave'];
    if (dcc === true || dcc === 'true') usuario.debeCambiarClave = true;
    return usuario;
  } catch {
    return null;
  }
}

function expiracion(token: string): number | null {
  try {
    const b64 = (token.split('.')[1] ?? '').replace(/-/g, '+').replace(/_/g, '/');
    const p = JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(b64), (c) => c.charCodeAt(0)))) as Record<string, unknown>;
    return typeof p['exp'] === 'number' ? p['exp'] : null;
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

  readonly debeCambiarClave = computed(() => this.usuario()?.debeCambiarClave ?? false);

  /** Reto MFA vigente entre /login y /mfa (solo en memoria). */
  readonly retoPendiente = signal<string | null>(null);

  /** Sesion valida: token decodificable y no vencido (solo UI; la API valida). */
  readonly haySesion = computed(() => {
    const t = this.token();
    if (!t || !this.usuario()) return false;
    const exp = expiracion(t);
    return exp === null || exp * 1000 > Date.now();
  });

  entrar(token: string): void {
    this.token.set(token);
    try { localStorage.setItem(CLAVE_TOKEN, token); } catch { /* sin almacenamiento */ }
  }

  salir(): void {
    this.token.set(null);
    this.retoPendiente.set(null);
    try { localStorage.removeItem(CLAVE_TOKEN); } catch { /* sin almacenamiento */ }
  }
}
