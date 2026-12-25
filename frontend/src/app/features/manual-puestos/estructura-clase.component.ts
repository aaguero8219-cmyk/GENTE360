import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { DescripcionAlta, DescripcionPuesto, GradoAcademico, ItemDescripcion, ManualPuestosApi, TipoItem } from './manual-puestos.service';

type CampoTexto =
  | 'proposito' | 'resultadosEsperados' | 'impactoGestion' | 'relacionesTrabajo' | 'activosEquipoMateriales'
  | 'independenciaFuncional' | 'supervisionEjercida' | 'medioAmbiente' | 'exigenciasFisicas' | 'personalACargo' | 'observacion';

interface DefCampo { k: CampoTexto; t: string; req: boolean; largo?: boolean }
interface DefSeccion { t: string; campos: DefCampo[] }
interface DefItems { tipo: TipoItem; t: string }

const TEXTOS_VACIOS: Record<CampoTexto, string> = {
  proposito: '', resultadosEsperados: '', impactoGestion: '', relacionesTrabajo: '', activosEquipoMateriales: '',
  independenciaFuncional: '', supervisionEjercida: '', medioAmbiente: '', exigenciasFisicas: '', personalACargo: '', observacion: '',
};

const SECCIONES_TEXTO: Record<string, DefSeccion> = {
  responsabilidades: { t: 'Responsabilidades', campos: [
    { k: 'proposito', t: 'Prop\u00f3sito', req: true }, { k: 'resultadosEsperados', t: 'Resultados esperados', req: true },
    { k: 'impactoGestion', t: 'Impacto de la gesti\u00f3n', req: true },
  ] },
  contexto: { t: 'Contexto funcional', campos: [
    { k: 'relacionesTrabajo', t: 'Relaciones de trabajo', req: true }, { k: 'activosEquipoMateriales', t: 'Activos, equipo y materiales', req: true },
    { k: 'independenciaFuncional', t: 'Independencia funcional', req: true }, { k: 'supervisionEjercida', t: 'Supervisi\u00f3n ejercida', req: false },
  ] },
  condiciones: { t: 'Condiciones', campos: [
    { k: 'medioAmbiente', t: 'Medio ambiente', req: true }, { k: 'exigenciasFisicas', t: 'Exigencias f\u00edsicas', req: false },
    { k: 'personalACargo', t: 'Personal a cargo', req: true },
  ] },
};

const ITEMS_COMPETENCIAS: DefItems[] = [
  { tipo: 'CompetenciaTransversal', t: 'Competencias transversales' }, { tipo: 'CompetenciaGrupo', t: 'Competencias de grupo' },
];
const ITEMS_REQUISITOS: DefItems[] = [
  { tipo: 'Experiencia', t: 'Experiencia' }, { tipo: 'Capacitacion', t: 'Capacitaci\u00f3n' }, { tipo: 'Legal', t: 'Requisitos legales' },
];
const ITEMS_OTROS: DefItems[] = [{ tipo: 'Otro', t: 'Otros' }];
const TIPOS: TipoItem[] = ['CompetenciaTransversal', 'CompetenciaGrupo', 'Experiencia', 'Capacitacion', 'Legal', 'Otro'];

/** Estados en que la descripcion puede editarse (en aprobacion/firma no). */
const EDITABLES = ['Borrador', 'Devuelto', 'Vigente'];

function itemsVacios(): Record<TipoItem, string[]> {
  return { CompetenciaTransversal: [], CompetenciaGrupo: [], Experiencia: [], Capacitacion: [], Legal: [], Otro: [] };
}

