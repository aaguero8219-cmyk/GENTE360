import { Injectable, signal } from '@angular/core';

/** Contexto del cascaron que las paginas fijan (migas, usuario, organizacion). */
@Injectable({ providedIn: 'root' })
export class ShellService {
  readonly migas = signal<string[]>([]);
  readonly usuario = signal('Usuario');
  readonly rol = signal('');
  readonly organizacion = signal('Gente 360');
  readonly orgEtiqueta = signal('');
}
