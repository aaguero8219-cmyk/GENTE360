import { Injectable, inject } from '@angular/core';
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

export interface AtestadoBase { id: number; personaId: number; tipo: string; estadoVerificacion: string }

export interface Atestados {
  grados: (AtestadoBase & { carrera: string; titulo: string; fechaObtencion: string })[];
  certificaciones: (AtestadoBase & { nombre: string; entidadEmisora: string; fechaEmision?: string | null; fechaVencimiento?: string | null })[];
  capacitaciones: (AtestadoBase & { nombre: string; entidadOrganizadora?: string | null; modalidad: string; horas: number; fechaInicio: string })[];
  experiencias: (AtestadoBase & { empleador: string; puesto: string; tipoExperiencia: string; fechaInicio: string; fechaFin?: string | null })[];
  idiomas: (AtestadoBase & { nombre: string; nivel: string })[];
}

export interface DocumentoMeta {
  id: number; personaId: number; tipoDocumentalId?: number | null; nombre: string; huellaSha256?: string | null;
  tamanoBytes?: number | null; confidencialidad?: string | null; creadoPor?: string | null; fecha?: string | null;
}

export interface AntiguedadDetalle extends Antiguedad { personaId: number; fechaBase: string; fechaCorte: string }

/** Acceso de solo lectura al expediente 360 de una persona. */
@Injectable({ providedIn: 'root' })
export class ExpedienteApi {
  private readonly api = inject(ApiService);

  resumen(id: number): Promise<ExpedienteResumen> { return this.api.get(`/personas/${id}/expediente`); }
  lineaTiempo(id: number): Promise<EventoLineaTiempo[]> { return this.api.get(`/personas/${id}/linea-tiempo`); }
  nombramientos(id: number): Promise<Nombramiento[]> { return this.api.get(`/personas/${id}/nombramientos`); }
  atestados(id: number): Promise<Atestados> { return this.api.get(`/personas/${id}/atestados`); }
  documentos(id: number): Promise<DocumentoMeta[]> { return this.api.get(`/personas/${id}/documentos`); }
  antiguedad(id: number, fecha?: string): Promise<AntiguedadDetalle> {
    return this.api.get(`/personas/${id}/antiguedad` + (fecha ? `?fecha=${encodeURIComponent(fecha)}` : ''));
  }
}
