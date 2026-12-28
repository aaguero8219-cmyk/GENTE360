import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';
import { Antiguedad, Atestados, ChecklistItem, CondicionDiscapacidad, Dependiente, DocumentoIngresoMeta, DocumentoMeta, ExpedienteResumen, Nombramiento, tipoPlural } from './expediente.api';

export type { ExpedienteResumen, Atestados, DocumentoMeta, Nombramiento };

/** Datos de la persona ligada al usuario (espejo del DTO de /me/persona). */
export interface MiPersona {
  id: number; tipoIdentificacion: string; numeroIdentificacion: string; nombre: string; primerApellido: string;
  segundoApellido?: string | null; fechaNacimiento?: string | null; correo?: string | null; telefono?: string | null;
  direccion?: string | null; unidadId?: number | null; estado: string; fechaIngreso: string; fechaBaseAntiguedad: string;
  contactosEmergencia: unknown[]; beneficiarios: unknown[];
}

export interface AntiguedadMe extends Antiguedad { personaId: number; fechaBase: string; fechaCorte: string }

/** Constancia emitida (espejo de GET /me/constancias). */
export interface ConstanciaMeta { id: number; numero: string; codigo: string; tipo: string; estado: string; fechaEmision: string }

/** Respaldo (documento) de un atestado propio. */
export type ClaseRespaldo = 'certificado' | 'comprobante';
export interface Respaldo { id: number; nombre: string; tamanoBytes: number; fecha: string; clase: ClaseRespaldo }

/** Campos de contacto que la persona puede actualizar por si misma. */
export interface ContactoDto {
  correo?: string | null; telefono?: string | null; direccion?: string | null;
}

/** Autoservicio ("Lo mio"): todo opera sobre la persona ligada al usuario autenticado (/me/*). */
@Injectable({ providedIn: 'root' })
export class AutoservicioApi {
  private readonly api = inject(ApiService);

  miPersona(): Promise<MiPersona> { return this.api.get('/me/persona'); }
  miExpediente(): Promise<ExpedienteResumen> { return this.api.get('/me/expediente'); }
  misNombramientos(): Promise<Nombramiento[]> { return this.api.get('/me/nombramientos'); }
  miAntiguedad(fecha?: string): Promise<AntiguedadMe> {
    return this.api.get('/me/antiguedad' + (fecha ? `?fecha=${encodeURIComponent(fecha)}` : ''));
  }
  misAtestados(): Promise<Atestados> { return this.api.get('/me/atestados'); }
  misDependientes(): Promise<Dependiente[]> { return this.api.get('/me/dependientes'); }
  /** Solo lectura; null si no hay condicion registrada (404). */
  async miDiscapacidad(): Promise<CondicionDiscapacidad | null> {
    try { return await this.api.get<CondicionDiscapacidad>('/me/discapacidad'); }
    catch (e) { if (e instanceof HttpErrorResponse && e.status === 404) return null; throw e; }
  }
  misDocumentos(): Promise<DocumentoMeta[]> { return this.api.get('/me/documentos'); }
  /** Solo lectura; shape vacio si no hay datos (404). */
  async misDocumentosIngreso(): Promise<{ checklist: ChecklistItem[]; items: DocumentoIngresoMeta[] }> {
    try { return await this.api.get<{ checklist: ChecklistItem[]; items: DocumentoIngresoMeta[] }>('/me/documentos-ingreso'); }
    catch (e) { if (e instanceof HttpErrorResponse && e.status === 404) return { checklist: [], items: [] }; throw e; }
  }


  actualizarContacto(dto: ContactoDto): Promise<MiPersona> { return this.api.put('/me/persona/contacto', dto); }
  registrarAtestado(tipo: string, alta: Record<string, unknown>): Promise<{ estadoVerificacion: string }> {
    return this.api.post(`/me/atestados/${tipoPlural(tipo)}`, alta);
  }
  editarAtestado(tipo: string, id: number, alta: Record<string, unknown>): Promise<void> {
    return this.api.put(`/me/atestados/${tipoPlural(tipo)}/${id}`, alta);
  }
  reenviarAtestado(tipo: string, id: number): Promise<void> {
    return this.api.post(`/me/atestados/${tipoPlural(tipo)}/${id}/reenviar`, null);
  }

  respaldos(tipo: string, id: number): Promise<Respaldo[]> { return this.api.get(`/me/atestados/${tipoPlural(tipo)}/${id}/documentos`); }
  subirRespaldo(tipo: string, id: number, clase: ClaseRespaldo, archivo: File): Promise<unknown> {
    const datos = new FormData();
    datos.append('archivo', archivo);
    datos.append('clase', clase);
    return this.api.post(`/me/atestados/${tipoPlural(tipo)}/${id}/documentos`, datos);
  }

  emitirConstancia(tipo: string): Promise<{ id: number; numero: string; codigo: string; tipo: string; fechaEmision: string }> {
    return this.api.post('/me/constancias', { tipo });
  }
  misConstancias(): Promise<ConstanciaMeta[]> { return this.api.get('/me/constancias'); }
  descargarConstancia(id: number, nombre: string): Promise<void> { return this.api.descargar('/me/constancias/' + id + '/pdf', nombre); }

  descargarDocumento(id: number, nombre: string): Promise<void> { return this.api.descargar(`/me/documentos/${id}`, nombre); }
  descargarDocumentoIngreso(did: number, nombre: string): Promise<void> { return this.api.descargar(`/me/documentos-ingreso/${did}/archivo`, nombre); }
}
