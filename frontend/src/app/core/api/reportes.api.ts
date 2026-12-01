import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface ConteoEtiqueta { etiqueta: string; cantidad: number }
export interface ConteoUnidad { unidadId: number | null; unidad: string; cantidad: number }
export interface DotacionReporte {
  totalActivos: number; totalPasivos: number; totalPreingreso: number;
  porEstado: ConteoEtiqueta[]; porUnidad: ConteoUnidad[]; porCondicion: ConteoEtiqueta[];
}
export interface VacacionesUnidad {
  unidadId: number | null; unidad: string; devengado: number; reservado: number; disponible: number; consumido: number;
}
export interface VacacionesReporte {
  totalDevengado: number; totalReservado: number; totalDisponible: number; totalConsumido: number;
  porUnidad: VacacionesUnidad[];
}
export interface PermisosTipo { tipoId: number; tipo: string; unidadMedida: string; cantidad: number; solicitudes: number }
export interface PermisosReporte { porTipo: PermisosTipo[]; porEstado: ConteoEtiqueta[] }
export interface IncapacidadesGrupo { tipoId: number; tipo: string; emisora: string; cantidad: number; dias: number }
export interface IncapacidadesReporte { porTipo: IncapacidadesGrupo[] }
export interface AtestadosReporte { porEstado: ConteoEtiqueta[]; totalPendientes: number }

const anio = (a?: number) => (a ? `?anio=${a}` : '');

/** Reportes de Gestion Humana (exigen reportes.ver; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class ReportesApi {
  private readonly api = inject(ApiService);

  dotacion(): Promise<DotacionReporte> { return this.api.get('/reportes/dotacion'); }
  vacaciones(): Promise<VacacionesReporte> { return this.api.get('/reportes/vacaciones'); }
  permisos(a?: number): Promise<PermisosReporte> { return this.api.get('/reportes/permisos' + anio(a)); }
  incapacidades(a?: number): Promise<IncapacidadesReporte> { return this.api.get('/reportes/incapacidades' + anio(a)); }
  atestados(): Promise<AtestadosReporte> { return this.api.get('/reportes/atestados'); }

  descargarDotacion(): Promise<void> { return this.api.descargar('/reportes/dotacion.csv', 'reportes-dotacion.csv'); }
  descargarVacaciones(): Promise<void> { return this.api.descargar('/reportes/vacaciones.csv', 'reportes-vacaciones.csv'); }
  descargarPermisos(a?: number): Promise<void> { return this.api.descargar('/reportes/permisos.csv' + anio(a), 'reportes-permisos.csv'); }
  descargarIncapacidades(a?: number): Promise<void> { return this.api.descargar('/reportes/incapacidades.csv' + anio(a), 'reportes-incapacidades.csv'); }
  descargarAtestados(): Promise<void> { return this.api.descargar('/reportes/atestados.csv', 'reportes-atestados.csv'); }
}
