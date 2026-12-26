import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from '@core/api/api';

export type ModoActivacion = 'Inactivo' | 'SoloHistorico' | 'Completo';
export type Regimen = 'AutoridadPresupuestaria' | 'ServicioCivil' | 'ReglamentoPropio';

export interface ParametrosCarrera {
  modoActivacion: ModoActivacion; regimen: Regimen | null; tipoAprobacionId: number | null; diasAviso: number[];
  fechaCorteLey9635: string; mesesValidezSalarioReferencia: number;
}
export interface ParametrosAlta {
  modoActivacion: string; regimen: string | null; tipoAprobacionId: number | null; diasAviso: number[];
  fechaCorteLey9635: string | null; mesesValidezSalarioReferencia: number | null;
}

export interface ReglaCarrera {
  id: number; regimen: string; tipoAtestado: string; puntosPorUnidad: number | null; horasPorPunto: number | null;
  maxPuntosPorActividad: number | null; topeTotalCapacitacion: number | null; aniosVigencia: number; norma: string;
  vigenteDesde: string; vigenteHasta: string | null;
}
export type ReglaAlta = Omit<ReglaCarrera, 'id'>;

export interface ValorPunto { id: number; monto: number; resolucion: string; vigenteDesde: string; vigenteHasta: string | null }
export interface ValorPuntoAlta { monto: number; resolucion: string; vigenteDesde: string }

export interface LineaTiempo {
  id: number; tipo: string; origen: string; puntos: number; monto: number; rige: string; ultimoDiaPago: string | null;
  estado: string; sinVencimiento: boolean; sinVencimientoEnRevision: boolean; causaCierre: string | null;
}
export interface SaldoHoras { modalidad: string; horasRecibidas: number; horasUsadas: number; horasDisponibles: number; horasPerdidas: number }
export interface MiCarrera {
  personaId: number; puntosVigentes: number; montoReferenciaMensual: number; proximoVencimiento: string | null;
  saldoHoras: SaldoHoras[]; lineaTiempo: LineaTiempo[];
}

export interface FilaVigencia {
  reconocimientoId: number; personaId: number; persona: string; unidadId: number | null; unidad: string | null; tipo: string;
  puntos: number; monto: number; rige: string; ultimoDiaPago: string | null; sinVencimiento: boolean;
}
export interface Vigencia { fecha: string; totalPuntos: number; totalMonto: number; filas: FilaVigencia[] }
export interface GrupoVencimiento { mes: string; unidadId: number | null; unidad: string | null; tipo: string; cantidad: number; puntos: number; monto: number }
export interface Vencimientos { desde: string; hasta: string; totalMonto: number; grupos: GrupoVencimiento[] }

export interface ErrorFila { fila: number; mensaje: string }
export interface FilaMigracion { fila: number; resultado: string; mensaje: string | null; historico: boolean; postLey9635: boolean; generaNovedad: boolean }
export interface ResultadoMigracion {
  validas: number; creados: number; porValidar: number; existentes: number; omitidos: number; historicos: number;
  errores: ErrorFila[]; filas: FilaMigracion[]; alertas: { fila: number; mensaje: string }[];
}
export interface ResultadoSiembra { creados: number; existentes: number; porValidar: number; historicos: number; detalle: string[] }
export interface ResultadoConciliacion {
  diferencias: { cedula: string; puntosGente360: number; puntosPlanilla: number; diferencia: number }[]; errores: ErrorFila[];
}

/** Carrera Profesional (Inc 27): consulta, configuracion, migracion y reportes. Lectura de parametros: autenticado; el resto por permiso. */
@Injectable({ providedIn: 'root' })
export class CarreraService {
  private readonly api = inject(ApiService);

  /** Modo de activacion de la institucion (alimenta el menu). Null = aun no cargado o sin acceso. */
  readonly modo = signal<ModoActivacion | null>(null);
  readonly moduloActivo = computed(() => this.modo() !== null && this.modo() !== 'Inactivo');

  async cargarModo(): Promise<void> {
    try { this.modo.set((await this.parametros()).modoActivacion); } catch { this.modo.set(null); }
  }

  miCarrera(): Promise<MiCarrera> { return this.api.get('/me/carrera'); }

  parametros(): Promise<ParametrosCarrera> { return this.api.get('/carrera/parametros'); }
  async guardarParametros(a: ParametrosAlta): Promise<ParametrosCarrera> {
    const p = await this.api.put<ParametrosCarrera>('/carrera/parametros', a);
    this.modo.set(p.modoActivacion);
    return p;
  }

  reglas(): Promise<ReglaCarrera[]> { return this.api.get('/carrera/reglas'); }
  crearRegla(a: ReglaAlta): Promise<ReglaCarrera> { return this.api.post('/carrera/reglas', a); }
  editarRegla(id: number, a: ReglaAlta): Promise<ReglaCarrera> { return this.api.put(`/carrera/reglas/${id}`, a); }

  valoresPunto(): Promise<ValorPunto[]> { return this.api.get('/carrera/valor-punto'); }
  crearValorPunto(a: ValorPuntoAlta): Promise<ValorPunto> { return this.api.post('/carrera/valor-punto', a); }

  sembrar(): Promise<ResultadoSiembra> { return this.api.post('/carrera/migracion/sembrar', {}); }
  validar(datos: FormData): Promise<ResultadoMigracion> { return this.api.post('/carrera/migracion/validar', datos); }
  aplicar(datos: FormData): Promise<ResultadoMigracion> { return this.api.post('/carrera/migracion/aplicar', datos); }
  conciliar(datos: FormData): Promise<ResultadoConciliacion> { return this.api.post('/carrera/migracion/conciliar', datos); }

  vigencia(fecha: string): Promise<Vigencia> { return this.api.get(`/carrera/reportes/vigencia?fecha=${encodeURIComponent(fecha)}`); }
  vencimientos(desde: string, hasta: string): Promise<Vencimientos> {
    return this.api.get(`/carrera/reportes/vencimientos?desde=${encodeURIComponent(desde)}&hasta=${encodeURIComponent(hasta)}`);
  }
}