/** Pestana "Estructura de la clase del puesto": formulario de la descripcion (RQ 08-04), borrador y nueva version. */
@Component({
  selector: 'g360-estructura-clase',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './estructura-clase.component.html',
  styles: [`.fila-item{display:flex;gap:8px;align-items:center;margin-bottom:6px}.fila-item .inp{flex:1}.sub-sec{margin:14px 0 6px;font-weight:600}`],
})
export class EstructuraClaseComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly claseId = input.required<number>();

  protected readonly seccionesLista = Object.values(SECCIONES_TEXTO);
  protected readonly itemsCompetencias = ITEMS_COMPETENCIAS;
  protected readonly itemsRequisitos = ITEMS_REQUISITOS;
  protected readonly itemsOtros = ITEMS_OTROS;

  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly errores = signal<string[]>([]);
  protected readonly grados = signal<GradoAcademico[]>([]);
  protected readonly textos = signal<Record<CampoTexto, string>>({ ...TEXTOS_VACIOS });
  protected readonly gradoId = signal('');
  protected readonly poliza = signal(false);
  protected readonly items = signal<Record<TipoItem, string[]>>(itemsVacios());
  protected readonly version = signal<number | null>(null);
  protected readonly estado = signal<string | null>(null);
  protected readonly nuevaVersion = signal(false);

  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('manual-puestos.gestionar'));
  protected readonly editable = computed(() => this.puedeGestionar() && (this.estado() === null || EDITABLES.includes(this.estado()!)));
  protected readonly puedeNuevaVersion = computed(() => this.editable());
  /** Categoria derivada del grado elegido (solo lectura). */
  protected readonly categoria = computed(() => {
    const g = this.grados().find((x) => String(x.id) === this.gradoId());
    return g ? (g.tipoCategoria === 'NoProfesional' ? 'No profesional' : g.tipoCategoria) : '';
  });

  constructor() {
    effect(() => {
      const id = this.claseId();
      untracked(() => void this.cargar(id));
    });
  }

  private async cargar(id: number): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    this.exito.set('');
    this.errores.set([]);
    this.nuevaVersion.set(false);
    try {
      const [grados, d] = await Promise.all([
        this.api.grados().catch(() => [] as GradoAcademico[]),
        this.api.descripcion(id).catch((e) => {
          if (e instanceof HttpErrorResponse && e.status === 404) return null;
          throw e;
        }),
      ]);
      this.grados.set(grados.filter((g) => g.activo));
      this.aplicar(d);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la descripci\u00f3n del puesto'));
    } finally {
      this.cargando.set(false);
    }
  }

  private aplicar(d: DescripcionPuesto | null): void {
    if (!d) {
      this.textos.set({ ...TEXTOS_VACIOS });
      this.gradoId.set('');
      this.poliza.set(false);
      this.items.set(itemsVacios());
      this.version.set(null);
      this.estado.set(null);
      return;
    }
    const t = { ...TEXTOS_VACIOS };
    for (const k of Object.keys(t) as CampoTexto[]) t[k] = (d[k] as string | null) ?? '';
    this.textos.set(t);
    this.gradoId.set(d.catalogoGradoAcademicoId === null ? '' : String(d.catalogoGradoAcademicoId));
    this.poliza.set(d.polizaFidelidad);
    const it = itemsVacios();
    for (const x of [...d.items].sort((a: ItemDescripcion, b: ItemDescripcion) => a.orden - b.orden)) it[x.tipo]?.push(x.texto);
    this.items.set(it);
    this.version.set(d.version);
    this.estado.set(d.estado);
  }

  protected texto(k: CampoTexto): string { return this.textos()[k]; }
  protected poner(k: CampoTexto, v: string): void { this.textos.update((t) => ({ ...t, [k]: v })); }

  protected agregar(tipo: TipoItem): void { this.items.update((i) => ({ ...i, [tipo]: [...i[tipo], ''] })); }
  protected quitar(tipo: TipoItem, idx: number): void { this.items.update((i) => ({ ...i, [tipo]: i[tipo].filter((_, n) => n !== idx) })); }
  protected cambiarItem(tipo: TipoItem, idx: number, v: string): void {
    this.items.update((i) => ({ ...i, [tipo]: i[tipo].map((x, n) => (n === idx ? v : x)) }));
  }

  private validar(): string[] {
    const e: string[] = [];
    for (const s of Object.values(SECCIONES_TEXTO))
      for (const c of s.campos) if (c.req && !this.texto(c.k).trim()) e.push(`${c.t} es obligatorio.`);
    if (!this.gradoId()) e.push('El grado acad\u00e9mico es obligatorio.');
    for (const tipo of TIPOS) if (this.items()[tipo].some((x) => !x.trim())) e.push('Hay \u00edtems con texto vac\u00edo; compl\u00e9telos o elim\u00ednelos.');
    return [...new Set(e)];
  }

  private cuerpo(): DescripcionAlta {
    const t = this.textos();
    return {
      proposito: t.proposito, resultadosEsperados: t.resultadosEsperados, impactoGestion: t.impactoGestion, relacionesTrabajo: t.relacionesTrabajo,
      activosEquipoMateriales: t.activosEquipoMateriales, independenciaFuncional: t.independenciaFuncional, supervisionEjercida: t.supervisionEjercida,
      medioAmbiente: t.medioAmbiente, exigenciasFisicas: t.exigenciasFisicas, personalACargo: t.personalACargo, observacion: t.observacion,
      catalogoGradoAcademicoId: this.gradoId() ? Number(this.gradoId()) : null, polizaFidelidad: this.poliza(),
      items: TIPOS.flatMap((tipo) => this.items()[tipo].map((x) => ({ tipo, texto: x.trim() }))),
    };
  }

  protected async guardar(): Promise<void> {
    if (!this.editable() || this.enviando()) return;
    this.exito.set('');
    this.error.set('');
    const errs = this.validar();
    this.errores.set(errs);
    if (errs.length) return;
    this.enviando.set(true);
    try {
      if (this.nuevaVersion() && this.puedeNuevaVersion()) {
        // 1) guarda los edits en el borrador (PUT); 2) lo env\u00eda a aprobaci\u00f3n (Borrador/Devuelto -> Pendiente).
        this.aplicar(await this.api.guardar(this.claseId(), this.cuerpo()));
        this.aplicar(await this.api.nuevaVersion(this.claseId()));
        this.exito.set('Versi\u00f3n guardada y enviada a aprobaci\u00f3n.');
      } else {
        this.aplicar(await this.api.guardar(this.claseId(), this.cuerpo()));
        this.exito.set('Borrador guardado.');
      }
      this.nuevaVersion.set(false);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar la descripci\u00f3n del puesto'));
    } finally {
      this.enviando.set(false);
    }
  }
}
