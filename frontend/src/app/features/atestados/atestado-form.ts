import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi, ItemCatalogo } from '@core/api/catalogos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ExpedienteAcciones, TipoAtestado } from '@core/api/expediente.api';
import { AutoservicioApi } from '@core/api/autoservicio.api';

type KindCampo = 'text' | 'area' | 'date' | 'number' | 'select' | 'check' | 'cat';
type Cat = 'niveles' | 'instituciones' | 'paises';

interface Opcion { v: string; t: string }

interface DefCampo {
  k: string;
  etiqueta: string;
  kind: KindCampo;
  /** Mensaje cuando falta; si no existe, el campo es opcional. */
  req?: string;
  opciones?: Opcion[];
  cat?: Cat;
  ayuda?: string;
}

const MODALIDADES: Opcion[] = [
  { v: 'Aprovechamiento', t: 'Aprovechamiento' }, { v: 'Participacion', t: 'Participaci\u00f3n' },
  { v: 'Asistencia', t: 'Asistencia' }, { v: 'Impartido', t: 'Impartido' },
];
const FINANCIAMIENTOS: Opcion[] = [
  { v: 'SinDeclarar', t: 'Sin declarar' }, { v: 'Propio', t: 'Propio' },
  { v: 'InstitucionPublica', t: 'Instituci\u00f3n p\u00fablica' }, { v: 'ActividadGratuita', t: 'Actividad gratuita' },
];
const ORIGENES_LICENCIATURA: Opcion[] = [
  { v: 'DerivaDelBachillerato', t: 'Deriva del bachillerato' }, { v: 'Independiente', t: 'Independiente' },
];
const TIPOS_EXPERIENCIA: Opcion[] = [
  { v: 'Profesional', t: 'Profesional' }, { v: 'Tecnica', t: 'T\u00e9cnica' }, { v: 'Docente', t: 'Docente' }, { v: 'Jefatura', t: 'De jefatura' },
];
const NIVELES_MCER: Opcion[] = ['A1', 'A2', 'B1', 'B2', 'C1', 'C2'].map(n => ({ v: n, t: n }));

