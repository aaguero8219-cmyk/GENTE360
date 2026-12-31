import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { KeyValuePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { Autorizacion } from '@core/auth/autorizacion';
import { PermisosSolicitudesApi, SaldoTipoPermiso, SolicitudPermiso } from '@core/api/permisos.api';
import { AltaIncapacidad, Incapacidad, IncapacidadesRegistroApi, TipoIncapacidad } from '@core/api/incapacidades.api';
import { construirAlta, puedeCancelarPermiso, textoCantidad, textoPeriodo } from '@features/permisos/alta-permiso';
import { AtestadosApi } from '@core/api/atestados.api';
import { mensajeAccion } from '@core/api/errores-api';
import { DiaAlta, Programa, SaldoVacaciones, SolicitudVacaciones, VacacionesApi, VacacionesConfigApi } from '@core/api/vacaciones.api';
import {
  AtestadoBase, Atestados, ChecklistItem, DocumentoIngresoMeta, DocumentoMeta, EventoLineaTiempo, ExpedienteAcciones, ExpedienteApi, ExpedienteResumen, Nombramiento, TipoAtestado, estaVencido, tipoPlural,
} from '@core/api/expediente.api';
import { ESTADOS_CIVILES, SEXOS, textoCatalogo } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';
import { AtestadoFormComponent, EdicionAtestado } from '@features/atestados/atestado-form';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { ConstanciasPersonaComponent } from '@features/constancias/constancias-persona';
import { CalendarioDiasComponent } from '@shared/vacaciones/calendario-dias';
import { SaldoPeriodosComponent } from '@shared/vacaciones/saldo-periodos';
import { ReintegroDiasComponent } from '@shared/vacaciones/reintegro-dias';
import { CarreraPersonaComponent } from '@features/carrera/carrera-persona.component';
import { CarreraService, MiCarrera } from '@features/carrera/carrera.service';
import { CeseFormComponent } from './cese-form';
import { DocumentoCargaComponent } from './documento-carga';
import { AtestadoRespaldosComponent } from './atestado-respaldos';
import { DatosFamiliaresComponent } from './datos-familiares';
import { DocumentosIngresoComponent } from './documentos-ingreso';
import { FotoPersonaComponent } from './foto-persona';
import { MovimientosPersonaComponent } from './movimientos-persona';
import { NombramientoFormComponent } from './nombramiento-form';
import { PeriodosAnualidadesComponent } from './periodos-anualidades';

type Pestana = 'resumen' | 'nombramientos' | 'atestados' | 'documentos' | 'documentos-ingreso' | 'tiempo' | 'vacaciones' | 'permisos' | 'incapacidades' | 'carrera' | 'periodos' | 'movimientos';
type Panel = '' | 'atestado' | 'nombramiento' | 'cese' | 'documento';

const AVISOS: Record<Exclude<Panel, ''>, string> = {
  atestado: 'Atestado registrado.',
  nombramiento: 'Nombramiento registrado.',
  cese: 'Cese registrado. La persona qued\u00f3 en estado Pasivo.',
  documento: 'Documento cargado.',
};

interface FilaAtestado {
  clave: string; id: number; /** Tipo del API (singular). */ tipo: string; tipoTexto: string; titulo: string; emisor: string; fecha: string; estado: string;
  observacion?: string | null; verificadoPor?: number | null; fechaVerificacion?: string | null; enRevisionPor?: number | null;
  valores: Record<string, string | boolean>;
}

type AccionFila = { clave: string; kind: 'rechazar' | 'subsanar' | 'editar' | 'respaldos' };

/** Valores del formulario de edicion a partir de la fila del API (las claves coinciden con el DTO). */
function valoresDe(x: object): Record<string, string | boolean> {
  const v: Record<string, string | boolean> = {};
  for (const [k, val] of Object.entries(x as Record<string, unknown>)) {
    if (val === null || val === undefined) continue;
    if (typeof val === 'boolean') v[k] = val;
    else if (typeof val === 'string') v[k] = /^[0-9]{4}-[0-9]{2}-[0-9]{2}T/.test(val) ? val.slice(0, 10) : val;
    else if (typeof val === 'number') v[k] = String(val);
  }
  const te = (x as { tipoExperiencia?: string }).tipoExperiencia;
  if (te) v['tipo'] = te;
  return v;
}

interface Carga<T> { datos: T | null; cargando: boolean; error: string }

const vacio = <T>(): Carga<T> => ({ datos: null, cargando: false, error: '' });

const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];

