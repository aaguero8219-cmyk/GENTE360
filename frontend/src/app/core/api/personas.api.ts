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
  estadoCivil?: string | null;
  nacionalidad?: string | null;
  sexo?: string | null;
  /** Ruta del API de la foto (se pide autenticada), o null si no tiene. */
  fotoUrl?: string | null;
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
  estadoCivil?: string;
  nacionalidad?: string;
  sexo?: string;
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

/** Valores y etiquetas de los catalogos cerrados del backend (CatalogosPersona.cs). */
export const ESTADOS_CIVILES: { valor: string; texto: string }[] = [
  { valor: 'soltero', texto: 'Soltero(a)' }, { valor: 'casado', texto: 'Casado(a)' }, { valor: 'union_libre', texto: 'Uni\u00f3n libre' },
  { valor: 'divorciado', texto: 'Divorciado(a)' }, { valor: 'viudo', texto: 'Viudo(a)' }, { valor: 'separado', texto: 'Separado(a)' },
];
export const SEXOS: { valor: string; texto: string }[] = [
  { valor: 'femenino', texto: 'Femenino' }, { valor: 'masculino', texto: 'Masculino' }, { valor: 'no_indica', texto: 'No indica' },
];
export const PARENTESCOS: Record<string, string> = { hijo: 'Hijo(a)', conyuge: 'C\u00f3nyuge', padre: 'Padre', madre: 'Madre', otro: 'Otro' };
export const TIPOS_DISCAPACIDAD: { valor: string; texto: string }[] = [
  { valor: 'fisica', texto: 'F\u00edsica' }, { valor: 'visual', texto: 'Visual' }, { valor: 'auditiva', texto: 'Auditiva' },
  { valor: 'cognitiva', texto: 'Cognitiva' }, { valor: 'psicosocial', texto: 'Psicosocial' }, { valor: 'multiple', texto: 'M\u00faltiple' },
  { valor: 'otra', texto: 'Otra' },
];

/** Texto legible de un valor de catalogo (devuelve el valor tal cual si no se conoce). */
export function textoCatalogo(lista: { valor: string; texto: string }[], v?: string | null): string {
  return v ? (lista.find(x => x.valor === v)?.texto ?? v) : '\u2014';
}

/** Requisitos de ingreso del expediente (Inc 19). */
export const TIPOS_DOCUMENTO_INGRESO: { valor: string; texto: string }[] = [
  { valor: 'hoja_delincuencia', texto: 'Hoja de delincuencia' },
  { valor: 'dictamen_medico', texto: 'Dictamen m\u00e9dico de ingreso' },
  { valor: 'juramentacion', texto: 'Juramentaci\u00f3n / acta de toma de posesi\u00f3n' },
  { valor: 'declaracion_no_parentesco', texto: 'Declaraci\u00f3n jurada de no parentesco' },
  { valor: 'consentimiento_datos', texto: 'Consentimiento de tratamiento de datos' },
];
