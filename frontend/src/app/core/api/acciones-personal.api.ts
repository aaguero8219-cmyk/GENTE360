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

/** Clases generadas por la escala salarial (Inc 38): llevan bloque de salario y se aprueban en lote. */
export const CLASES_SALARIALES: ClaseMovimiento[] = ['AumentoEscala', 'ActualizacionInformacion'];

export function textoClaseMovimiento(c: string | null | undefined): string {
  if (!c) return '\u2014';
  return CLASES_MOVIMIENTO.find((x) => x.valor === c)?.texto ?? c;
}

const ESTADOS_ACCION: Record<EstadoSolicitudAccion, string> = {
  Solicitada: 'Solicitada',
  EnAprobacion: 'En aprobaci\u00f3n',
  Aprobada: 'Aprobada',
  Rechazada: 'Rechazada',
  Cancelada: 'Cancelada',
  EnFirma: 'En firma',
  FirmadaPendienteAplicar: 'Firmada, pendiente de aplicar',
  PendienteEnviar: 'Pendiente de enviar',
};
/** Texto del estado de una accion de personal (nunca el valor del enum en pantalla). */
export function textoEstadoAccion(e: string): string { return (ESTADOS_ACCION as Record<string, string>)[e] ?? e; }

const RESULTADOS_SALARIO: Record<string, string> = {
  Aumento: 'Aumento',
  AumentoConTraslado: 'Aumento con traslado a salario global',
  SinCambio: 'Sin cambio',
  Congelado: 'Congelado (compuesto mayor que el global)',
};
/** Texto del resultado de la escala para una persona (Inc 38). */
export function textoResultadoSalario(r: string): string { return RESULTADOS_SALARIO[r] ?? r; }

/** Textos por codigo del envio a firmar (respaldo si la API no trae mensaje). */
const NO_ENVIADA: Record<string, string> = {
  no_encontrada: 'La acci\u00f3n de personal no existe o ya no est\u00e1 disponible.',
  estado_invalido: 'La acci\u00f3n de personal ya no est\u00e1 pendiente de enviar.',
  sin_pasos: 'El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos.',
  remitente_en_cadena: 'Quien env\u00eda la acci\u00f3n est\u00e1 en la cadena de aprobaci\u00f3n: use otro remitente o registre una delegaci\u00f3n.',
  destinatario_en_cadena: 'La persona destinataria est\u00e1 en la cadena de aprobaci\u00f3n: use otro remitente o registre una delegaci\u00f3n.',
  sin_salario_reconocido: 'La acci\u00f3n no tiene un salario reconocido vigente; vuelva a generar las acciones de la escala.',
  sin_cedula: 'Hay aprobadores de la cadena sin c\u00e9dula registrada; no se puede enviar a firma.',
  rubrica_error: 'R\u00daBRICA no pudo crear el paquete de firma; la acci\u00f3n sigue pendiente de enviar.',
  error_interno: 'No se pudo registrar el env\u00edo a firma; la acci\u00f3n sigue pendiente de enviar.',
};
/** Mensaje de una accion no enviada: el de la API, el del codigo o uno generico (nunca el codigo crudo). */
export function textoNoEnviada(codigo: string, mensaje: string | null | undefined): string {
  return mensaje?.trim() || NO_ENVIADA[codigo] || 'No se pudo enviar esta acci\u00f3n a firmar.';
}

const NO_APROBADA: Record<string, string> = {
  no_encontrada: 'La acci\u00f3n de personal no existe o ya no est\u00e1 disponible.',
  clase_no_admitida: 'Esta acci\u00f3n no se aprueba en lote: apru\u00e9bela individualmente.',
  no_es_aprobador: 'Usted no es aprobador del nivel actual de esta acci\u00f3n.',
  estado_invalido: 'La acci\u00f3n ya no est\u00e1 en aprobaci\u00f3n (puede estar en firma o resuelta).',
  misma_persona: 'Separaci\u00f3n de deberes: no aprueba una acci\u00f3n que usted envi\u00f3 ni una de la que es destinataria.',
  cancelada_por_categoria: 'La acci\u00f3n se cancel\u00f3 porque la persona cambi\u00f3 de categor\u00eda; no se aprob\u00f3. Planilla debe generarla de nuevo.',
  error: 'Ocurri\u00f3 un error al aprobarla; revise su estado en el seguimiento.',
};
/** Mensaje de una accion no aprobada en el lote (nunca el codigo crudo). */
export function textoNoAprobada(codigo: string): string { return NO_APROBADA[codigo] ?? 'No se pudo aprobar esta acci\u00f3n.'; }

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
  /** Inc 38: clase del tipo de accion (indice y detalle) y numero de la escala que la genero. */
  claseMovimiento?: ClaseMovimiento | null; escalaNumero?: number | null;
}
export interface PasoCadena { orden: number; aprobadorPersonaId: number; estado: EstadoPasoAprobacion; fecha: string | null; motivo: string | null }
export interface DocumentoFirma { orden: number; estado: string }
export interface AvancePaquete { estadoPaquete: string; documentos: DocumentoFirma[] }
/** Bloque de firma (RUBRICA); null si la acci\u00f3n no tiene paquete (flujo viejo). */
export interface FirmaAccion { codigo: string | null; estado: string; urlFirma: string | null; avance: AvancePaquete | null }
/** Bloque de salario (Inc 38): montos como texto "0.00"; null si quien consulta no tiene acceso. */
export interface SalarioAccion {
  escalaNumero: number; resultado: string; esquemaAnterior: string; esquemaNuevo: string; montoAnterior: string; montoNuevo: string;
  rigeDesde: string; aplicadoEn: string | null;
  /** Con aplicadoEn: el aumento se revirtio (cambio de categoria en o antes de rige). Opcionales por compatibilidad. */
  anuladoEn?: string | null; motivoAnulacion?: string | null;
}
export interface DetalleAccion { solicitud: SolicitudAccion; cadena: PasoCadena[]; firma?: FirmaAccion | null; salario?: SalarioAccion | null }
export interface ItemBandejaAccion {
  id: number; personaId: number; personaNombre: string; unidadId: number | null; tipoAccionPersonalId: number;
  tipoAccionNombre: string; nivelActual: number; fechaEfectiva: string; fechaCreacion: string; clase: ClaseMovimiento;
}
export interface PaginaBandejaAccion { items: ItemBandejaAccion[]; total: number }
export interface ResultadoEnvio { enviadas: { id: number; estado: string }[]; noEnviadas: { id: number; codigo: string; mensaje: string }[] }
export interface ResultadoLote { resultados: { id: number; codigo: string; estado: string | null }[] }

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
  /** motivo: obligatorio al cancelar una accion salarial firmada pendiente de aplicar (Inc 38). */
  cancelar(id: number, motivo?: string): Promise<void> { return this.api.post(`${F}/${id}/cancelar`, motivo ? { motivo } : {}); }
  /** Inc 38: envia a firmar las acciones de escala pendientes de enviar (planilla.calcular). */
  enviar(ids: number[]): Promise<ResultadoEnvio> { return this.api.post(`${F}/enviar`, { ids }); }
  /** Inc 38: aprueba en lote acciones salariales con una sola confirmacion de clave. */
  aprobarLote(ids: number[]): Promise<ResultadoLote> { return this.stepUp.post(`${F}/aprobar-lote`, { ids }); }
}
