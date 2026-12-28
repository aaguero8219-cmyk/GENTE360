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
  /** Lectura en curso y la institucion para la que se pidio (null si no hay): la esperan los guards que usan modulos(). */
  private enCurso: { inst: string | null; p: Promise<void> } | null = null;

  readonly nombre = signal('');
  readonly terminologia = signal<Record<string, string>>({});
  readonly modulos = signal<string[]>([]);
  readonly cargada = computed(() => this.nombre() !== '');

  constructor() {
    effect(() => {
      const usuario = this.sesion.haySesion() ? this.sesion.usuario() : null;
      const institucion = usuario?.institucionId ?? null;
      // Si listo() ya inicio la lectura de esta misma institucion (guard al recargar), no se repite.
      untracked(() => { if (institucion) { if (this.enCurso?.inst !== institucion) void this.cargar(); } else if (this.hayDatos) this.limpiar(); });
    });
  }

  cargar(): Promise<void> {
    const actual = { inst: this.sesion.usuario()?.institucionId ?? null, p: Promise.resolve() };
    actual.p = this.leer().finally(() => { if (this.enCurso === actual) this.enCurso = null; });
    this.enCurso = actual;
    return actual.p;
  }

  /**
   * Resuelve cuando la institucion de la sesion ya esta cargada (o no hay institucion). Si no hay datos ni lectura en
   * curso, la inicia: al recargar la pagina el guard puede correr antes que el efecto del constructor.
   */
  async listo(): Promise<void> {
    if (!(this.sesion.haySesion() && this.sesion.usuario()?.institucionId) || this.hayDatos) return;
    await (this.enCurso?.p ?? this.cargar());
  }

  private async leer(): Promise<void> {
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
    this.enCurso = null;
    this.hayDatos = false;
    this.nombre.set('');
    this.terminologia.set({});
    this.modulos.set([]);
    this.tema.aplicarMarca();
  }
}
