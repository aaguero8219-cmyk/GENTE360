import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface PeriodoVac {
  anioOrdinal: number; fechaInicio: string; fechaFin: string | null; cerrado: boolean;
  devengado: number; consumido: number; reintegrado: number; disponible: number;
}
export type SituacionAnio = 'EnCurso' | 'SinReconocer' | 'PorAprobar' | 'Reconocida';
export interface AnioServicio {
  numero: number; desde: string; hasta: string | null; situacion: SituacionAnio;
  reconocimientoId: number | null; resolucion: string | null; rige: string | null;
}
export interface RegistroAnualidad {
  id: number; origen: 'Institucion' | 'OtraInstitucion'; entidad: string | null; primerAnio: number | null; ultimoAnio: number | null;
  desde: string | null; hasta: string | null; cantidad: number; rige: string; resolucion: string; documentoId: number | null;
  observacion: string | null; estado: 'Registrado' | 'Aprobado' | 'Rechazado' | 'Anulado'; traslapaServicio: boolean; puedeResolver: boolean;
  fechaCreacion: string; fechaResolucion: string | null; motivoResolucion: string | null;
}
export interface Periodos {
  corte: string;
  vacaciones: { tienePrograma: boolean; totalDisponible: number; vigentes: PeriodoVac[]; agotados: PeriodoVac[] };
  institucion: { nombre: string; fechaIngreso: string; cumplidas: number; reconocidas: number; anios: AnioServicio[] };
  reconocidasOtras: number;
  registros: RegistroAnualidad[];
}
export type SituacionPago = 'ModuloInactivo' | 'SinPlus' | 'VariosPluses' | 'SinAnualidades' | 'AlDia' | 'PorRevisar' | 'PropuestaDistinta' | 'SalarioGlobal' | 'PorEnviar' | 'PorCerrar';
/** Como estan en planilla las anualidades aprobadas de la persona. */
export interface PagoAnualidades { situacion: SituacionPago; aprobadas: number; enPlanilla: number | null; desde: string | null }
export interface AnualidadAlta {
  origen: 'Institucion' | 'OtraInstitucion'; entidad?: string; primerAnio?: number; desde?: string; hasta?: string;
  cantidad: number; rige: string; resolucion: string; documentoId?: number; observacion?: string;
}

export interface Movimiento {
  tipo: string; tipoTexto: string; fecha: string; descripcion: string; detalle: string | null; desde: string | null; hasta: string | null;
  cantidad: number | null; unidad: string | null; estado: string; referencia: string | null;
}
export interface HistorialMovimientos { conteos: { tipo: string; texto: string; cantidad: number }[]; movimientos: Movimiento[] }
export interface FiltroMovimientos { tipo: string; desde: string; hasta: string }

/** Periodos, anualidades e historial de movimientos. Con persona null consulta lo propio (/me). */
@Injectable({ providedIn: 'root' })
export class PeriodosApi {
  private readonly api = inject(ApiService);

  private base(persona: number | null): string { return persona === null ? '/me' : `/personas/${persona}`; }

  periodos(persona: number | null): Promise<Periodos> { return this.api.get(this.base(persona) + '/periodos'); }
  registrar(persona: number, a: AnualidadAlta): Promise<{ id: number }> { return this.api.post(`/personas/${persona}/anualidades`, a); }
  pago(persona: number): Promise<PagoAnualidades> { return this.api.get(`/personas/${persona}/anualidades/pago`); }
  enviarPago(persona: number): Promise<PagoAnualidades> { return this.api.post(`/personas/${persona}/anualidades/pago`, {}); }
  resolver(persona: number, id: number, accion: 'aprobar' | 'rechazar' | 'anular', motivo?: string): Promise<unknown> {
    return this.api.post(`/personas/${persona}/anualidades/${id}/${accion}`, { motivo });
  }

  movimientos(persona: number | null, f: FiltroMovimientos): Promise<HistorialMovimientos> {
    return this.api.get(this.base(persona) + '/movimientos' + consulta(f));
  }
  exportar(persona: number | null, formato: 'xlsx' | 'pdf', f: FiltroMovimientos): Promise<void> {
    return this.api.descargar(`${this.base(persona)}/movimientos.${formato}${consulta(f)}`, `movimientos${f.tipo ? '-' + f.tipo.toLowerCase() : ''}.${formato}`);
  }
}

function consulta(f: FiltroMovimientos): string {
  const q = Object.entries(f).filter(([, v]) => v).map(([k, v]) => `${k}=${encodeURIComponent(v)}`).join('&');
  return q ? '?' + q : '';
}

/** Fecha ISO como dd/mm/aaaa; guion largo si no hay. */
export const fechaCorta = (iso?: string | null): string => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '\u2014');
