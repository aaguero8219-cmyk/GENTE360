import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EstadoPlaza = 'Activa' | 'Congelada' | 'Eliminada';
export type CondicionPlaza = 'Propiedad' | 'Interino' | 'Confianza' | 'PlazoFijo';
export type TipoMovimientoPlaza =
  'Creacion' | 'Traslado' | 'Reclasificacion' | 'CambioPresupuesto' | 'Congelamiento' | 'Reactivacion' | 'Eliminacion';

export interface PlazaOcupante {
  personaId: number; personaNombre: string; vigenciaDesde: string; vigenciaHasta: string | null;
  /** Sustituto vigente (Manual de Puestos Etapa 2); misma forma que el ocupante. */
  sustituto?: PlazaOcupante | null;
}

export interface PlazaFila {
  id: number; numero: string; clase: string; jornada: string; unidadId: number | null; condicion: CondicionPlaza;
  categoriaSalarial: string | null; montoBase: number | null; partida: string | null; estado: EstadoPlaza;
  ocupante: PlazaOcupante | null;
}
export interface PlazaPagina { items: PlazaFila[]; total: number }

/** Clasificacion de la plaza (Inc 20): ids de catalogo + codigo presupuestario. Todo opcional. */
export interface ClasificacionPlaza {
  claseDePuestoId?: number | null; especialidadId?: number | null; categoriaSalarialId?: number | null;
  programa?: string | null; subprograma?: string | null; actividad?: string | null; subpartida?: string | null;
  fuenteFinanciamiento?: string | null;
}

/** Quita los vacios (null/undefined/cadena en blanco) para que el API los omita; las cadenas se recortan. */
export function clasificacionParaEnviar(c: ClasificacionPlaza): ClasificacionPlaza {
  const r: Record<string, number | string> = {};
  for (const [k, v] of Object.entries(c)) {
    if (v == null) continue;
    if (typeof v === 'string') { const t = v.trim(); if (t) r[k] = t; } else r[k] = v;
  }
  return r as ClasificacionPlaza;
}

export interface Plaza extends ClasificacionPlaza {
  id: number; numero: string; clase: string; jornada: string; unidadId: number | null; condicion: CondicionPlaza;
  categoriaSalarial: string | null; montoBase: number | null; partida: string | null; estado: EstadoPlaza; fechaCreacion: string;
}
export interface MovimientoPlaza {
  id: number; plazaId: number; tipo: TipoMovimientoPlaza; fecha: string; justificacion: string; unidadId: number | null;
  clase: string; jornada: string; condicion: CondicionPlaza; categoriaSalarial: string | null; montoBase: number | null;
  partida: string | null; estado: EstadoPlaza; registradoPor: number | null; fechaCreacion: string;
}
export interface PlazaDetalle { plaza: Plaza; ocupante: PlazaOcupante | null; movimientos: MovimientoPlaza[] }

export interface PlazaDotacionUnidad {
  unidadId: number | null; unidad: string; plazas: number; ocupadas: number; vacantes: number; congeladas: number;
  montoAutorizado: number; montoOcupado: number;
}

/** ocupacion = 'ocupada' | 'vacante'. */
export interface FiltroPlazas {
  numero?: string; clase?: string; unidadId?: number; estado?: EstadoPlaza; ocupacion?: string; pagina?: number; tamano?: number;
}

export interface PlazaAlta extends ClasificacionPlaza {
  numero: string; clase: string; jornada: string; unidadId?: number | null; condicion: CondicionPlaza;
  categoriaSalarial?: string | null; montoBase?: number | null; partida?: string | null; justificacion: string; fecha?: string | null;
}
export interface MovimientoDto { justificacion: string; fecha?: string | null }
export interface TrasladoDto extends MovimientoDto { unidadId: number | null }
export interface ReclasificacionDto extends MovimientoDto, ClasificacionPlaza { clase: string; jornada: string; condicion: CondicionPlaza }
export interface PresupuestoDto extends MovimientoDto, ClasificacionPlaza { categoriaSalarial?: string | null; montoBase?: number | null; partida?: string | null }

/** Plazas presupuestadas de RH. Lectura = plazas.ver; alta y movimientos = plazas.gestionar. */
@Injectable({ providedIn: 'root' })
export class PlazasApi {
  private readonly api = inject(ApiService);

  listar(f: FiltroPlazas = {}): Promise<PlazaPagina> {
    const q = new URLSearchParams();
    if (f.numero) q.set('numero', f.numero);
    if (f.clase) q.set('clase', f.clase);
    if (f.unidadId) q.set('unidadId', String(f.unidadId));
    if (f.estado) q.set('estado', f.estado);
    if (f.ocupacion) q.set('ocupacion', f.ocupacion);
    if (f.pagina) q.set('pagina', String(f.pagina));
    if (f.tamano) q.set('tamano', String(f.tamano));
    const s = q.toString();
    return this.api.get('/plazas' + (s ? `?${s}` : ''));
  }

  /** Plazas activas sin ocupante (candidatas para nombrar), opcionalmente de una unidad y/o clase. */
  async vacantes(unidadId?: number, clase?: string): Promise<PlazaFila[]> {
    const p = await this.listar({ estado: 'Activa', ocupacion: 'vacante', unidadId, clase, tamano: 200 });
    return p.items;
  }

  detalle(id: number): Promise<PlazaDetalle> { return this.api.get(`/plazas/${id}`); }
  dotacion(): Promise<PlazaDotacionUnidad[]> { return this.api.get('/plazas/dotacion'); }
  descargarDotacionCsv(): Promise<void> { return this.api.descargar('/plazas/dotacion.csv', 'plazas-dotacion.csv'); }

  crear(dto: PlazaAlta): Promise<Plaza> { return this.api.post('/plazas', dto); }
  trasladar(id: number, dto: TrasladoDto): Promise<unknown> { return this.api.post(`/plazas/${id}/trasladar`, dto); }
  reclasificar(id: number, dto: ReclasificacionDto): Promise<unknown> { return this.api.post(`/plazas/${id}/reclasificar`, dto); }
  presupuesto(id: number, dto: PresupuestoDto): Promise<unknown> { return this.api.post(`/plazas/${id}/presupuesto`, dto); }
  congelar(id: number, dto: MovimientoDto): Promise<unknown> { return this.api.post(`/plazas/${id}/congelar`, dto); }
  reactivar(id: number, dto: MovimientoDto): Promise<unknown> { return this.api.post(`/plazas/${id}/reactivar`, dto); }
  eliminar(id: number, dto: MovimientoDto): Promise<unknown> { return this.api.post(`/plazas/${id}/eliminar`, dto); }
}
