import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { StepUpService } from '@shared/step-up/step-up.service';

export type ClaseMovimiento = 'Traslado' | 'Ascenso' | 'Reasignacion' | 'CambioJornada' | 'CambioCondicion' | 'Prorroga'
  | 'AumentoEscala' | 'ActualizacionInformacion';
export type EstadoSolicitudAccion = 'Solicitada' | 'EnAprobacion' | 'Aprobada' | 'Rechazada' | 'Cancelada' | 'EnFirma' | 'FirmadaPendienteAplicar'
  | 'PendienteEnviar';
export type EstadoPasoAprobacion = 'Pendiente' | 'Aprobado' | 'Rechazado' | 'Omitido';

export const CLASES_MOVIMIENTO: { valor: ClaseMovimiento; texto: string }[] = [
  { valor: 'Traslado', texto: 'Traslado' },
  { valor: 'Ascenso', texto: 'Ascenso' },
  { valor: 'Reasignacion', texto: 'Reasignaci\u00f3n' },
  { valor: 'CambioJornada', texto: 'Cambio de jornada' },
  { valor: 'CambioCondicion', texto: 'Cambio de condici\u00f3n' },
  { valor: 'Prorroga', texto: 'Pr\u00f3rroga' },
  // Inc 38: se configuran aqui, pero las acciones de estas clases las genera la escala salarial (no se proponen a mano).
  { valor: 'AumentoEscala', texto: 'Aumento por escala' },
  { valor: 'ActualizacionInformacion', texto: 'Actualizaci\u00f3n de informaci\u00f3n' },
];

// ---- Configuracion ----
export interface PasoAprobacion { orden: number; aprobadorPersonaId: number }
export interface AltaTipoAprobacion { nombre: string; activo: boolean }
export interface TipoAprobacion extends AltaTipoAprobacion { id: number; pasos: PasoAprobacion[] }
export interface AltaTipoAccion { nombre: string; codigo: string; clase: ClaseMovimiento; tipoAprobacionId: number; activo: boolean }
export interface TipoAccion extends AltaTipoAccion { id: number }

// ---- Flujo ----
export interface TipoAccionLista { id: number; nombre: string; codigo: string; clase: ClaseMovimiento }
export interface AltaAccion {
  personaId: number; tipoAccionPersonalId: number; puesto: string; clase: string; especialidad?: string; unidadId?: number;
  jornada: string; condicion: string; fechaEfectiva: string; numeroAccionPersonal?: string; justificacion?: string;
  vigenciaHastaDestino?: string; plazaIdDestino?: number;
}
export interface SolicitudAccion {
  id: number; personaId: number; tipoAccionPersonalId: number; puesto: string; clase: string; especialidad: string | null;
  unidadId: number | null; jornada: string; condicion: string; fechaEfectiva: string; numeroAccionPersonal: string | null;
  justificacion: string | null; estado: EstadoSolicitudAccion; nivelActual: number; solicitadoPor: number;
  fechaCreacion: string; fechaResolucion: string | null; motivoRechazo: string | null; nombramientoResultanteId: number | null;
  vigenciaHastaDestino?: string | null;
}
export interface PasoCadena { orden: number; aprobadorPersonaId: number; estado: EstadoPasoAprobacion; fecha: string | null; motivo: string | null }
export interface DocumentoFirma { orden: number; estado: string }
export interface AvancePaquete { estadoPaquete: string; documentos: DocumentoFirma[] }
/** Bloque de firma (RUBRICA); null si la acci\u00f3n no tiene paquete (flujo viejo). */
export interface FirmaAccion { codigo: string | null; estado: string; urlFirma: string | null; avance: AvancePaquete | null }
export interface DetalleAccion { solicitud: SolicitudAccion; cadena: PasoCadena[]; firma?: FirmaAccion | null }
export interface ItemBandejaAccion {
  id: number; personaId: number; personaNombre: string; unidadId: number | null; tipoAccionPersonalId: number;
  tipoAccionNombre: string; nivelActual: number; fechaEfectiva: string; fechaCreacion: string;
}
export interface PaginaBandejaAccion { items: ItemBandejaAccion[]; total: number }

const C = '/acciones-personal/config';
const F = '/acciones-personal';

/** Acciones de personal: configuracion (acciones-personal.configurar) y flujo (proponer, bandeja, seguimiento). La API autoriza. */
@Injectable({ providedIn: 'root' })
export class AccionesPersonalApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  // Configuracion
  tiposAprobacion(): Promise<TipoAprobacion[]> { return this.api.get(`${C}/tipos-aprobacion`); }
  crearTipoAprobacion(a: AltaTipoAprobacion): Promise<TipoAprobacion> { return this.api.post(`${C}/tipos-aprobacion`, a); }
  actualizarTipoAprobacion(id: number, a: AltaTipoAprobacion): Promise<TipoAprobacion> { return this.api.put(`${C}/tipos-aprobacion/${id}`, a); }
  guardarPasos(id: number, pasos: PasoAprobacion[]): Promise<TipoAprobacion> { return this.api.put(`${C}/tipos-aprobacion/${id}/pasos`, pasos); }
  tiposAccion(soloActivos = false): Promise<TipoAccion[]> { return this.api.get(`${C}/tipos-accion` + (soloActivos ? '?soloActivos=true' : '')); }
  crearTipoAccion(a: AltaTipoAccion): Promise<TipoAccion> { return this.api.post(`${C}/tipos-accion`, a); }
  actualizarTipoAccion(id: number, a: AltaTipoAccion): Promise<TipoAccion> { return this.api.put(`${C}/tipos-accion/${id}`, a); }

  // Flujo
  tiposAccionActivos(): Promise<TipoAccionLista[]> { return this.api.get(`${F}/tipos-accion`); }
  proponer(a: AltaAccion): Promise<SolicitudAccion> { return this.api.post(F, a); }
  misBandeja(pagina = 1, tamano = 20): Promise<PaginaBandejaAccion> { return this.api.get(`${F}/bandeja?pagina=${pagina}&tamano=${tamano}`); }
  aprobar(id: number): Promise<DetalleAccion> { return this.stepUp.post(`${F}/${id}/aprobar`, {}); }
  rechazar(id: number, motivo: string): Promise<DetalleAccion> { return this.api.post(`${F}/${id}/rechazar`, { motivo }); }
  listar(estado?: EstadoSolicitudAccion): Promise<SolicitudAccion[]> { return this.api.get(F + (estado ? `?estado=${estado}` : '')); }
  detalle(id: number): Promise<DetalleAccion> { return this.api.get(`${F}/${id}`); }
  aplicar(id: number): Promise<DetalleAccion> { return this.api.post(`${F}/${id}/aplicar`, {}); }
  cancelar(id: number): Promise<void> { return this.api.post(`${F}/${id}/cancelar`, {}); }
}