const ESTADOS_VERIFICACION: Record<string, { texto: string; clase: string }> = {
  Pendiente: { texto: 'Pendiente', clase: 'b-av' },
  EnRevision: { texto: 'En revisi\u00f3n', clase: 'b-in' },
  Verificado: { texto: 'Verificado', clase: 'b-ok' },
  Rechazado: { texto: 'Rechazado', clase: 'b-er' },
  RequiereSubsanacion: { texto: 'Requiere subsanaci\u00f3n', clase: 'b-av' },
};

const ESTADOS_VACACIONES: Record<string, { texto: string; clase: string }> = {
  Solicitada: { texto: 'Solicitada', clase: 'b-av' },
  Aprobada: { texto: 'Aprobada', clase: 'b-ok' },
  Rechazada: { texto: 'Rechazada', clase: 'b-er' },
  Cancelada: { texto: 'Cancelada', clase: 'b-gris' },
  Registrada: { texto: 'Registrada', clase: 'b-ok' },
  Anulada: { texto: 'Anulada', clase: 'b-gris' },
};

const CONDICIONES: Record<string, string> = { PlazoFijo: 'Plazo fijo' };

/** Expediente 360 de una persona: cabecera y pestanas cargadas bajo demanda. */
@Component({
  selector: 'g360-expediente',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [KeyValuePipe, FormsModule, AtestadoFormComponent, MotivoFormComponent, CarreraPersonaComponent, CeseFormComponent, DocumentoCargaComponent, AtestadoRespaldosComponent, DocumentosIngresoComponent, DatosFamiliaresComponent, FotoPersonaComponent, NombramientoFormComponent, ConstanciasPersonaComponent, CalendarioDiasComponent, SaldoPeriodosComponent, ReintegroDiasComponent, PeriodosAnualidadesComponent, MovimientosPersonaComponent],
  templateUrl: './expediente.html',
})
export class ExpedienteComponent implements OnInit {
  private readonly api = inject(ExpedienteApi);
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly verificacion = inject(AtestadosApi);
  private readonly vacApi = inject(VacacionesApi);
  private readonly vacConfig = inject(VacacionesConfigApi);
  private readonly permApi = inject(PermisosSolicitudesApi);
  private readonly incApi = inject(IncapacidadesRegistroApi);
  private readonly carreraApi = inject(CarreraService);
  protected readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);
  private readonly destruido = inject(DestroyRef);
  private personaId = NaN;

  private readonly todasPestanas: { id: Pestana; texto: string }[] = [
    { id: 'resumen', texto: 'Resumen 360' },
    { id: 'nombramientos', texto: 'Nombramientos' },
    { id: 'atestados', texto: 'Atestados' },
    { id: 'carrera', texto: 'Carrera profesional' },
    { id: 'documentos', texto: 'Documentos' },
    { id: 'documentos-ingreso', texto: 'Documentos de ingreso' },
    { id: 'periodos', texto: 'Per\u00edodos y anualidades' },
    { id: 'vacaciones', texto: 'Vacaciones' },
    { id: 'permisos', texto: 'Permisos' },
    { id: 'incapacidades', texto: 'Incapacidades' },
    { id: 'movimientos', texto: 'Movimientos' },
    { id: 'tiempo', texto: 'L\u00ednea de tiempo' },
  ];

  /** Incapacidades (dato de salud): solo a quien puede registrar. Carrera: con carrera.ver y el modulo activo en la institucion. */
  protected readonly pestanas = computed(() =>
    this.todasPestanas.filter(p => (p.id !== 'incapacidades' || this.auth.tienePermiso('incapacidades.registrar'))
      && (p.id !== 'carrera' || (this.auth.tienePermiso('carrera.ver') && this.carreraApi.moduloActivo()))));

  protected readonly activa = signal<Pestana>('resumen');
  protected readonly panel = signal<Panel>('');
  protected readonly aviso = signal('');
  protected readonly idPersona = signal(0);
  protected readonly resumen = signal<Carga<ExpedienteResumen>>({ datos: null, cargando: true, error: '' });
  protected readonly nombramientos = signal<Carga<Nombramiento[]>>(vacio());
  protected readonly atestados = signal<Carga<Atestados>>(vacio());
  protected readonly documentos = signal<Carga<DocumentoMeta[]>>(vacio());
  protected readonly docsIngreso = signal<Carga<{ checklist: ChecklistItem[]; items: DocumentoIngresoMeta[] }>>(vacio());
  protected readonly tiempo = signal<Carga<EventoLineaTiempo[]>>(vacio());
  protected readonly carrera = signal<Carga<{ datos: MiCarrera; corte: string }>>(vacio());

  protected readonly vacaciones = signal<Carga<SaldoVacaciones>>(vacio());
  protected readonly programas = signal<Programa[]>([]);
  protected readonly programaSel = signal('');
  protected readonly vDias = signal<DiaAlta[]>([]);
  protected readonly vEnviando = signal(false);
  protected readonly vError = signal('');
  protected readonly vAviso = signal('');
  protected readonly vRechazo = signal<number | null>(null);
  /** Madre sobre la que RH arma un reintegro (formulario bajo la fila). */
  protected readonly vReintegro = signal<SolicitudVacaciones | null>(null);
  protected readonly vReintegroError = signal('');
  /** Una clave por solicitud: Angular recrea el formulario de motivo al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const id = this.vRechazo(); return id === null ? [] : ['vac' + id]; });

  protected readonly permisos = signal<Carga<{ saldos: SaldoTipoPermiso[]; solicitudes: SolicitudPermiso[] }>>(vacio());
  protected readonly pTipo = signal('');
  protected readonly pDesde = signal('');
  protected readonly pHasta = signal('');
  protected readonly pFecha = signal('');
  protected readonly pHoraInicio = signal('');
  protected readonly pHoraFin = signal('');
  protected readonly pJustificacion = signal('');
  protected readonly pEnviando = signal(false);
  protected readonly pError = signal('');
  protected readonly pAviso = signal('');
  protected readonly pTipoSel = computed(() => this.permisos().datos?.saldos.find(s => String(s.tipoPermisoId) === this.pTipo()));
  protected readonly cantidadPerm = textoCantidad;
  protected readonly periodoPerm = textoPeriodo;
  protected readonly puedeCancelarPerm = (s: SolicitudPermiso) => puedeCancelarPermiso(s.estado);

  protected readonly incapacidades = signal<Carga<{ tipos: TipoIncapacidad[]; lista: Incapacidad[] }>>(vacio());
  protected readonly iTipo = signal('');
  protected readonly iDesde = signal('');
  protected readonly iHasta = signal('');
  protected readonly iBoleta = signal('');
  protected readonly iDiagnostico = signal('');
  protected readonly iEsProrroga = signal(false);
  protected readonly iOrigen = signal('');
  protected readonly iEnviando = signal(false);
  protected readonly iError = signal('');
  protected readonly iAviso = signal('');
  protected readonly iAnulando = signal<number | null>(null);
  /** Una clave por incapacidad: el formulario de motivo se recrea limpio al cambiar de fila. */
  protected readonly claveAnulacion = computed(() => { const id = this.iAnulando(); return id === null ? [] : ['inc' + id]; });

  protected readonly accion = signal<AccionFila | null>(null);
  protected readonly enviandoAccion = signal(false);
  protected readonly descargando = signal(false);
  protected readonly errorDescarga = signal('');
  protected readonly errorAccion = signal('');

  protected readonly nombreCompleto = computed(() => {
    const p = this.resumen().datos?.persona;
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : '';
  });

  protected readonly iniciales = computed(() => {
    const p = this.resumen().datos?.persona;
    return p ? ((p.nombre[0] ?? '') + (p.primerApellido[0] ?? '')).toUpperCase() : '';
  });

  protected readonly filasAtestados = computed<FilaAtestado[]>(() => {
    const a = this.atestados().datos;
    if (!a) return [];
    const f = (x: object, p: Pick<FilaAtestado, 'clave' | 'tipoTexto' | 'titulo' | 'emisor' | 'fecha'>): FilaAtestado => {
      const b = x as AtestadoBase;
      return { ...p, id: b.id, tipo: b.tipo, estado: b.estadoVerificacion, observacion: b.observacion, verificadoPor: b.verificadoPor,
        fechaVerificacion: b.fechaVerificacion, enRevisionPor: b.enRevisionPor, valores: valoresDe(x) };
    };
    return [
      ...a.grados.map(x => f(x, { clave: 'g' + x.id, titulo: x.titulo, tipoTexto: 'Grado', emisor: x.carrera, fecha: this.fecha(x.fechaObtencion) })),
      ...a.certificaciones.map(x => f(x, { clave: 'c' + x.id, titulo: x.nombre, tipoTexto: 'Certificaci\u00f3n', emisor: x.entidadEmisora, fecha: this.fecha(x.fechaEmision) + (x.fechaVencimiento ? ' \u00b7 vence ' + this.fecha(x.fechaVencimiento) : '') })),
      ...a.capacitaciones.map(x => f(x, { clave: 'k' + x.id, titulo: x.nombre, tipoTexto: 'Capacitaci\u00f3n', emisor: x.entidadOrganizadora ?? '\u2014', fecha: this.fecha(x.fechaInicio) + ' \u00b7 ' + x.horas + ' h' + (x.fechaVencimiento ? ' \u00b7 vence ' + this.fecha(x.fechaVencimiento) + (estaVencido(x.fechaVencimiento) ? ' (vencido)' : '') : '') })),
      ...a.experiencias.map(x => f(x, { clave: 'e' + x.id, titulo: x.puesto, tipoTexto: 'Experiencia', emisor: x.empleador, fecha: this.fecha(x.fechaInicio) + ' \u2014 ' + (x.fechaFin ? this.fecha(x.fechaFin) : 'actual') })),
      ...a.idiomas.map(x => f(x, { clave: 'i' + x.id, titulo: x.nombre + ' (' + x.nivel + ')', tipoTexto: 'Idioma', emisor: '\u2014', fecha: '\u2014' })),
    ];
  });

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Personas', 'Expediente 360']);
    // El id se lee de forma reactiva: Angular reutiliza la instancia al pasar de /personas/7 a /personas/9.
    this.ruta.paramMap.pipe(takeUntilDestroyed(this.destruido)).subscribe(p => this.alCambiarId(Number(p.get('id'))));
  }

  private alCambiarId(id: number): void {
    this.personaId = id;
    this.idPersona.set(id);
    this.panel.set('');
    this.accion.set(null);
    this.aviso.set('');
    this.activa.set('resumen');
    this.nombramientos.set(vacio());
    this.atestados.set(vacio());
    this.documentos.set(vacio());
    this.docsIngreso.set(vacio());
    this.tiempo.set(vacio());
    this.carrera.set(vacio());
    this.vacaciones.set(vacio());
    this.programas.set([]);
    this.programaSel.set('');
    this.vDias.set([]);
    this.vError.set('');
    this.vAviso.set('');
    this.vRechazo.set(null);
    this.permisos.set(vacio());
    this.pTipo.set('');
    this.pError.set('');
    this.pAviso.set('');
    this.incapacidades.set(vacio());
    this.iTipo.set('');
    this.iDesde.set('');
    this.iHasta.set('');
    this.iBoleta.set('');
    this.iDiagnostico.set('');
    this.iEsProrroga.set(false);
    this.iOrigen.set('');
    this.iError.set('');
    this.iAviso.set('');
    this.iAnulando.set(null);
    void this.cargarResumen();
  }

  protected elegir(p: Pestana): void {
    this.activa.set(p);
    this.panel.set('');
    this.accion.set(null);
    this.aviso.set('');
    void this.cargarPestana(p);
  }

  protected abrirPanel(p: Panel): void {
    this.aviso.set('');
    this.panel.set(this.panel() === p ? '' : p);
  }

  /** Tras una escritura exitosa: cierra el panel, avisa y refresca resumen y la pestana afectada. */
  protected alHecho(p: Exclude<Panel, ''>, detalle = '', aviso?: string): void {
    this.panel.set('');
    this.accion.set(null);
    this.aviso.set(aviso ?? AVISOS[p] + detalle);
    void this.cargarResumen(true);
    const pestana: Pestana = p === 'atestado' ? 'atestados' : p === 'documento' ? 'documentos' : 'nombramientos';
    // Las demas pestanas se vuelven a pedir al abrirlas (resumen y linea de tiempo cambian con cualquier alta).
    if (pestana !== 'nombramientos') this.nombramientos.set(vacio());
    if (pestana !== 'atestados') this.atestados.set(vacio());
    if (pestana !== 'documentos') this.documentos.set(vacio());
    this.tiempo.set(vacio());
    void this.cargarPestana(pestana, true);
  }

  protected fotoCambiada(): void {
    this.aviso.set('Foto actualizada.');
    void this.cargarResumen(true);
  }

  /** Tras registrar/anular un documento de ingreso: refresca el conteo de la pestana. */
  protected recargarIngreso(): void { void this.cargarPestana('documentos-ingreso', true); }

  protected vigentes(c: ChecklistItem[]): number { return c.filter(x => x.estado === 'vigente').length; }

  protected async descargarHistorico(formato: 'xls' | 'pdf'): Promise<void> {
    this.descargando.set(true);
    this.errorDescarga.set('');
    try {
      await (formato === 'xls' ? this.api.descargarHistoricoXls(this.personaId) : this.api.descargarHistoricoPdf(this.personaId));
    } catch {
      this.errorDescarga.set('No se pudo descargar la hoja de servicios.');
    } finally {
      this.descargando.set(false);
    }
  }

  protected reintentar(): void {
    if (this.activa() === 'resumen') void this.cargarResumen();
    else void this.cargarPestana(this.activa(), true);
  }

  protected antiguedadTexto(): string {
    const a = this.resumen().datos?.antiguedad;
    return a ? `${a.anios} a \u00b7 ${a.meses} m \u00b7 ${a.semanas * 7 + a.dias} d` : '';
  }

  protected readonly estadoCivilTxt = (v?: string | null) => textoCatalogo(ESTADOS_CIVILES, v);
  protected readonly sexoTxt = (v?: string | null) => textoCatalogo(SEXOS, v);
  protected readonly puedeEditarPersona = computed(() => this.auth.tienePermiso('personas.editar'));

  protected condicion(c: string): string { return CONDICIONES[c] ?? c; }

  protected enVerificacion(a: FilaAtestado): boolean { return a.estado === 'Pendiente' || a.estado === 'EnRevision'; }

  protected puedeEditar(a: FilaAtestado): boolean {
    return this.auth.tienePermiso('expediente.editar') && (a.estado === 'RequiereSubsanacion' || a.estado === 'Verificado');
  }

  protected enAccion(a: FilaAtestado, kind: AccionFila['kind']): boolean {
    const x = this.accion();
    return !!x && x.clave === a.clave && x.kind === kind;
  }

  protected abrirAccion(a: FilaAtestado, kind: AccionFila['kind']): void {
    this.errorAccion.set('');
    this.accion.set(this.enAccion(a, kind) ? null : { clave: a.clave, kind });
  }

  protected edicionDe(a: FilaAtestado): EdicionAtestado {
    return { tipo: tipoPlural(a.tipo) as TipoAtestado, id: a.id, valores: a.valores };
  }

  /** Corre una accion sobre un atestado y recarga la pestana; el error queda visible sin cerrar el panel. */
  private async correr(accion: () => Promise<void>, aviso: string, que: string): Promise<void> {
    if (this.enviandoAccion()) return;
    this.enviandoAccion.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, que));
      this.enviandoAccion.set(false);
      return;
    }
    this.enviandoAccion.set(false);
    this.alHecho('atestado', '', aviso);
  }

  protected tomar(a: FilaAtestado): Promise<void> {
    return this.correr(() => this.verificacion.tomar(this.personaId, a.tipo, a.id), 'Atestado tomado en revisi\u00f3n.', 'verificar atestados');
  }

  protected verificar(a: FilaAtestado): Promise<void> {
    return this.correr(() => this.verificacion.verificar(this.personaId, a.tipo, a.id), 'Atestado verificado.', 'verificar atestados');
  }

  protected confirmarMotivo(a: FilaAtestado, motivo: string): Promise<void> {
    const rechazar = this.accion()?.kind === 'rechazar';
    return this.correr(
      () => rechazar ? this.verificacion.rechazar(this.personaId, a.tipo, a.id, motivo) : this.verificacion.subsanar(this.personaId, a.tipo, a.id, motivo),
      rechazar ? 'Atestado rechazado.' : 'Subsanaci\u00f3n solicitada.', 'verificar atestados');
  }

  protected reenviar(a: FilaAtestado): Promise<void> {
    return this.correr(() => this.acciones.reenviarAtestado(this.personaId, a.tipo, a.id), 'Atestado reenviado a verificaci\u00f3n.', 'editar atestados');
  }

  protected estadoVerif(e: string): { texto: string; clase: string } {
    return ESTADOS_VERIFICACION[e] ?? { texto: e, clase: 'b-gris' };
  }

  protected claseEstado(e: string): string { return e === 'Activo' ? 'b-ok' : e === 'Pasivo' ? 'b-gris' : 'b-av'; }

  protected corto(h?: string | null): string { return h ? h.slice(0, 4) + '\u2026' + h.slice(-4) : '\u2014'; }

  protected tamano(b?: number | null): string {
    if (b == null) return '\u2014';
    return b < 1024 ? b + ' B' : b < 1048576 ? (b / 1024).toFixed(1) + ' KB' : (b / 1048576).toFixed(1) + ' MB';
  }

  /** Formatea YYYY-MM-DD sin pasar por Date (evita desfases de zona horaria). */
  protected fecha(iso?: string | null): string {
    const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
    return m ? `${Number(m[3])} ${MESES[Number(m[2]) - 1]} ${m[1]}` : '\u2014';
  }

  private async cargarResumen(silencioso = false): Promise<void> {
    const id = this.personaId;
    if (!Number.isInteger(id) || id <= 0) {
      this.resumen.set({ datos: null, cargando: false, error: 'El identificador de la persona no es v\u00e1lido.' });
      return;
    }
    if (!silencioso) this.resumen.set({ datos: null, cargando: true, error: '' });
    try {
      const datos = await this.api.resumen(id);
      if (id === this.personaId) this.resumen.set({ datos, cargando: false, error: '' });
    } catch {
      if (id === this.personaId) this.resumen.set({ datos: null, cargando: false, error: 'No se pudo cargar el expediente de la persona.' });
    }
  }

  private cargarPestana(p: Pestana, forzar = false): Promise<void> {
    switch (p) {
      case 'nombramientos': return this.cargar(this.nombramientos, () => this.api.nombramientos(this.personaId), forzar);
      case 'atestados': return this.cargar(this.atestados, () => this.api.atestados(this.personaId), forzar);
      case 'documentos': return this.cargar(this.documentos, () => this.api.documentos(this.personaId), forzar);
      case 'carrera': return this.cargar(this.carrera, () => this.pedirCarrera(this.personaId), forzar);
      case 'documentos-ingreso': return this.cargar(this.docsIngreso, () => this.api.documentosIngreso(this.personaId), forzar);
      case 'vacaciones': return this.cargarVacaciones(forzar);
      case 'permisos': return this.cargar(this.permisos, () => this.pedirPermisos(this.personaId), forzar);
      case 'incapacidades': return this.cargar(this.incapacidades, () => this.pedirIncapacidades(this.personaId), forzar);
      case 'tiempo': return this.cargar(this.tiempo, () => this.api.lineaTiempo(this.personaId), forzar);
      default: return Promise.resolve();
    }
  }

  private async pedirCarrera(id: number): Promise<{ datos: MiCarrera; corte: string }> {
    const [datos, p] = await Promise.all([this.carreraApi.carreraDe(id), this.carreraApi.parametros()]);
    return { datos, corte: p.fechaCorteLey9635?.slice(0, 10) ?? '' };
  }
  /** Los avisos de la seccion viven en su componente: se refresca sin desmontarlo. */
  protected async recargarCarrera(): Promise<void> {
    const id = this.personaId;
    try { const datos = await this.pedirCarrera(id); if (id === this.personaId) this.carrera.set({ datos, cargando: false, error: '' }); }
    catch { /* se conserva lo mostrado; al volver a la persona se pide de nuevo */ }
  }

  private async cargarVacaciones(forzar: boolean): Promise<void> {
    const id = this.personaId;
    const fue = this.cargar(this.vacaciones, () => this.vacApi.saldoPersona(id), forzar);
    if (this.auth.tienePermiso('vacaciones.configurar') && (forzar || this.programas().length === 0)) {
      try {
        const [lista, actual] = await Promise.all([this.vacConfig.programas(), this.vacConfig.programaDePersona(id)]);
        if (id === this.personaId) {
          this.programas.set(lista.filter(p => p.activo || p.id === actual.programaId));
          this.programaSel.set(actual.programaId == null ? '' : String(actual.programaId));
        }
      } catch { /* el selector queda vacio; el saldo se muestra igual */ }
    }
    await fue;
  }

  private async pedirPermisos(id: number): Promise<{ saldos: SaldoTipoPermiso[]; solicitudes: SolicitudPermiso[] }> {
    const [saldos, solicitudes] = await Promise.all([this.permApi.saldosPersona(id), this.permApi.solicitudesPersona(id)]);
    return { saldos, solicitudes };
  }

  private async pedirIncapacidades(id: number): Promise<{ tipos: TipoIncapacidad[]; lista: Incapacidad[] }> {
    const [tipos, lista] = await Promise.all([this.incApi.tiposActivos(), this.incApi.listarPersona(id)]);
    return { tipos, lista };
  }

  /** Posibles origenes de una prorroga: las incapacidades registradas (no anuladas) de la persona. */
  protected origenesInc(): Incapacidad[] {
    return (this.incapacidades().datos?.lista ?? []).filter(i => i.estado === 'Registrada');
  }

  protected async registrarIncapacidad(): Promise<void> {
    const falla = (m: string) => { this.iError.set(m); this.iAviso.set(''); };
    if (!this.iTipo()) return falla('Seleccione el tipo de incapacidad.');
    if (!this.iDesde() || !this.iHasta()) return falla('Indique la fecha de inicio y la fecha de fin.');
    if (this.iHasta() < this.iDesde()) return falla('La fecha de fin no puede ser anterior a la de inicio.');
    if (!this.iBoleta().trim()) return falla('La boleta es obligatoria.');
    if (this.iEsProrroga() && !this.iOrigen()) return falla('Seleccione la incapacidad de origen de la pr\u00f3rroga.');
    const alta: AltaIncapacidad = {
      tipoIncapacidadId: Number(this.iTipo()), fechaInicio: this.iDesde(), fechaFin: this.iHasta(), boleta: this.iBoleta().trim(),
    };
    if (this.iDiagnostico().trim()) alta.diagnostico = this.iDiagnostico().trim();
    if (this.iEsProrroga()) alta.incapacidadOrigenId = Number(this.iOrigen());
    await this.correrInc(async () => {
      await this.incApi.registrar(this.personaId, alta);
      for (const s of [this.iTipo, this.iDesde, this.iHasta, this.iBoleta, this.iDiagnostico, this.iOrigen]) s.set('');
      this.iEsProrroga.set(false);
    }, 'Incapacidad registrada.', 'registrar la incapacidad');
  }

  protected anularIncapacidad(i: Incapacidad, motivo: string): Promise<void> {
    return this.correrInc(async () => { await this.incApi.anular(this.personaId, i.id, motivo); this.iAnulando.set(null); }, 'Incapacidad anulada.', 'anular la incapacidad');
  }

  protected abrirAnulacion(i: Incapacidad): void {
    this.iError.set('');
    this.iAnulando.set(this.iAnulando() === i.id ? null : i.id);
  }

  /** Corre una accion de incapacidades y refresca la pestana; el error queda visible. */
  private async correrInc(accion: () => Promise<void>, aviso: string, que: string): Promise<void> {
    if (this.iEnviando()) return;
    this.iEnviando.set(true);
    this.iError.set('');
    this.iAviso.set('');
    try {
      await accion();
    } catch (e) {
      this.iError.set(mensajeAccion(e, que));
      this.iEnviando.set(false);
      return;
    }
    this.iEnviando.set(false);
    this.iAviso.set(aviso);
    await this.cargar(this.incapacidades, () => this.pedirIncapacidades(this.personaId), true);
  }

  protected nombreTipoPerm(id: number): string {
    return this.permisos().datos?.saldos.find(s => s.tipoPermisoId === id)?.nombre ?? '#' + id;
  }

  protected async solicitarPermiso(): Promise<void> {
    const r = construirAlta(this.pTipoSel(), {
      desde: this.pDesde(), hasta: this.pHasta(), fecha: this.pFecha(), horaInicio: this.pHoraInicio(),
      horaFin: this.pHoraFin(), justificacion: this.pJustificacion(),
    });
    if (!r.alta) { this.pError.set(r.error!); this.pAviso.set(''); return; }
    await this.correrPerm(async () => {
      await this.permApi.crearPersona(this.personaId, r.alta!);
      for (const s of [this.pDesde, this.pHasta, this.pFecha, this.pHoraInicio, this.pHoraFin, this.pJustificacion]) s.set('');
    }, 'Solicitud de permiso registrada.', 'solicitar el permiso');
  }

  protected cancelarPermiso(s: SolicitudPermiso): Promise<void> {
    return this.correrPerm(() => this.permApi.cancelarPersona(this.personaId, s.id).then(() => undefined), 'Solicitud cancelada.', 'cancelar el permiso');
  }

  /** Corre una accion de permisos y refresca saldos y solicitudes; el error queda visible. */
  private async correrPerm(accion: () => Promise<void>, aviso: string, que: string): Promise<void> {
    if (this.pEnviando()) return;
    this.pEnviando.set(true);
    this.pError.set('');
    this.pAviso.set('');
    try {
      await accion();
    } catch (e) {
      this.pError.set(mensajeAccion(e, que));
      this.pEnviando.set(false);
      return;
    }
    this.pEnviando.set(false);
    this.pAviso.set(aviso);
    await this.cargar(this.permisos, () => this.pedirPermisos(this.personaId), true);
  }

  protected estadoVac(e: string): { texto: string; clase: string } {
    return ESTADOS_VACACIONES[e] ?? { texto: e, clase: 'b-gris' };
  }

  protected async asignarPrograma(): Promise<void> {
    await this.correrVac(async () => {
      const v = this.programaSel();
      await this.vacConfig.asignarPrograma(this.personaId, v ? Number(v) : null);
    }, 'Programa de vacaciones actualizado.', 'configurar vacaciones');
  }

  protected async solicitarVacaciones(): Promise<void> {
    if (!this.vDias().length) { this.vError.set('Marque en el calendario al menos un d\u00eda de vacaciones.'); return; }
    await this.correrVac(async () => {
      await this.vacApi.crearSolicitudPersona(this.personaId, { dias: this.vDias() });
      this.vDias.set([]);
    }, 'Solicitud de vacaciones registrada.', 'solicitar vacaciones');
  }

  protected puedeReintegrarVac(s: SolicitudVacaciones): boolean { return s.estado === 'Aprobada' && (s.tipo ?? 'Madre') === 'Madre' && !!s.dias?.length; }

  protected abrirReintegro(s: SolicitudVacaciones): void {
    this.vReintegroError.set('');
    this.vReintegro.set(this.vReintegro()?.id === s.id ? null : s);
  }

  protected async reintegrarVac(madre: SolicitudVacaciones, dias: DiaAlta[]): Promise<void> {
    if (this.vEnviando()) return;
    this.vEnviando.set(true);
    this.vError.set('');
    this.vAviso.set('');
    this.vReintegroError.set('');
    try {
      await this.vacApi.crearReintegroPersona(this.personaId, madre.id, { dias });
    } catch (e) {
      this.vReintegroError.set(mensajeAccion(e, 'registrar el reintegro'));
      this.vEnviando.set(false);
      return;
    }
    this.vReintegro.set(null);
    this.vEnviando.set(false);
    this.vAviso.set('Reintegro registrado; queda pendiente de aprobaci\u00f3n.');
    await this.cargar(this.vacaciones, () => this.vacApi.saldoPersona(this.personaId), true);
  }

  protected aprobarVac(s: SolicitudVacaciones): Promise<void> {
    return this.correrVac(() => this.vacApi.aprobar(s.id).then(() => undefined), 'Solicitud aprobada.', 'aprobar vacaciones');
  }

  protected cancelarVac(s: SolicitudVacaciones): Promise<void> {
    return this.correrVac(() => this.vacApi.cancelar(s.id).then(() => undefined), 'Solicitud cancelada.', 'cancelar vacaciones');
  }

  protected rechazarVac(s: SolicitudVacaciones, motivo: string): Promise<void> {
    return this.correrVac(async () => { await this.vacApi.rechazar(s.id, motivo); this.vRechazo.set(null); }, 'Solicitud rechazada.', 'rechazar vacaciones');
  }

  protected abrirRechazo(s: SolicitudVacaciones): void {
    this.vError.set('');
    this.vRechazo.set(this.vRechazo() === s.id ? null : s.id);
  }

  /** Corre una accion de vacaciones y refresca el saldo; el error queda visible sin cerrar el formulario. */
  private async correrVac(accion: () => Promise<void>, aviso: string, que: string): Promise<void> {
    if (this.vEnviando()) return;
    this.vEnviando.set(true);
    this.vError.set('');
    this.vAviso.set('');
    try {
      await accion();
    } catch (e) {
      this.vError.set(mensajeAccion(e, que));
      this.vEnviando.set(false);
      return;
    }
    this.vEnviando.set(false);
    this.vAviso.set(aviso);
    await this.cargar(this.vacaciones, () => this.vacApi.saldoPersona(this.personaId), true);
  }

  private async cargar<T>(estado: ReturnType<typeof signal<Carga<T>>>, pedir: () => Promise<T>, forzar: boolean): Promise<void> {
    const actual = estado();
    if (actual.cargando || (actual.datos && !forzar)) return;
    const id = this.personaId;
    estado.set({ datos: null, cargando: true, error: '' });
    try {
      const datos = await pedir();
      if (id === this.personaId) estado.set({ datos, cargando: false, error: '' });
    } catch {
      if (id === this.personaId) estado.set({ datos: null, cargando: false, error: 'No se pudo cargar esta secci\u00f3n. Intente de nuevo.' });
    }
  }
}
