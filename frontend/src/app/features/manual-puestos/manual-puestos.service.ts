import { Injectable, inject } from '@angular/core';
import { ApiService } from '@core/api/api';
import { StepUpService } from '@shared/step-up/step-up.service';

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

export interface ItemBandejaManual {
  id: number; clasePuestoId: number; codigoClase: string; nombreCargo: string; version: number; consecutivo: string;
  estado: string; fechaCreacion: string;
}
export interface PaginaBandejaManual { items: ItemBandejaManual[]; total: number }
/** Respuesta de aprobar; urlFirma solo viene en la rama RUBRICA (y en el 409 de una version EnFirma). */
export interface ResultadoAprobacionManual { id: number; estado: string; urlFirma?: string | null }

export interface VersionHistorial { id: number; numero: number; fecha: string; usuario: string; accion: string }
export interface CambioHistorial { campo: string; valorAnterior: string | null; valorNuevo: string | null }
export interface DetalleHistorial { numero: number; cambios: CambioHistorial[] }
export interface ParametrosManual { personaAprobadoraId: number | null }

export interface GradoAlta { nombre: string; tipoCategoria: string; activo: boolean }
export interface GradoAcademico { id: number; nombre: string; tipoCategoria: string; activo: boolean }

export type EstadoPuesto = 'VacanteEnPropiedad' | 'VacanteInterina' | 'Propiedad' | 'Interino';
export interface PersonaRef { id: number; nombre: string }
export interface PlusRef { plusId: number; codigo: string; nombre: string }
/** hasta = ultimo dia ausente (null = abierta). motivo/observacion llegan null sin plazas.gestionar (posibles datos de salud). */
export interface AusenciaActiva { id: number; desde: string; hasta: string | null; motivo: string | null; observacion: string | null }
export interface PuestoFila {
  plazaId: number; puesto: string; dependenciaId: number | null; dependencia: string | null; unidadId: number | null; unidad: string | null;
  estado: EstadoPuesto; congelada: boolean; titular: PersonaRef | null; condicionTitular: string | null;
  propietarioAusente: PersonaRef | null; ausenciaActiva: AusenciaActiva | null; pluses: PlusRef[]; manualFinalizado: boolean;
}
export interface EstructuraClase { puestos: PuestoFila[]; plazasSinClase: number }
export interface TitularHistorial {
  nombramientoId: number; persona: PersonaRef; desde: string; hasta: string | null; numeroAccionPersonal: string | null;
  sustitucion: boolean; condicion: string; solicitudId: number | null; tipoMovimiento: string | null; observacion: string | null;
}
export interface AusenciaAlta { desde: string; motivo: string; observacion: string | null }
export interface PlusVigente { plusId: number; codigo: string; nombre: string; asignadoEn: string; observacion: string | null }
export interface EventoResolucion { plusId: number; codigo: string; nombre: string; accion: string; fecha: string; usuarioId: number | null; observacion: string | null }
// Estructura salarial legal (Inc 34): montos como texto con punto decimal; con veMontos=false solo vienen codigo y nombre.
export type EstadoPlusPuesto = 'Calculado' | 'SinValores' | 'SinEscala' | 'SegunPersona' | 'SegunCarrera' | 'NoAplicaSalarioGlobal' | 'SoloInformativo';
export interface PlusMonto { plusId: number; codigo: string; nombre: string; tipo: string | null; estado: EstadoPlusPuesto | null; montoFijo: string | null; montoPorUnidad: string | null }
export interface PuestoSalarial { plazaId: number; puesto: string; estadoBase: 'Disponible' | 'SinCategoria' | 'SinEscala' | null; esquema: 'Compuesto' | 'Global' | null; base: string | null; totalFijo: string | null; pluses: PlusMonto[] }
export interface EstructuraSalarialClase { veMontos: boolean; puestos: PuestoSalarial[] }
export interface ValorPuesto { id: number; columnaId: number; columna: string; columnaRetirada: boolean; modo: 'Monto' | 'Porcentaje' | null; numero: string | null; texto: string | null; vigenteDesde: string; vigenteHasta: string | null; registradoPor: number; registradoEn: string; cerradoPor: number | null; cerradoEn: string | null }
export interface ColumnaValor { columnaId: number; nombre: string; tipoDato: string; orden: number; vigente: ValorPuesto | null }
export interface PlusDetalle extends PlusMonto { asignadoDesde: string | null; columnas: ColumnaValor[] | null; historial: ValorPuesto[] | null }
export interface EstructuraSalarialPuesto { veMontos: boolean; puesto: PuestoSalarial; pluses: PlusDetalle[] }
export interface ResolucionesPuesto { vigentes: PlusVigente[]; historial: EventoResolucion[]; disponibles: PlusRef[] }
export interface CambioPlus { plusId: number; observacion: string }
export interface ResolucionesCambio { asignar: CambioPlus[]; quitar: CambioPlus[] }

export type TipoRequisito = 'Academico' | 'Experiencia' | 'Capacitacion' | 'Legal' | 'Otro';
export interface RequisitoEspecifico { id: number; tipo: TipoRequisito; gradoAcademicoId: number | null; gradoAcademico: string | null; texto: string; orden: number }
export interface ManualEspecifico { puesto: PuestoFila; colegioProfesional: boolean; finalizado: boolean; requisitos: RequisitoEspecifico[] }
export interface RequisitoEspecificoAlta { id?: number; tipo: TipoRequisito; gradoAcademicoId: number | null; texto: string }
export interface ManualEspecificoAlta { colegioProfesional: boolean; requisitos: RequisitoEspecificoAlta[] }

