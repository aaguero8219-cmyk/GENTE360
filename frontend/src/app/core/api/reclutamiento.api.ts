import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EstadoSeleccion = 'Pendiente' | 'Nombrado' | 'Renuncio' | 'NoSePresento';
export type EstadoIngreso = 'nombrado' | 'renuncio' | 'no_se_presento';

export interface Seleccion {
  concurso: string; tipoConcurso: string; resultado: string; estado: EstadoSeleccion | string; fechaCierre: string;
  motivo: string | null; plazaCodigo: string; cargo: string; identificacion: string | null; nombreCandidato: string | null;
  puntaje: number | null; personaId: number | null; recibido: string; procesado: string | null;
}
export interface DocumentoSeleccion { id: number; nombre: string; tipoDocumentalId: number; tamanoBytes: number; descargaUrl: string }
/** Nomina de elegibles sin identidad (Ley 8968): solo posicion y puntaje. */
export interface Elegible { posicion: number | null; puntaje: number | null }
export interface DetalleSeleccion {
  seleccion: Seleccion; correo: string | null; telefono: string | null; documentos: DocumentoSeleccion[]; nominaElegibles: Elegible[];
}
export interface IngresoSeleccion { estado: EstadoIngreso; fechaIngreso?: string; numeroEmpleado?: string; observacion?: string }
export interface ResultadoIngreso { yaConfirmado: boolean; seleccion: Seleccion }
export interface EstadoIntegracion { habilitado: boolean; ok?: boolean; api?: string; version?: string; ambiente?: string; hora?: string }

/** Bandeja de Reclutamiento y Seleccion: selecciones, detalle, ingreso y estado de la integracion. */
@Injectable({ providedIn: 'root' })
export class ReclutamientoApi {
  private readonly api = inject(ApiService);

  estado(): Promise<EstadoIntegracion> { return this.api.get('/integracion/reclutamiento/estado'); }
  sincronizarCatalogos(): Promise<unknown> { return this.api.post('/integracion/reclutamiento/sincronizar', {}); }

  selecciones(estado?: string): Promise<Seleccion[]> {
    return this.api.get('/reclutamiento/selecciones' + (estado ? `?estado=${encodeURIComponent(estado)}` : ''));
  }
  detalle(concurso: string): Promise<DetalleSeleccion> {
    return this.api.get(`/reclutamiento/selecciones/${encodeURIComponent(concurso)}`);
  }
  sincronizar(concurso: string): Promise<DetalleSeleccion> {
    return this.api.post(`/reclutamiento/selecciones/${encodeURIComponent(concurso)}/sincronizar`, {});
  }
  registrarIngreso(concurso: string, body: IngresoSeleccion): Promise<ResultadoIngreso> {
    return this.api.post(`/reclutamiento/selecciones/${encodeURIComponent(concurso)}/ingreso`, body);
  }
  /** Descarga por el backend autenticado (descargaUrl = /personas/{id}/documentos/{docId}). */
  descargarDocumento(d: DocumentoSeleccion): Promise<void> { return this.api.descargar(d.descargaUrl, d.nombre); }
}
