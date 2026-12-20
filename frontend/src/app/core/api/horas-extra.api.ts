import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export type EstadoSolicitudHE = 'EnAprobacion' | 'Aprobada' | 'Rechazada' | 'Cancelada';
export type EstadoPasoHE = 'Pendiente' | 'Aprobado' | 'Rechazado' | 'Omitido';
export type TipoHoraExtra = 'Ordinaria' | 'FeriadoDescanso';

// ---- Flujo ----
export interface LineaAltaHE { fecha: string; horas: number }
export interface AltaSolicitudHE { personaId: number; justificacion: string; lineas: LineaAltaHE[] }
export interface SolicitudHE {
  id: number; personaId: number; unidadId: number | null; proponentePersonaId: number; justificacion: string;
  estado: EstadoSolicitudHE; nivelActual: number; totalHoras: number; costoEstimadoTotal: number;
  salarioBaseSnapshot: number; divisorSnapshot: number; fechaCreacion: string;
}
export interface LineaHE { id: number; fecha: string; horas: number; tipo: TipoHoraExtra; factorAplicado: number; costoEstimado: number; excedeTope: boolean }
export interface PasoHE { id: number; orden: number; aprobadorPersonaId: number; estado: EstadoPasoHE; resueltoPor: number | null; fecha: string | null; motivo: string | null }
export interface DetalleHE { solicitud: SolicitudHE; lineas: LineaHE[]; cadena: PasoHE[] }
export interface LineaEstimadaHE { fecha: string; horas: number; tipo: TipoHoraExtra; factorAplicado: number; costoEstimado: number; excedeTope: boolean }
/** Vista previa sin persistir: sinSalarioBase = true cuando no hay salario base vigente (sin costos). */
export interface EstimacionHE { sinSalarioBase: boolean; lineas: LineaEstimadaHE[]; totalHoras: number; costoEstimadoTotal: number }
export interface ItemBandejaHE {
  id: number; personaId: number; personaNombre: string; unidadId: number | null; totalHoras: number;
  costoEstimadoTotal: number; nivelActual: number; fechaCreacion: string;
}
export interface PaginaBandejaHE { items: ItemBandejaHE[]; total: number }

// ---- Reporte ----
export interface ResumenPersonaHE { personaId: number; personaNombre: string; unidadId: number | null; horas: number; costo: number }
export interface ResumenUnidadHE { unidadId: number | null; unidadNombre: string | null; horas: number; costo: number }
export interface ResumenHE { porPersona: ResumenPersonaHE[]; porUnidad: ResumenUnidadHE[] }

// ---- Configuracion ----
export interface ParametrosHE { divisorHoras: number; factorOrdinaria: number; factorFeriadoDescanso: number; topeHorasDia: number; tipoAprobacionId: number | null }
export interface PasoCadenaHE { orden: number; aprobadorPersonaId: number }
export interface AltaCadenaHE { nombre: string; codigo: string; activo: boolean }
export interface CadenaHE extends AltaCadenaHE { id: number; pasos: PasoCadenaHE[] }

const H = '/horas-extra';
const C = '/horas-extra/config';

/** Horas extra: flujo (solicitar, bandeja, seguimiento), reporte (horas-extra.ver) y configuracion (horas-extra.configurar). La API autoriza. */
@Injectable({ providedIn: 'root' })
export class HorasExtraApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  // Flujo
  solicitar(a: AltaSolicitudHE): Promise<DetalleHE> { return this.api.post(H, a); }
  estimar(personaId: number, lineas: LineaAltaHE[]): Promise<EstimacionHE> { return this.api.post(`${H}/estimar`, { personaId, lineas }); }
  listar(estado?: EstadoSolicitudHE): Promise<SolicitudHE[]> { return this.api.get(H + (estado ? `?estado=${estado}` : '')); }
  detalle(id: number): Promise<DetalleHE> { return this.api.get(`${H}/${id}`); }
  bandeja(pagina = 1, tamano = 20): Promise<PaginaBandejaHE> { return this.api.get(`${H}/bandeja?pagina=${pagina}&tamano=${tamano}`); }
  aprobar(id: number): Promise<DetalleHE> { return this.stepUp.post(`${H}/${id}/aprobar`, {}); }
  rechazar(id: number, motivo: string): Promise<DetalleHE> { return this.api.post(`${H}/${id}/rechazar`, { motivo }); }
  cancelar(id: number): Promise<void> { return this.api.post(`${H}/${id}/cancelar`, {}); }

  // Reporte
  resumen(desde: string, hasta: string): Promise<ResumenHE> { return this.api.get(`${H}/reportes/resumen?desde=${desde}&hasta=${hasta}`); }

  // Configuracion
  parametros(): Promise<ParametrosHE> { return this.api.get(`${C}/parametros`); }
  guardarParametros(p: ParametrosHE): Promise<ParametrosHE> { return this.api.put(`${C}/parametros`, p); }
  cadenas(): Promise<CadenaHE[]> { return this.api.get(`${C}/cadenas`); }
  crearCadena(a: AltaCadenaHE): Promise<CadenaHE> { return this.api.post(`${C}/cadenas`, a); }
  actualizarCadena(id: number, a: AltaCadenaHE): Promise<CadenaHE> { return this.api.put(`${C}/cadenas/${id}`, a); }
  guardarPasos(id: number, pasos: PasoCadenaHE[]): Promise<CadenaHE> { return this.api.put(`${C}/cadenas/${id}/pasos`, pasos); }
}
