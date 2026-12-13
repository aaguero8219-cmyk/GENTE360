import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export interface Tramo { desdeMeses: number; diasHabilesPorAnio: number }
export interface Programa { id: number; nombre: string; activo: boolean; tramos: Tramo[] }
export interface AltaPrograma { nombre: string; activo: boolean; tramos: Tramo[] }
export interface Feriado { id: number; fecha: string; nombre: string; activo: boolean }
export interface AltaFeriado { fecha: string; nombre: string; activo: boolean }
export interface Aprobador { id: number; unidadId: number; personaId: number; personaNombre: string }
export interface ProgramaDePersona { programaId: number | null }

const B = '/vacaciones/config';

/** Configuracion de vacaciones (escritura con vacaciones.configurar; la API vuelve a validar). */
@Injectable({ providedIn: 'root' })
export class VacacionesConfigApi {
  private readonly api = inject(ApiService);

  programas(): Promise<Programa[]> { return this.api.get(`${B}/programas`); }
  programa(id: number): Promise<Programa> { return this.api.get(`${B}/programas/${id}`); }
  crearPrograma(a: AltaPrograma): Promise<Programa> { return this.api.post(`${B}/programas`, a); }
  actualizarPrograma(id: number, a: AltaPrograma): Promise<Programa> { return this.api.put(`${B}/programas/${id}`, a); }
  desactivarPrograma(id: number): Promise<void> { return this.api.delete(`${B}/programas/${id}`); }

  feriados(anio?: number): Promise<Feriado[]> {
    return this.api.get(`${B}/feriados` + (anio != null ? `?anio=${anio}` : ''));
  }
  crearFeriado(a: AltaFeriado): Promise<Feriado> { return this.api.post(`${B}/feriados`, a); }
  actualizarFeriado(id: number, a: AltaFeriado): Promise<Feriado> { return this.api.put(`${B}/feriados/${id}`, a); }
  desactivarFeriado(id: number): Promise<void> { return this.api.delete(`${B}/feriados/${id}`); }

  aprobadores(unidadId: number): Promise<Aprobador[]> { return this.api.get(`${B}/unidades/${unidadId}/aprobadores`); }
  agregarAprobador(unidadId: number, personaId: number): Promise<Aprobador> {
    return this.api.post(`${B}/unidades/${unidadId}/aprobadores`, { personaId });
  }
  eliminarAprobador(id: number): Promise<void> { return this.api.delete(`${B}/aprobadores/${id}`); }

  programaDePersona(personaId: number): Promise<ProgramaDePersona> { return this.api.get(`${B}/personas/${personaId}/programa`); }
  asignarPrograma(personaId: number, programaId: number | null): Promise<ProgramaDePersona> {
    return this.api.put(`${B}/personas/${personaId}/programa`, { programaId });
  }
}

export interface SolicitudVacaciones {
  id: number; personaId: number; fechaDesde: string; fechaHasta: string; diasHabiles: number;
  estado: string; observacion?: string | null;
}
export interface SaldoPeriodo {
  anioOrdinal: number; fechaInicio: string; fechaFin: string | null; cerrado: boolean;
  devengado: number; consumido: number; reintegrado: number; disponible: number;
}
export interface SaldoVacaciones {
  periodos: SaldoPeriodo[]; totalDisponible: number; reservado: number; tienePrograma: boolean; solicitudes: SolicitudVacaciones[];
}
/** Un dia de la boleta: fraccion 1 (completo) o 0.5 (medio dia). */
export interface DiaAlta { fecha: string; fraccion: number }
/** Boleta de uno o varios tramos: dias habiles marcados. */
export interface AltaSolicitud { dias: DiaAlta[] }

/** Dias lun-vie (completos) de un rango [desde, hasta] (yyyy-MM-dd). Transitorio hasta el selector de calendario; no conoce feriados (la API los rechaza). */
export function diasDeRango(desde: string, hasta: string): DiaAlta[] {
  const dias: DiaAlta[] = [];
  const f = new Date(desde + 'T00:00:00Z');
  const fin = new Date(hasta + 'T00:00:00Z');
  for (; f <= fin; f.setUTCDate(f.getUTCDate() + 1)) {
    const d = f.getUTCDay();
    if (d !== 0 && d !== 6) dias.push({ fecha: f.toISOString().slice(0, 10), fraccion: 1 });
  }
  return dias;
}
/** Boleta hija de reintegro: dias (de la madre) que se trabajaron; fraccion 1 o 0.5. Mueve saldo solo al aprobarse. */
export interface AltaReintegro { dias: DiaAlta[] }
export interface ItemBandejaVacaciones {
  id: number; personaNombre: string; unidadId?: number | null; fechaDesde: string; fechaHasta: string;
  diasHabiles: number; fechaCreacion: string;
}
export interface PaginaBandejaVacaciones { items: ItemBandejaVacaciones[]; total: number }

/** Saldo y solicitudes de vacaciones por persona (la API valida permisos y alcance). */
@Injectable({ providedIn: 'root' })
export class VacacionesApi {
  private readonly api = inject(ApiService);

  saldoPersona(id: number, fecha?: string): Promise<SaldoVacaciones> {
    return this.api.get(`/personas/${id}/vacaciones/saldo` + (fecha ? `?fecha=${fecha}` : ''));
  }
  crearSolicitudPersona(id: number, a: AltaSolicitud): Promise<SolicitudVacaciones> {
    return this.api.post(`/personas/${id}/vacaciones`, a);
  }
  crearReintegroPersona(personaId: number, madreId: number, a: AltaReintegro): Promise<SolicitudVacaciones> {
    return this.api.post(`/personas/${personaId}/vacaciones/${madreId}/reintegro`, a);
  }
  crearReintegroMio(madreId: number, a: AltaReintegro): Promise<SolicitudVacaciones> {
    return this.api.post(`/me/vacaciones/${madreId}/reintegro`, a);
  }
  aprobar(solicitudId: number): Promise<SolicitudVacaciones> { return this.api.post(`/vacaciones/${solicitudId}/aprobar`, {}); }
  rechazar(solicitudId: number, motivo: string): Promise<SolicitudVacaciones> { return this.api.post(`/vacaciones/${solicitudId}/rechazar`, { motivo }); }
  cancelar(solicitudId: number): Promise<SolicitudVacaciones> { return this.api.post(`/vacaciones/${solicitudId}/cancelar`, {}); }

  // Autoservicio (persona ligada al usuario; sin ella la API responde 409).
  miSaldo(): Promise<SaldoVacaciones> { return this.api.get('/me/vacaciones/saldo'); }
  misSolicitudes(): Promise<SolicitudVacaciones[]> { return this.api.get('/me/vacaciones'); }
  crearMia(a: AltaSolicitud): Promise<SolicitudVacaciones> { return this.api.post('/me/vacaciones', a); }
  cancelarMia(id: number): Promise<SolicitudVacaciones> { return this.api.post(`/me/vacaciones/${id}/cancelar`, {}); }
  bandeja(pagina: number, tamano: number): Promise<PaginaBandejaVacaciones> {
    return this.api.get(`/vacaciones/bandeja?pagina=${pagina}&tamano=${tamano}`);
  }
}
