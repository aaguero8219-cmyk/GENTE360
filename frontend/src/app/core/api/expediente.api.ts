import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '@env/environment';
import { ApiService } from './api';

export interface Antiguedad {
  anios: number; meses: number; semanas: number; dias: number; diasTotales: number; diasNoComputables: number;
}

export interface NombramientoResumen {
  id: number; puesto: string; clase: string; especialidad?: string | null; unidadId?: number | null;
  jornada: string; condicion: string; vigenciaDesde: string; vigenciaHasta?: string | null;
}

export interface ResumenPersona {
  id: number; tipoIdentificacion: string; numeroIdentificacion: string; nombre: string; primerApellido: string;
  segundoApellido?: string | null; correo?: string | null; telefono?: string | null; unidadId?: number | null;
  estado: string; fechaIngreso: string; fechaBaseAntiguedad: string;
  estadoCivil?: string | null; nacionalidad?: string | null; sexo?: string | null; fotoUrl?: string | null;
}

export interface ConteoAtestados {
  grados: number; certificaciones: number; capacitaciones: number; experiencias: number; idiomas: number;
  total: number; porEstado: Record<string, number>;
}

export interface ExpedienteResumen {
  persona: ResumenPersona;
  fecha: string;
  nombramientoVigente?: NombramientoResumen | null;
  antiguedad: Antiguedad;
  atestados: ConteoAtestados;
  documentos: number;
}

export interface EventoLineaTiempo { fecha: string; tipo: string; descripcion: string }

export interface Nombramiento {
  id: number; personaId: number; puesto: string; clase: string; especialidad?: string | null; unidadId?: number | null;
  jornada: string; condicion: string; numeroAccionPersonal?: string | null; vigenciaDesde: string; vigenciaHasta?: string | null;
}

export interface AtestadoBase {
  id: number; personaId: number; tipo: string; estadoVerificacion: string;
  creadoPor?: number | null; enRevisionPor?: number | null; verificadoPor?: number | null;
  fechaVerificacion?: string | null; observacion?: string | null;
}

/** Vencimiento (hoy) de una fila con fecha de vencimiento; sin fecha no vence nunca. */
export function estaVencido(fechaVencimiento?: string | null, hoy: Date = new Date()): boolean {
  if (!fechaVencimiento) return false;
  return fechaVencimiento.slice(0, 10) < hoy.toISOString().slice(0, 10);
}

export interface Atestados {
  grados: (AtestadoBase & { carrera: string; titulo: string; fechaObtencion: string; fechaReconocimiento?: string | null })[];
  certificaciones: (AtestadoBase & { nombre: string; entidadEmisora: string; fechaEmision?: string | null; fechaVencimiento?: string | null })[];
  capacitaciones: (AtestadoBase & { nombre: string; entidadOrganizadora?: string | null; modalidad: string; horas: number; fechaInicio: string; fechaReconocimiento?: string | null; fechaVencimiento?: string | null })[];
  experiencias: (AtestadoBase & { empleador: string; puesto: string; tipoExperiencia: string; fechaInicio: string; fechaFin?: string | null })[];
  idiomas: (AtestadoBase & { nombre: string; nivel: string })[];
}

export interface DocumentoMeta {
  id: number; personaId: number; tipoDocumentalId?: number | null; nombre: string; huellaSha256?: string | null;
  tamanoBytes?: number | null; confidencialidad?: string | null; creadoPor?: string | null; fecha?: string | null;
  entidadTipo?: string | null; entidadId?: number | null;
}

export interface AntiguedadDetalle extends Antiguedad { personaId: number; fechaBase: string; fechaCorte: string }

export interface Dependiente {
  nombre: string; tipoIdentificacion: string; numeroIdentificacion: string; parentesco: string;
  fechaNacimiento?: string | null; esCargaFamiliar: boolean; tieneDiscapacidad: boolean;
}

