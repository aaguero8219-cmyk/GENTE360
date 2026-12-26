import { Injectable, inject } from '@angular/core';
import { ApiService } from './api';

export type Terminologia = Record<string, string>;
export interface Marca { colorPrimario?: string; colorSecundario?: string; [clave: string]: unknown }
export type Modulos = string[];

export type TipoInstitucion = 'Publico' | 'Privado';
export interface Institucion {
  id: number; codigo: string | null; nombre: string; tipo: TipoInstitucion | null; paqueteNormativo: string;
  /** Lista JSON de modulos activos (p. ej. '["expediente","planillas"]'). */
  modulosJson?: string;
}
export interface AltaInstitucion { nombre: string; tipo: TipoInstitucion; paqueteNormativo: string; codigo?: string }

/** Parametrizacion de la institucion actual y alta de instituciones (plataforma). */
@Injectable({ providedIn: 'root' })
export class ParametrizacionApi {
  private readonly api = inject(ApiService);

  terminologia(): Promise<Terminologia> { return this.api.get('/parametrizacion/terminologia'); }
  guardarTerminologia(t: Terminologia): Promise<Terminologia> { return this.api.put('/parametrizacion/terminologia', t); }
  marca(): Promise<Marca> { return this.api.get('/parametrizacion/marca'); }
  guardarMarca(m: Marca): Promise<Marca> { return this.api.put('/parametrizacion/marca', m); }
  modulos(): Promise<Modulos> { return this.api.get('/parametrizacion/modulos'); }
  guardarModulos(m: Modulos): Promise<Modulos> { return this.api.put('/parametrizacion/modulos', m); }

  instituciones(): Promise<Institucion[]> { return this.api.get('/plataforma/instituciones'); }
  crearInstitucion(a: AltaInstitucion): Promise<Institucion> { return this.api.post('/plataforma/instituciones', a); }
}
