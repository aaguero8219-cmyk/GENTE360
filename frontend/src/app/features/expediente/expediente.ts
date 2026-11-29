import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { KeyValuePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import {
  Atestados, DocumentoMeta, EventoLineaTiempo, ExpedienteApi, ExpedienteResumen, Nombramiento,
} from '@core/api/expediente.api';
import { ShellService } from '@shared/layout/shell.service';
import { AtestadoFormComponent } from '@features/atestados/atestado-form';
import { CeseFormComponent } from './cese-form';
import { DocumentoCargaComponent } from './documento-carga';
import { NombramientoFormComponent } from './nombramiento-form';

type Pestana = 'resumen' | 'nombramientos' | 'atestados' | 'documentos' | 'tiempo';
type Panel = '' | 'atestado' | 'nombramiento' | 'cese' | 'documento';

const AVISOS: Record<Exclude<Panel, ''>, string> = {
  atestado: 'Atestado registrado. Queda Pendiente de verificaci\u00f3n.',
  nombramiento: 'Nombramiento registrado.',
  cese: 'Cese registrado. La persona qued\u00f3 en estado Pasivo.',
  documento: 'Documento cargado.',
};

interface FilaAtestado { clave: string; titulo: string; tipo: string; emisor: string; fecha: string; estado: string }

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

const CONDICIONES: Record<string, string> = { PlazoFijo: 'Plazo fijo' };

/** Expediente 360 de una persona: cabecera y pestanas cargadas bajo demanda. */
@Component({
  selector: 'g360-expediente',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [KeyValuePipe, AtestadoFormComponent, CeseFormComponent, DocumentoCargaComponent, NombramientoFormComponent],
  templateUrl: './expediente.html',
})
export class ExpedienteComponent implements OnInit {
  private readonly api = inject(ExpedienteApi);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);
  private readonly destruido = inject(DestroyRef);
  private personaId = NaN;

  protected readonly pestanas: { id: Pestana; texto: string }[] = [
    { id: 'resumen', texto: 'Resumen 360' },
    { id: 'nombramientos', texto: 'Nombramientos' },
    { id: 'atestados', texto: 'Atestados' },
    { id: 'documentos', texto: 'Documentos' },
    { id: 'tiempo', texto: 'L\u00ednea de tiempo' },
  ];

  protected readonly activa = signal<Pestana>('resumen');
  protected readonly panel = signal<Panel>('');
  protected readonly aviso = signal('');
  protected readonly idPersona = signal(0);
  protected readonly resumen = signal<Carga<ExpedienteResumen>>({ datos: null, cargando: true, error: '' });
  protected readonly nombramientos = signal<Carga<Nombramiento[]>>(vacio());
  protected readonly atestados = signal<Carga<Atestados>>(vacio());
  protected readonly documentos = signal<Carga<DocumentoMeta[]>>(vacio());
  protected readonly tiempo = signal<Carga<EventoLineaTiempo[]>>(vacio());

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
    return [
      ...a.grados.map(x => ({ clave: 'g' + x.id, titulo: x.titulo, tipo: 'Grado', emisor: x.carrera, fecha: this.fecha(x.fechaObtencion), estado: x.estadoVerificacion })),
      ...a.certificaciones.map(x => ({ clave: 'c' + x.id, titulo: x.nombre, tipo: 'Certificaci\u00f3n', emisor: x.entidadEmisora, fecha: this.fecha(x.fechaEmision) + (x.fechaVencimiento ? ' \u00b7 vence ' + this.fecha(x.fechaVencimiento) : ''), estado: x.estadoVerificacion })),
      ...a.capacitaciones.map(x => ({ clave: 'k' + x.id, titulo: x.nombre, tipo: 'Capacitaci\u00f3n', emisor: x.entidadOrganizadora ?? '\u2014', fecha: this.fecha(x.fechaInicio) + ' \u00b7 ' + x.horas + ' h', estado: x.estadoVerificacion })),
      ...a.experiencias.map(x => ({ clave: 'e' + x.id, titulo: x.puesto, tipo: 'Experiencia', emisor: x.empleador, fecha: this.fecha(x.fechaInicio) + ' \u2014 ' + (x.fechaFin ? this.fecha(x.fechaFin) : 'actual'), estado: x.estadoVerificacion })),
      ...a.idiomas.map(x => ({ clave: 'i' + x.id, titulo: x.nombre + ' (' + x.nivel + ')', tipo: 'Idioma', emisor: '\u2014', fecha: '\u2014', estado: x.estadoVerificacion })),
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
    this.aviso.set('');
    this.activa.set('resumen');
    this.nombramientos.set(vacio());
    this.atestados.set(vacio());
    this.documentos.set(vacio());
    this.tiempo.set(vacio());
    void this.cargarResumen();
  }

  protected elegir(p: Pestana): void {
    this.activa.set(p);
    this.panel.set('');
    this.aviso.set('');
    void this.cargarPestana(p);
  }

  protected abrirPanel(p: Panel): void {
    this.aviso.set('');
    this.panel.set(this.panel() === p ? '' : p);
  }

  /** Tras una escritura exitosa: cierra el panel, avisa y refresca resumen y la pestana afectada. */
  protected alHecho(p: Exclude<Panel, ''>): void {
    this.panel.set('');
    this.aviso.set(AVISOS[p]);
    void this.cargarResumen(true);
    const pestana: Pestana = p === 'atestado' ? 'atestados' : p === 'documento' ? 'documentos' : 'nombramientos';
    // Las demas pestanas se vuelven a pedir al abrirlas (resumen y linea de tiempo cambian con cualquier alta).
    if (pestana !== 'nombramientos') this.nombramientos.set(vacio());
    if (pestana !== 'atestados') this.atestados.set(vacio());
    if (pestana !== 'documentos') this.documentos.set(vacio());
    this.tiempo.set(vacio());
    void this.cargarPestana(pestana, true);
  }

  protected reintentar(): void {
    if (this.activa() === 'resumen') void this.cargarResumen();
    else void this.cargarPestana(this.activa(), true);
  }

  protected antiguedadTexto(): string {
    const a = this.resumen().datos?.antiguedad;
    return a ? `${a.anios} a \u00b7 ${a.meses} m \u00b7 ${a.semanas * 7 + a.dias} d` : '';
  }

  protected condicion(c: string): string { return CONDICIONES[c] ?? c; }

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
      case 'tiempo': return this.cargar(this.tiempo, () => this.api.lineaTiempo(this.personaId), forzar);
      default: return Promise.resolve();
    }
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