/** Condicion de discapacidad (Ley 7600): dato CONFIDENCIAL. */
export interface CondicionDiscapacidad {
  tieneDiscapacidad: boolean; tipo?: string | null; descripcion?: string | null; ajustesRazonables?: string | null;
  documentoDictamenId?: number | null; confidencialidad: string; fechaActualizacion: string;
}

export interface CondicionDiscapacidadAlta { tieneDiscapacidad: boolean; tipo?: string; descripcion?: string; ajustesRazonables?: string }

/** Documento de ingreso (requisito de contratacion) registrado; el archivo es opcional. */
export interface DocumentoIngresoMeta {
  id: number; tipo: string; fechaEmision: string; fechaVencimiento: string | null; vencido: boolean; documentoId: number | null;
  observacion: string | null; estado: string; fechaRegistro: string; motivoAnulacion: string | null; fechaAnulacion: string | null;
}

/** Estado de un requisito del checklist: pendiente | vigente | vencido. */
export interface ChecklistItem { tipo: string; estado: string }

/** Acceso de solo lectura al expediente 360 de una persona. */
@Injectable({ providedIn: 'root' })
export class ExpedienteApi {
  private readonly api = inject(ApiService);
  private readonly http = inject(HttpClient);

  resumen(id: number): Promise<ExpedienteResumen> { return this.api.get(`/personas/${id}/expediente`); }
  lineaTiempo(id: number): Promise<EventoLineaTiempo[]> { return this.api.get(`/personas/${id}/linea-tiempo`); }
  nombramientos(id: number): Promise<Nombramiento[]> { return this.api.get(`/personas/${id}/nombramientos`); }
  atestados(id: number): Promise<Atestados> { return this.api.get(`/personas/${id}/atestados`); }
  /** Descarga la hoja de servicios (histórico del expediente) en Excel. */
  descargarHistoricoXls(id: number): Promise<void> { return this.api.descargar(`/personas/${id}/expediente/historico.xlsx`, `expediente-historico-${id}.xlsx`); }
  /** Descarga la hoja de servicios (histórico del expediente) en PDF. */
  descargarHistoricoPdf(id: number): Promise<void> { return this.api.descargar(`/personas/${id}/expediente/historico.pdf`, `expediente-historico-${id}.pdf`); }
  documentos(id: number): Promise<DocumentoMeta[]> { return this.api.get(`/personas/${id}/documentos`); }
  /** Respaldos amarrados a una fila de atestado (entidadTipo en plural, p. ej. 'capacitaciones'). */
  documentosDeEntidad(id: number, entidadTipo: string, entidadId: number): Promise<DocumentoMeta[]> {
    return this.api.get(`/personas/${id}/documentos?entidadTipo=${encodeURIComponent(entidadTipo)}&entidadId=${entidadId}`);
  }
  dependientes(id: number): Promise<Dependiente[]> { return this.api.get(`/personas/${id}/dependientes`); }
  /** Null si no hay condicion registrada (404). Requiere discapacidad.ver. */
  async discapacidad(id: number): Promise<CondicionDiscapacidad | null> {
    try { return await this.api.get<CondicionDiscapacidad>(`/personas/${id}/discapacidad`); }
    catch (e) { if ((e as { status?: number }).status === 404) return null; throw e; }
  }
  /** Foto como blob: el token lo pone el authInterceptor (no sirve un <img src> directo). */
  foto(ruta: string): Promise<Blob> { return firstValueFrom(this.http.get(environment.apiBase + ruta, { responseType: 'blob' })); }
  documentosIngreso(id: number): Promise<{ checklist: ChecklistItem[]; items: DocumentoIngresoMeta[] }> {
    return this.api.get(`/personas/${id}/documentos-ingreso`);
  }
  antiguedad(id: number, fecha?: string): Promise<AntiguedadDetalle> {
    return this.api.get(`/personas/${id}/antiguedad` + (fecha ? `?fecha=${encodeURIComponent(fecha)}` : ''));
  }
}

export type TipoAtestado = 'grados' | 'certificaciones' | 'capacitaciones' | 'experiencias' | 'idiomas';

