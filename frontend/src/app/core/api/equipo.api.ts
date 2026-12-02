import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface ConteoEtiqueta { etiqueta: string; cantidad: number }
export interface ConteoUnidad { unidadId: number | null; unidad: string; cantidad: number }
export interface DotacionEquipo {
  totalActivos: number; totalPasivos: number; totalPreingreso: number;
  porEstado: ConteoEtiqueta[]; porUnidad: ConteoUnidad[]; porCondicion: ConteoEtiqueta[];
}
export interface VacacionesUnidadEquipo {
  unidadId: number | null; unidad: string; devengado: number; reservado: number; disponible: number; consumido: number;
}
export interface VacacionesEquipo {
  totalDevengado: number; totalReservado: number; totalDisponible: number; totalConsumido: number;
  porUnidad: VacacionesUnidadEquipo[];
}
export interface PlazaDotacionEquipo {
  unidadId: number | null; unidad: string; plazas: number; ocupadas: number; vacantes: number; congeladas: number;
  montoAutorizado: number; montoOcupado: number;
}

export interface EquipoResumen { dotacion: DotacionEquipo; vacaciones: VacacionesEquipo }

export interface EquipoPersona {
  id: number; tipoIdentificacion: string; numeroIdentificacion: string; nombre: string; primerApellido: string;
  segundoApellido: string | null; correo: string | null; unidadId: number | null; estado: string; fechaIngreso: string;
}
export interface EquipoPagina { items: EquipoPersona[]; total: number; pagina: number; tamano: number }
export interface FiltroRoster { texto?: string; estado?: string; unidadId?: number; pagina?: number; tamano?: number }

export interface NombramientoPorVencer { personaId: number; personaNombre: string; puesto: string; unidadId: number | null; vigenciaHasta: string }
export interface IncapacidadPorTerminar { personaId: number; personaNombre: string; unidadId: number | null; fechaFin: string; tipoNombre: string }
export interface VencimientosEquipo { nombramientos: NombramientoPorVencer[]; incapacidades: IncapacidadPorTerminar[] }

/** Tipo = 'vacaciones' | 'permiso' | 'accion'. */
export interface PendienteConsolidado {
  tipo: string; id: number; personaId: number; personaNombre: string; unidadId: number | null; resumen: string; fechaCreacion: string;
}
export interface PendientesPagina { items: PendienteConsolidado[]; total: number; pagina: number; tamano: number }

/** Vista de jefatura "Mi equipo" (solo lectura; exige personas.ver y poblacion propia: 403 si no hay equipo). */
@Injectable({ providedIn: 'root' })
export class EquipoApi {
  private readonly api = inject(ApiService);

  resumen(): Promise<EquipoResumen> { return this.api.get('/equipo/resumen'); }

  roster(f: FiltroRoster = {}): Promise<EquipoPagina> {
    const q = new URLSearchParams();
    if (f.texto) q.set('texto', f.texto);
    if (f.estado) q.set('estado', f.estado);
    if (f.unidadId) q.set('unidadId', String(f.unidadId));
    if (f.pagina) q.set('pagina', String(f.pagina));
    if (f.tamano) q.set('tamano', String(f.tamano));
    const s = q.toString();
    return this.api.get('/equipo/roster' + (s ? `?${s}` : ''));
  }

  vencimientos(dias?: number): Promise<VencimientosEquipo> {
    return this.api.get('/equipo/vencimientos' + (dias ? `?dias=${dias}` : ''));
  }

  /** Dotacion de plazas de la poblacion de la jefatura (solo lectura; 403 si no hay poblacion). */
  plazas(): Promise<PlazaDotacionEquipo[]> { return this.api.get('/equipo/plazas'); }

  pendientes(pagina = 1, tamano = 20): Promise<PendientesPagina> {
    return this.api.get(`/equipo/pendientes?pagina=${pagina}&tamano=${tamano}`);
  }
}
