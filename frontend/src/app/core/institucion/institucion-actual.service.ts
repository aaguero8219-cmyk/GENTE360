import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { ApiService } from '@core/api/api';
import { SesionStore } from '@core/auth/sesion.store';
import { TemaService } from '@core/tema/tema.service';

interface RespuestaInstitucion {
  nombre: string; tipo: string; codigo: string | null;
  terminologiaJson: string; marcaJson: string; modulosJson: string;
}

function objeto(json: string): Record<string, unknown> {
  try {
    const v: unknown = JSON.parse(json);
    return v && typeof v === 'object' && !Array.isArray(v) ? (v as Record<string, unknown>) : {};
  } catch { return {}; }
}

/**
 * Institucion del usuario en sesion: al haber sesion con institucion lee GET /me/institucion,
 * aplica la marca al tema y expone la terminologia. Un fallo no rompe la app (valores por defecto).
 */
@Injectable({ providedIn: 'root' })
export class InstitucionActualService {
  private readonly api = inject(ApiService);
  private readonly sesion = inject(SesionStore);
  private readonly tema = inject(TemaService);
  private peticion = 0;
  private hayDatos = false;

  readonly nombre = signal('');
  readonly terminologia = signal<Record<string, string>>({});
  readonly modulos = signal<string[]>([]);
  readonly cargada = computed(() => this.nombre() !== '');

  constructor() {
    effect(() => {
      const usuario = this.sesion.haySesion() ? this.sesion.usuario() : null;
      const institucion = usuario?.institucionId ?? null;
      untracked(() => { if (institucion) void this.cargar(); else if (this.hayDatos) this.limpiar(); });
    });
  }

  async cargar(): Promise<void> {
    const mia = ++this.peticion;
    try {
      const r = await this.api.get<RespuestaInstitucion | null>('/me/institucion');
      if (mia !== this.peticion) return; // llego tarde: la sesion cambio
      if (!r) { this.limpiar(); return; }
      this.hayDatos = true;
      this.nombre.set(r.nombre);
      const term: Record<string, string> = {};
      for (const [k, v] of Object.entries(objeto(r.terminologiaJson))) if (typeof v === 'string' && v.trim()) term[k] = v.trim();
      this.terminologia.set(term);
      const marca = objeto(r.marcaJson);
      this.tema.aplicarMarca(
        typeof marca['colorPrimario'] === 'string' ? marca['colorPrimario'] : undefined,
        typeof marca['colorSecundario'] === 'string' ? marca['colorSecundario'] : undefined);
      try {
        const m: unknown = JSON.parse(r.modulosJson);
        this.modulos.set(Array.isArray(m) ? m.filter((x): x is string => typeof x === 'string') : []);
      } catch { this.modulos.set([]); }
    } catch {
      if (mia === this.peticion) this.limpiar();
    }
  }

  private limpiar(): void {
    this.peticion++;
    this.hayDatos = false;
    this.nombre.set('');
    this.terminologia.set({});
    this.modulos.set([]);
    this.tema.aplicarMarca();
  }
}