const PLURAL: Record<string, TipoAtestado> = {
  grado: 'grados', certificacion: 'certificaciones', capacitacion: 'capacitaciones',
  experiencia: 'experiencias', idioma: 'idiomas',
};

/** El GET devuelve el tipo en singular; las rutas de escritura usan el plural. */
export function tipoPlural(tipo: string): string { return PLURAL[tipo] ?? tipo; }

export interface JornadaOpcion { id: number; codigo: string; nombre: string; proporcion: number | null }
/** Proporcion (0 a 1) como porcentaje con un decimal como maximo. */
export const porcentajeJornada = (p: number): number => Math.round(p * 1000) / 10;
export interface GrupoSinJornada { texto: string; nombramientos: number; plazas: number }

export interface NombramientoAlta {
  puesto: string; clase: string; jornada: string; condicion: string; especialidad?: string; unidadId?: number;
  numeroAccionPersonal?: string; vigenciaDesde?: string; vigenciaHasta?: string; plazaId?: number;
  jornadaId?: number;
}

export interface CeseAlta { motivo: string; fecha?: string; numeroAccionPersonal?: string }

/** Escrituras del expediente: atestados, nombramientos, cese y documentos. */
@Injectable({ providedIn: 'root' })
export class ExpedienteAcciones {
  private readonly api = inject(ApiService);

  registrarAtestado(id: number, tipo: TipoAtestado, dto: Record<string, unknown>): Promise<{ estadoVerificacion: string }> {
    return this.api.post(`/personas/${id}/atestados/${tipo}`, dto);
  }
  editarAtestado(id: number, tipo: string, aid: number, dto: Record<string, unknown>): Promise<void> {
    return this.api.put(`/personas/${id}/atestados/${tipoPlural(tipo)}/${aid}`, dto);
  }
  reenviarAtestado(id: number, tipo: string, aid: number): Promise<void> {
    return this.api.post(`/personas/${id}/atestados/${tipoPlural(tipo)}/${aid}/reenviar`, null);
  }
  /** Jornadas activas del catalogo, con su proporcion (null = sin confirmar). */
  jornadas(): Promise<JornadaOpcion[]> { return this.api.get('/nombramientos/jornadas'); }
  /** Nombramientos y plazas sin jornada catalogada, agrupados por el texto de su jornada. */
  sinJornada(): Promise<GrupoSinJornada[]> { return this.api.get('/nombramientos/sin-jornada'); }
  asignarJornada(texto: string, jornadaId: number): Promise<{ nombramientos: number; plazas: number }> {
    return this.api.post('/nombramientos/asignar-jornada', { texto, jornadaId });
  }
  crearNombramiento(id: number, dto: NombramientoAlta): Promise<unknown> { return this.api.post(`/personas/${id}/nombramientos`, dto); }
  cesar(id: number, dto: CeseAlta): Promise<unknown> { return this.api.post(`/personas/${id}/cese`, dto); }
  guardarDiscapacidad(id: number, dto: CondicionDiscapacidadAlta): Promise<CondicionDiscapacidad> { return this.api.put(`/personas/${id}/discapacidad`, dto); }
  subirFoto(id: number, datos: FormData): Promise<unknown> { return this.api.post(`/personas/${id}/foto`, datos); }
  subirDocumento(id: number, datos: FormData): Promise<DocumentoMeta> { return this.api.post(`/personas/${id}/documentos`, datos); }
  registrarDocumentoIngreso(id: number, datos: FormData): Promise<DocumentoIngresoMeta> { return this.api.post(`/personas/${id}/documentos-ingreso`, datos); }
  anularDocumentoIngreso(id: number, did: number, motivo: string): Promise<void> { return this.api.post(`/personas/${id}/documentos-ingreso/${did}/anular`, { motivo }); }
  descargarDocumentoIngreso(id: number, did: number, nombre: string): Promise<void> { return this.api.descargar(`/personas/${id}/documentos-ingreso/${did}/archivo`, nombre); }
}
