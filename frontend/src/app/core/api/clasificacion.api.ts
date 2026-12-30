import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type RegimenClasificacion = 'ServicioCivil' | 'Institucional' | 'Otro';
export type TipoCategoria = 'BaseMasPluses' | 'Global';

export interface ClaseClasificacion {
  id: number; codigo: string; nombre: string; estrato: string; nivelNumerico: number | null; subnivel: string | null;
  esClaseAncha: boolean; claseAnchaPadreId: number | null; regimen: RegimenClasificacion; categoriaSalarialId: number | null;
  fuenteNormativa: string | null; vigenteDesde: string; vigenteHasta: string | null; activo: boolean;
}
export type ClaseAlta = Omit<ClaseClasificacion, 'id'>;

export interface Especialidad {
  id: number; codigo: string; nombre: string; claseDePuestoId: number | null; requisitosAcademicos: string | null;
  colegioProfesionalRequerido: boolean; vigenteDesde: string; vigenteHasta: string | null; activo: boolean;
}
export type EspecialidadAlta = Omit<Especialidad, 'id'>;

export interface CategoriaSalarial {
  id: number; codigoCategoria: string; nivelSalarial: string | null; tipo: TipoCategoria; salarioBase: number | null;
  montoGlobal: number | null; resolucionEscala: string | null; vigenteDesde: string; vigenteHasta: string | null; activo: boolean; profesional: boolean;
}
export type CategoriaAlta = Omit<CategoriaSalarial, 'id'>;

export interface ErrorImportacion { fila: number; mensaje: string }
export interface ResultadoImportacion { creados: number; actualizados: number; omitidos: number; errores: ErrorImportacion[] }

/** Clasificacion de puestos (clases, especialidades, categorias salariales). Lectura: autenticado; escritura: catalogos.editar. */
@Injectable({ providedIn: 'root' })
export class ClasificacionApi {
  private readonly api = inject(ApiService);

  clases(): Promise<ClaseClasificacion[]> { return this.api.get('/catalogos/clases-puesto'); }
  crearClase(a: ClaseAlta): Promise<ClaseClasificacion> { return this.api.post('/catalogos/clases-puesto', a); }
  editarClase(id: number, a: ClaseAlta): Promise<ClaseClasificacion> { return this.api.put(`/catalogos/clases-puesto/${id}`, a); }
  bajaClase(id: number): Promise<void> { return this.api.delete(`/catalogos/clases-puesto/${id}`); }

  especialidades(): Promise<Especialidad[]> { return this.api.get('/catalogos/especialidades'); }
  crearEspecialidad(a: EspecialidadAlta): Promise<Especialidad> { return this.api.post('/catalogos/especialidades', a); }
  editarEspecialidad(id: number, a: EspecialidadAlta): Promise<Especialidad> { return this.api.put(`/catalogos/especialidades/${id}`, a); }
  bajaEspecialidad(id: number): Promise<void> { return this.api.delete(`/catalogos/especialidades/${id}`); }

  categorias(): Promise<CategoriaSalarial[]> { return this.api.get('/catalogos/categorias-salariales'); }
  crearCategoria(a: CategoriaAlta): Promise<CategoriaSalarial> { return this.api.post('/catalogos/categorias-salariales', a); }
  editarCategoria(id: number, a: CategoriaAlta): Promise<CategoriaSalarial> { return this.api.put(`/catalogos/categorias-salariales/${id}`, a); }
  bajaCategoria(id: number): Promise<void> { return this.api.delete(`/catalogos/categorias-salariales/${id}`); }

  /** CSV de la Relacion de Puestos: multipart, campo "archivo". */
  importar(datos: FormData): Promise<ResultadoImportacion> { return this.api.post('/catalogos/importar', datos); }
}