/** Campos por tipo segun el spec (RF-EXP-04/06/07/08/09); coinciden con el DTO del backend. */
const CAMPOS: Record<TipoAtestado, DefCampo[]> = {
  grados: [
    { k: 'nivelAcademicoId', etiqueta: 'Nivel acad\u00e9mico', kind: 'cat', cat: 'niveles', req: 'El nivel acad\u00e9mico es obligatorio.' },
    { k: 'institucionEducativaId', etiqueta: 'Instituci\u00f3n educativa', kind: 'cat', cat: 'instituciones', req: 'La instituci\u00f3n educativa es obligatoria.' },
    { k: 'paisId', etiqueta: 'Pa\u00eds', kind: 'cat', cat: 'paises' },
    { k: 'carrera', etiqueta: 'Carrera', kind: 'text', req: 'La carrera es obligatoria.' },
    { k: 'enfasis', etiqueta: '\u00c9nfasis', kind: 'text' },
    { k: 'titulo', etiqueta: 'T\u00edtulo', kind: 'text', req: 'El t\u00edtulo es obligatorio.' },
    { k: 'fechaObtencion', etiqueta: 'Fecha de obtenci\u00f3n', kind: 'date', req: 'La fecha de obtenci\u00f3n es obligatoria.' },
    { k: 'numeroTituloRegistro', etiqueta: 'N\u00famero de t\u00edtulo o registro', kind: 'text', req: 'El n\u00famero de t\u00edtulo o registro es obligatorio.' },
    { k: 'reconocimientoEquiparacion', etiqueta: 'Reconocimiento o equiparaci\u00f3n', kind: 'text', ayuda: 'Obligatorio para t\u00edtulos de instituciones extranjeras (se adjunta como documento).' },
    { k: 'incorporacionColegio', etiqueta: 'Incorporaci\u00f3n al colegio profesional', kind: 'text' },
    { k: 'fechaReconocimiento', etiqueta: 'Fecha de reconocimiento', kind: 'date', ayuda: 'Fecha en que la instituci\u00f3n reconoci\u00f3 el grado (opcional).' },
    { k: 'origenLicenciatura', etiqueta: 'Origen de la licenciatura', kind: 'select', opciones: ORIGENES_LICENCIATURA, ayuda: 'Solo para licenciaturas (opcional).' },
  ],
  certificaciones: [
    { k: 'nombre', etiqueta: 'Nombre', kind: 'text', req: 'El nombre es obligatorio.' },
    { k: 'entidadEmisora', etiqueta: 'Entidad emisora', kind: 'text', req: 'La entidad emisora es obligatoria.' },
    { k: 'numeroCertificado', etiqueta: 'C\u00f3digo de credencial', kind: 'text' },
    { k: 'fechaEmision', etiqueta: 'Fecha de emisi\u00f3n', kind: 'date' },
    { k: 'fechaVencimiento', etiqueta: 'Fecha de vencimiento', kind: 'date' },
    { k: 'enlaceVerificacionEmisor', etiqueta: 'Enlace de verificaci\u00f3n del emisor', kind: 'text' },
  ],
  capacitaciones: [
    { k: 'nombre', etiqueta: 'Nombre', kind: 'text', req: 'El nombre es obligatorio.' },
    { k: 'entidadOrganizadora', etiqueta: 'Instituci\u00f3n', kind: 'text' },
    { k: 'modalidad', etiqueta: 'Modalidad', kind: 'select', opciones: MODALIDADES, req: 'La modalidad es obligatoria.' },
    { k: 'horas', etiqueta: 'Horas', kind: 'number', req: 'Las horas son obligatorias.', ayuda: 'Mayores que cero, con un decimal como m\u00e1ximo.' },
    { k: 'fechaInicio', etiqueta: 'Fecha de inicio', kind: 'date', req: 'La fecha de inicio es obligatoria.' },
    { k: 'fechaFin', etiqueta: 'Fecha de finalizaci\u00f3n', kind: 'date' },
    { k: 'fechaReconocimiento', etiqueta: 'Fecha de reconocimiento', kind: 'date', ayuda: 'Fecha en que la instituci\u00f3n reconoci\u00f3 el curso (opcional).' },
    { k: 'fechaVencimiento', etiqueta: 'Fecha de vencimiento', kind: 'date', ayuda: 'Solo si el curso pierde vigencia; genera alertas de renovaci\u00f3n.' },
    { k: 'areaTematica', etiqueta: '\u00c1rea tem\u00e1tica', kind: 'text' },
    { k: 'financiamiento', etiqueta: 'Origen del financiamiento', kind: 'select', opciones: FINANCIAMIENTOS },
    { k: 'certificado', etiqueta: 'Certificado', kind: 'text' },
  ],
  experiencias: [
    { k: 'empleador', etiqueta: 'Empleador', kind: 'text', req: 'El empleador es obligatorio.' },
    { k: 'puesto', etiqueta: 'Puesto', kind: 'text', req: 'El puesto es obligatorio.' },
    { k: 'tipo', etiqueta: 'Tipo de experiencia', kind: 'select', opciones: TIPOS_EXPERIENCIA, req: 'El tipo de experiencia es obligatorio.' },
    { k: 'fechaInicio', etiqueta: 'Fecha de inicio', kind: 'date', req: 'La fecha de inicio es obligatoria.' },
    { k: 'fechaFin', etiqueta: 'Fecha de finalizaci\u00f3n', kind: 'date' },
    { k: 'interna', etiqueta: 'Experiencia interna (en la instituci\u00f3n)', kind: 'check' },
    { k: 'sectorPublico', etiqueta: 'Sector p\u00fablico', kind: 'check' },
    { k: 'descripcion', etiqueta: 'Funciones', kind: 'area' },
    { k: 'constancia', etiqueta: 'Constancia', kind: 'text' },
  ],
  idiomas: [
    { k: 'nombre', etiqueta: 'Idioma', kind: 'text', req: 'El idioma es obligatorio.' },
    { k: 'nivel', etiqueta: 'Nivel (MCER)', kind: 'select', opciones: NIVELES_MCER, req: 'El nivel es obligatorio.' },
    { k: 'constancia', etiqueta: 'Constancia', kind: 'text' },
    { k: 'colegio', etiqueta: 'Colegio profesional', kind: 'text' },
    { k: 'numeroCarne', etiqueta: 'N\u00famero de carn\u00e9', kind: 'text' },
    { k: 'estadoColegiatura', etiqueta: 'Estado de colegiatura', kind: 'text' },
    { k: 'fechaVencimientoColegiatura', etiqueta: 'Vencimiento de colegiatura', kind: 'date' },
  ],
};

const FIN_ANTES = 'La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio.';

export interface EdicionAtestado { tipo: TipoAtestado; id: number; valores: Record<string, string | boolean> }

/** Registro de un atestado de la persona; nace Pendiente de verificacion. */
@Component({
  selector: 'g360-atestado-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './atestado-form.html',
})
export class AtestadoFormComponent implements OnInit {
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly catalogos = inject(CatalogosApi);
  private readonly autoApi = inject(AutoservicioApi);

  readonly personaId = input(0);
  /** Modo autoservicio: opera sobre /me/atestados (la persona ligada al usuario) en vez de /personas/{id}. */
  readonly autoservicio = input(false);
  /** Emite el estado de verificacion que devolvio el API. */
  readonly registrado = output<string>();
  /** Modo edicion (subsanacion): fija el tipo, pre-llena los valores y guarda con PUT. */
  readonly edicion = input<EdicionAtestado | null>(null);
  /** Emite al guardar una edicion. */
  readonly editado = output<void>();
  readonly cancelado = output<void>();

