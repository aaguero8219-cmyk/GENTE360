import { Injectable, signal } from '@angular/core';

export const CLAVE_PREFS = 'g360-prefs';

export type Marca = '' | 'tema-ifam' | 'tema-esmeralda' | 'tema-uva';
export type Modo = '' | 'oscuro';
export type Densidad = '' | 'densa';
export type Radio = '' | 'r-recto' | 'r-redondo';

interface Prefs { marca: Marca; modo: Modo; densidad: Densidad; radio: Radio }

const HEX = /^#[0-9a-fA-F]{6}$/;
const POR_DEFECTO: Prefs = { marca: '', modo: '', densidad: '', radio: '' };
const CLASES: Record<keyof Prefs, string[]> = {
  marca: ['tema-ifam', 'tema-esmeralda', 'tema-uva'],
  modo: ['oscuro'],
  densidad: ['densa'],
  radio: ['r-recto', 'r-redondo'],
};

/** Preferencias de apariencia: clases en <body>, persistidas en localStorage. */
@Injectable({ providedIn: 'root' })
export class TemaService {
  private readonly inicial = this.leer();
  readonly marca = signal<Marca>(this.inicial.marca);
  readonly modo = signal<Modo>(this.inicial.modo);
  readonly densidad = signal<Densidad>(this.inicial.densidad);
  readonly radio = signal<Radio>(this.inicial.radio);
  /** Colores de la marca de la institucion (hex #rrggbb); null = los del tema elegido. */
  readonly colores = signal<{ primario: string; secundario: string } | null>(null);

  /** Aplica las preferencias vigentes al <body>. */
  aplicar(): void {
    const prefs = this.actual();
    for (const grupo of Object.keys(CLASES) as (keyof Prefs)[]) {
      document.body.classList.remove(...CLASES[grupo]);
      if (prefs[grupo]) document.body.classList.add(prefs[grupo]);
    }
  }

  /** Refleja los colores de la marca de la institucion en el <body> (solo hex validos). */
  aplicarMarca(primario?: string, secundario?: string): void {
    const p = primario && HEX.test(primario) ? primario : null;
    const sec = secundario && HEX.test(secundario) ? secundario : null;
    const st = document.body.style;
    for (const v of ['--is-azul', '--color-accion', '--color-primario', '--is-violeta']) st.removeProperty(v);
    if (!p && !sec) { this.colores.set(null); return; }
    this.colores.set({ primario: p ?? '', secundario: sec ?? '' });
    if (p) { st.setProperty('--is-azul', p); st.setProperty('--color-accion', p); st.setProperty('--color-primario', p); }
    if (sec) st.setProperty('--is-violeta', sec);
  }

  setMarca(v: Marca): void { this.marca.set(v); this.guardar(); }
  setModo(v: Modo): void { this.modo.set(v); this.guardar(); }
  setDensidad(v: Densidad): void { this.densidad.set(v); this.guardar(); }
  setRadio(v: Radio): void { this.radio.set(v); this.guardar(); }

  private actual(): Prefs {
    return { marca: this.marca(), modo: this.modo(), densidad: this.densidad(), radio: this.radio() };
  }

  private guardar(): void {
    this.aplicar();
    try {
      localStorage.setItem(CLAVE_PREFS, JSON.stringify(this.actual()));
    } catch { /* modo privado o almacenamiento bloqueado: se aplica sin persistir */ }
  }

  private leer(): Prefs {
    try {
      const crudo = localStorage.getItem(CLAVE_PREFS);
      const guardado = (crudo ? JSON.parse(crudo) : {}) as Record<string, unknown>;
      const prefs: Prefs = { ...POR_DEFECTO };
      // lista blanca: solo valores conocidos llegan a classList
      for (const g of Object.keys(CLASES) as (keyof Prefs)[]) {
        const v = guardado?.[g];
        if (typeof v === 'string' && CLASES[g].includes(v)) (prefs[g] as string) = v;
      }
      return prefs;
    } catch {
      return { ...POR_DEFECTO };
    }
  }
}