/** Manual de Puestos: descripcion por clase (RQ 08-03/08-04) y catalogo de grados. */
@Injectable({ providedIn: 'root' })
export class ManualPuestosApi {
  private readonly api = inject(ApiService);
  private readonly stepUp = inject(StepUpService);

  descripcion(claseId: number): Promise<DescripcionPuesto> { return this.api.get(`/manual-puestos/clases/${claseId}/descripcion`); }
  guardar(claseId: number, a: DescripcionAlta): Promise<DescripcionPuesto> { return this.api.put(`/manual-puestos/clases/${claseId}/descripcion`, a); }
  nuevaVersion(claseId: number): Promise<DescripcionPuesto> { return this.api.post(`/manual-puestos/clases/${claseId}/descripcion/nueva-version`, {}); }
  grados(): Promise<GradoAcademico[]> { return this.api.get('/manual-puestos/catalogo-grados'); }
  crearGrado(a: GradoAlta): Promise<GradoAcademico> { return this.api.post('/manual-puestos/catalogo-grados', a); }
  actualizarGrado(id: number, a: GradoAlta): Promise<GradoAcademico> { return this.api.put(`/manual-puestos/catalogo-grados/${id}`, a); }

  // Aprobacion (RQ 08-09)
  bandejaAprobacion(): Promise<PaginaBandejaManual> { return this.api.get('/manual-puestos/aprobacion'); }
  /** Rama step-up: el dialogo de re-verificacion adjunta X-StepUp-Metodo / X-StepUp-Codigo. */
  aprobarPorClave(id: number): Promise<ResultadoAprobacionManual> { return this.stepUp.post(`/manual-puestos/aprobacion/${id}/aprobar`, { metodo: 'stepup' }); }
  /** Rama RUBRICA: la version pasa a EnFirma y la respuesta trae urlFirma. */
  aprobarPorFirma(id: number): Promise<ResultadoAprobacionManual> { return this.api.post(`/manual-puestos/aprobacion/${id}/aprobar`, { metodo: 'firma' }); }
  rechazar(id: number, justificacion: string): Promise<ResultadoAprobacionManual> { return this.api.post(`/manual-puestos/aprobacion/${id}/rechazar`, { justificacion }); }
  devolver(id: number, justificacion: string): Promise<ResultadoAprobacionManual> { return this.api.post(`/manual-puestos/aprobacion/${id}/devolver`, { justificacion }); }

  // Historicos (RQ 08-08)
  historial(claseId: number, q?: string): Promise<{ items: VersionHistorial[] }> {
    return this.api.get(`/manual-puestos/clases/${claseId}/historial${q ? '?q=' + encodeURIComponent(q) : ''}`);
  }
  detalleHistorial(numero: number, claseId: number): Promise<DetalleHistorial> {
    return this.api.get(`/manual-puestos/historial/${numero}?claseId=${claseId}`);
  }
  descargarPdfHistorial(numero: number, claseId: number, codigoClase: string): Promise<void> {
    return this.api.descargar(`/manual-puestos/historial/${numero}/pdf?claseId=${claseId}`, `manual-puestos-${codigoClase}-v${numero}.pdf`);
  }

  // Parametros (RQ 08-01)
  parametros(): Promise<ParametrosManual> { return this.api.get('/manual-puestos/parametros'); }
  guardarParametros(personaAprobadoraId: number): Promise<ParametrosManual> { return this.api.put('/manual-puestos/parametros', { personaAprobadoraId }); }

  // Estructura organizacional (Etapa 2): el corte es siempre hoy (se omite el parametro).
  estructura(claseId: number): Promise<EstructuraClase> { return this.api.get(`/manual-puestos/clases/${claseId}/estructura`); }
  titulares(plazaId: number): Promise<TitularHistorial[]> { return this.api.get(`/manual-puestos/puestos/${plazaId}/titulares`); }
  registrarAusencia(plazaId: number, a: AusenciaAlta): Promise<AusenciaActiva> { return this.api.post(`/manual-puestos/puestos/${plazaId}/ausencias`, a); }
  reintegrar(plazaId: number, ausenciaId: number, fecha: string): Promise<void> {
    return this.api.post(`/manual-puestos/puestos/${plazaId}/ausencias/${ausenciaId}/reintegro`, { fecha });
  }
  resoluciones(plazaId: number): Promise<ResolucionesPuesto> { return this.api.get(`/manual-puestos/puestos/${plazaId}/resoluciones`); }
  guardarResoluciones(plazaId: number, c: ResolucionesCambio): Promise<unknown> { return this.api.put(`/manual-puestos/puestos/${plazaId}/resoluciones`, c); }

  // Estructura salarial legal (Inc 34)
  estructuraSalarial(claseId: number): Promise<EstructuraSalarialClase> { return this.api.get(`/manual-puestos/clases/${claseId}/estructura-salarial`); }
  estructuraSalarialPuesto(plazaId: number): Promise<EstructuraSalarialPuesto> { return this.api.get(`/manual-puestos/puestos/${plazaId}/estructura-salarial`); }

  // Puestos especificos (Etapa 2)
  especifico(plazaId: number): Promise<ManualEspecifico> { return this.api.get(`/manual-puestos/puestos/${plazaId}/especifico`); }
  guardarEspecifico(plazaId: number, a: ManualEspecificoAlta): Promise<unknown> { return this.api.put(`/manual-puestos/puestos/${plazaId}/especifico`, a); }
  finalizarEspecifico(plazaId: number): Promise<unknown> { return this.api.post(`/manual-puestos/puestos/${plazaId}/especifico/finalizar`, {}); }
  reabrirEspecifico(plazaId: number): Promise<unknown> { return this.api.post(`/manual-puestos/puestos/${plazaId}/especifico/reabrir`, {}); }
}