  protected readonly tipos: { id: TipoAtestado; texto: string }[] = [
    { id: 'grados', texto: 'Grado acad\u00e9mico' },
    { id: 'certificaciones', texto: 'Certificaci\u00f3n' },
    { id: 'capacitaciones', texto: 'Capacitaci\u00f3n' },
    { id: 'experiencias', texto: 'Experiencia laboral' },
    { id: 'idiomas', texto: 'Idioma' },
  ];

  protected readonly tipo = signal<TipoAtestado>('grados');
  protected readonly campos = computed(() => CAMPOS[this.tipo()]);
  private readonly valores = signal<Record<string, string | boolean>>({});
  protected readonly catalogo = signal<Record<Cat, ItemCatalogo[]>>({ niveles: [], instituciones: [], paises: [] });
  protected readonly errorCatalogo = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  ngOnInit(): void {
    const ed = this.edicion();
    if (ed) { this.tipo.set(ed.tipo); this.valores.set({ ...ed.valores }); }
    const poner = (c: Cat, p: Promise<ItemCatalogo[]>) =>
      p.then(items => this.catalogo.update(a => ({ ...a, [c]: items })))
        .catch(() => this.errorCatalogo.set('No se pudieron cargar los cat\u00e1logos (nivel, instituci\u00f3n, pa\u00eds). Recargue la p\u00e1gina.'));
    void poner('niveles', this.catalogos.niveles());
    void poner('instituciones', this.catalogos.instituciones());
    void poner('paises', this.catalogos.paises());
  }

  protected cambiarTipo(t: TipoAtestado): void {
    this.tipo.set(t);
    this.valores.set({});
    this.faltantes.set([]);
    this.error.set('');
    this.exito.set('');
  }

  protected texto(k: string): string { const v = this.valores()[k]; return typeof v === 'string' ? v : ''; }
  protected marca(k: string): boolean { return this.valores()[k] === true; }
  protected poner(k: string, v: unknown): void {
    this.valores.update(a => ({ ...a, [k]: typeof v === 'boolean' ? v : v === null || v === undefined ? '' : String(v) }));
  }

  /** Validaciones de la UI; el backend repite las mismas reglas (400). */
  private validar(): string[] {
    const t = this.tipo();
    const msgs: string[] = [];
    for (const c of CAMPOS[t]) if (c.req && !this.texto(c.k).trim()) msgs.push(c.req);
    const ini = this.texto('fechaInicio');
    const fin = this.texto('fechaFin');
    if ((t === 'capacitaciones' || t === 'experiencias') && ini && fin && fin < ini) msgs.push(FIN_ANTES);
    if (t === 'capacitaciones' && this.texto('horas').trim()) {
      const h = Number(this.texto('horas'));
      if (!(h > 0)) msgs.push('Las horas deben ser mayores que cero.');
      else if (Math.round(h * 10) / 10 !== h) msgs.push('Las horas admiten un decimal como m\u00e1ximo.');
    }
    if (t === 'capacitaciones') {
      const v = this.texto('fechaVencimiento');
      const r = this.texto('fechaReconocimiento');
      if (v && ini && v < ini) msgs.push('La fecha de vencimiento no puede ser anterior a la de inicio.');
      else if (v && r && v < r) msgs.push('La fecha de vencimiento no puede ser anterior a la de reconocimiento.');
    }
    if (t === 'certificaciones') {
      const e = this.texto('fechaEmision');
      const v = this.texto('fechaVencimiento');
      if (e && v && v < e) msgs.push('La fecha de vencimiento no puede ser anterior a la de emisi\u00f3n.');
    }
    return msgs;
  }

  private cuerpo(): Record<string, unknown> {
    const dto: Record<string, unknown> = {};
    for (const c of CAMPOS[this.tipo()]) {
      if (c.kind === 'check') { if (this.marca(c.k)) dto[c.k] = true; continue; }
      const v = this.texto(c.k).trim();
      if (!v) continue;
      dto[c.k] = c.kind === 'cat' || c.kind === 'number' ? Number(v) : v;
    }
    return dto;
  }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const falta = this.validar();
    this.faltantes.set(falta);
    if (falta.length) return;
    this.enviando.set(true);
    try {
      const ed = this.edicion();
      if (ed) {
        if (this.autoservicio()) await this.autoApi.editarAtestado(ed.tipo, ed.id, this.cuerpo());
        else await this.acciones.editarAtestado(this.personaId(), ed.tipo, ed.id, this.cuerpo());
        this.exito.set('Atestado actualizado.');
        this.editado.emit();
        return;
      }
      const r = this.autoservicio()
        ? await this.autoApi.registrarAtestado(this.tipo(), this.cuerpo())
        : await this.acciones.registrarAtestado(this.personaId(), this.tipo(), this.cuerpo());
      const estado = r?.estadoVerificacion ?? '';
      this.exito.set('Atestado registrado.' + (estado ? ' Estado de verificaci\u00f3n: ' + estado + '.' : ''));
      this.valores.set({});
      this.registrado.emit(estado);
    } catch (e) {
      this.error.set(mensajeAccion(e, this.edicion() ? 'editar atestados' : 'registrar atestados'));
    } finally {
      this.enviando.set(false);
    }
  }
}
