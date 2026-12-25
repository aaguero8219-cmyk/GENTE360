import { Injectable, inject } from '@angular/core';
import { ApiService } from '@core/api/api';

export type TipoItem = 'CompetenciaTransversal' | 'CompetenciaGrupo' | 'Experiencia' | 'Capacitacion' | 'Legal' | 'Otro';

export interface ItemDescripcion { tipo: TipoItem; orden: number; texto: string }

export interface DescripcionPuesto {
  id: number; clasePuestoId: number; version: number; estado: string; codigoClase: string;
  proposito: string; resultadosEsperados: string; impactoGestion: string; relacionesTrabajo: string;
  activosEquipoMateriales: string; independenciaFuncional: string; supervisionEjercida: string | null;
  medioAmbiente: string; exigenciasFisicas: string | null; catalogoGradoAcademicoId: number | null;
  polizaFidelidad: boolean; personalACargo: string; categoria: string | null; observacion: string | null;
  fechaCreacion: string; items: ItemDescripcion[];
}

/** Cuerpo del PUT: la Categoria NO se envia (se deriva del grado en el servidor). */
export interface DescripcionAlta {
  proposito: string; resultadosEsperados: string; impactoGestion: string; relacionesTrabajo: string;
  activosEquipoMateriales: string; independenciaFuncional: string; supervisionEjercida: string; medioAmbiente: string;
  exigenciasFisicas: string; catalogoGradoAcademicoId: number | null; polizaFidelidad: boolean; personalACargo: string;
  observacion: string; items: { tipo: TipoItem; texto: string }[];
}

export interface GradoAcademico { id: number; nombre: string; tipoCategoria: string; activo: boolean }

/** Manual de Puestos: descripcion por clase (RQ 08-03/08-04) y catalogo de grados. */
@Injectable({ providedIn: 'root' })
export class ManualPuestosApi {
  private readonly api = inject(ApiService);

  descripcion(claseId: number): Promise<DescripcionPuesto> { return this.api.get(`/manual-puestos/clases/${claseId}/descripcion`); }
  guardar(claseId: number, a: DescripcionAlta): Promise<DescripcionPuesto> { return this.api.put(`/manual-puestos/clases/${claseId}/descripcion`, a); }
  nuevaVersion(claseId: number): Promise<DescripcionPuesto> { return this.api.post(`/manual-puestos/clases/${claseId}/descripcion/nueva-version`, {}); }
  grados(): Promise<GradoAcademico[]> { return this.api.get('/manual-puestos/catalogo-grados'); }
}
