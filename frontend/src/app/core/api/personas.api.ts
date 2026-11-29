import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type EstadoPersona = 'Preingreso' | 'Activo' | 'Pasivo';

export interface Persona {
  id: number;
  tipoIdentificacion: string;
  numeroIdentificacion: string;
  nombre: string;
  primerApellido: string;
  segundoApellido?: string | null;
  fechaNacimiento?: string | null;
  correo?: string | null;
  telefono?: string | null;
  direccion?: string | null;
  unidadId?: number | null;
  estado: EstadoPersona;
  fechaIngreso: string;
  fechaBaseAntiguedad: string;
}

export interface PaginaPersonas { items: Persona[]; total: number; pagina: number; tamano: number }

export interface FiltroPersonas { q?: string; estado?: string; unidadId?: number | null; pagina?: number; tamano?: number }

export interface PersonaAlta {
  tipoIdentificacion: string;
  numeroIdentificacion: string;
  nombre: string;
  primerApellido: string;
  segundoApellido?: string;
  fechaNacimiento?: string;
  correo?: string;
  telefono?: string;
  direccion?: string;
  unidadId?: number;
  fechaIngreso?: string;
}

/** Acceso al API de personas (directorio y expediente). */
@Injectable({ providedIn: 'root' })
export class PersonasApi {
  private readonly api = inject(ApiService);

  listar(f: FiltroPersonas = {}): Promise<PaginaPersonas> {
    const p = new URLSearchParams();
    if (f.q) p.set('q', f.q);
    if (f.estado) p.set('estado', f.estado);
    if (f.unidadId != null) p.set('unidadId', String(f.unidadId));
    if (f.pagina) p.set('pagina', String(f.pagina));
    if (f.tamano) p.set('tamano', String(f.tamano));
    const qs = p.toString();
    return this.api.get<PaginaPersonas>('/personas' + (qs ? '?' + qs : ''));
  }

  crear(dto: PersonaAlta): Promise<Persona> {
    return this.api.post<Persona>('/personas', dto);
  }

  obtener(id: number): Promise<Persona> {
    return this.api.get<Persona>(`/personas/${id}`);
  }
}
