import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { Autorizacion } from '@core/auth/autorizacion';
import { GradoAcademico, ManualEspecifico, ManualPuestosApi, PuestoFila, RequisitoEspecificoAlta, TipoRequisito } from './manual-puestos.service';
import { TEXTO_ESTADO } from './estructura-organizacional';
import { ModalFocoDirective } from './modal-foco.directive';
import { mensajeEstructura } from './mensaje-estructura';
import { LineaRequisito, TablaRequisitosComponent, nuevaClave } from './tabla-requisitos';

const TIPOS: { tipo: TipoRequisito; titulo: string }[] = [
  { tipo: 'Academico', titulo: 'Requisitos acad\u00e9micos' },
  { tipo: 'Experiencia', titulo: 'Experiencia' },
  { tipo: 'Capacitacion', titulo: 'Capacitaci\u00f3n' },
  { tipo: 'Legal', titulo: 'Requisitos legales' },
  { tipo: 'Otro', titulo: 'Otros requisitos' },
];
type Lineas = Record<TipoRequisito, LineaRequisito[]>;
const vacio = (): Lineas => ({ Academico: [], Experiencia: [], Capacitacion: [], Legal: [], Otro: [] });

/** Detalle del manual especifico de un puesto: datos en solo lectura, cinco tablas de requisitos, finalizar y reabrir. */
@Component({
  selector: 'g360-puesto-especifico-detalle',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TablaRequisitosComponent, ModalFocoDirective],
  templateUrl: './puesto-especifico-detalle.html',
})
export class PuestoEspecificoDetalleComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly fila = input.required<PuestoFila>();
  readonly editarAlAbrir = input(false);
  readonly volver = output<void>();

  protected readonly tipos = TIPOS;
  protected readonly datos = signal<ManualEspecifico | null>(null);
  protected readonly grados = signal<GradoAcademico[]>([]);
  protected readonly lineas = signal<Lineas>(vacio());
  protected readonly colegio = signal(false);
  protected readonly editando = signal(false);
  protected readonly cargando = signal(false);
  protected readonly guardando = signal(false);
  protected readonly error = signal('');
  protected readonly errores = signal<Partial<Record<TipoRequisito, string>>>({});
  protected readonly confirmando = signal<'finalizar' | 'reabrir' | null>(null);
  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('manual-puestos.gestionar'));
  protected readonly finalizado = computed(() => this.datos()?.finalizado ?? false);
  protected readonly gradosActivos = computed(() => this.grados().filter((g) => g.activo));
  protected readonly estado = computed(() => TEXTO_ESTADO[this.fila().estado]);
  protected readonly gradosFallo = signal(false);
  protected readonly aviso = signal('');
  /**
   * Texto de la accion exitosa cuya recarga fallo: lo que se ve puede estar desactualizado (lineas nuevas sin id), asi que
   * no se permite editar, finalizar ni reabrir hasta que una recarga ("Reintentar") salga bien.
   */
  protected readonly desactualizado = signal<string | null>(null);
  private token = 0;

  constructor() {
    void this.cargarGrados();
    effect(() => {
      const id = this.fila().plazaId;
      const editar = this.editarAlAbrir();
      untracked(() => void this.cargar(id, editar));
    });
  }

  /** El catalogo se pide una sola vez; si falla, el manual se ve igual (con los nombres ya guardados) pero no se edita. */
  private async cargarGrados(): Promise<void> {
    try {
      this.grados.set(await this.api.grados());
    } catch {
      this.gradosFallo.set(true);
      this.editando.set(false);
      this.aviso.set('No se pudo cargar el cat\u00e1logo de grados acad\u00e9micos: el manual se muestra solo en lectura.');
    }
  }

  /** Carga el manual. `tras` indica que viene de una accion exitosa: si la recarga falla se conservan los datos en pantalla. */
  private async cargar(plazaId: number, editar: boolean, tras?: string): Promise<void> {
    const t = ++this.token;
    this.cargando.set(true);
    this.error.set('');
    if (tras === undefined) this.datos.set(null);
    try {
      const d = await this.api.especifico(plazaId);
      if (t !== this.token) return;
      this.desactualizado.set(null);
      this.aplicar(d);
      this.editando.set(editar && this.puedeGestionar() && !d.finalizado && !this.gradosFallo());
    } catch (e) {
      if (t !== this.token) return;
      this.editando.set(false);
      if (tras !== undefined) {
        this.desactualizado.set(tras);
        this.error.set(`${tras} correctamente, pero no se pudo actualizar la vista. ${mensajeEstructura(e, 'ver el manual del puesto')}`);
      } else { this.datos.set(null); this.error.set(mensajeEstructura(e, 'ver el manual del puesto')); }
    } finally {
      if (t === this.token) this.cargando.set(false);
    }
  }

  private aplicar(d: ManualEspecifico): void {
    const l = vacio();
    for (const r of d.requisitos) {
      l[r.tipo].push({ clave: nuevaClave(), id: r.id, gradoAcademicoId: r.gradoAcademicoId, gradoAcademico: r.gradoAcademico, texto: r.texto });
    }
    this.datos.set(d);
    this.lineas.set(l);
    this.colegio.set(d.colegioProfesional);
    this.errores.set({});
  }

  /** Recarga tras una recarga fallida; conserva lo que se ve si vuelve a fallar. */
  protected reintentar(): void {
    const tras = this.desactualizado();
    if (tras !== null) void this.cargar(this.fila().plazaId, false, tras);
  }

  protected editar(): void { this.error.set(''); this.editando.set(true); }
  protected cancelar(): void { const d = this.datos(); if (d) this.aplicar(d); this.error.set(''); this.editando.set(false); }
  protected cambioTabla(tipo: TipoRequisito, nuevas: LineaRequisito[]): void { this.lineas.update((l) => ({ ...l, [tipo]: nuevas })); }
  protected marcarColegio(e: Event): void { this.colegio.set((e.target as HTMLInputElement).checked); }

  /** Problemas por tabla antes de llamar al API: texto vacio (salvo Academico) y grado obligatorio en Academico. */
  private validar(): Partial<Record<TipoRequisito, string>> {
    const out: Partial<Record<TipoRequisito, string>> = {};
    for (const { tipo } of TIPOS) {
      const ls = this.lineas()[tipo];
      if (tipo === 'Academico') {
        if (ls.some((l) => l.gradoAcademicoId === null)) out[tipo] = 'Cada l\u00ednea acad\u00e9mica debe tener un grado acad\u00e9mico.';
      } else if (ls.some((l) => l.texto.trim() === '')) {
        out[tipo] = 'Hay l\u00edneas vac\u00edas: complete o quite las l\u00edneas sin texto.';
      }
    }
    return out;
  }

  protected async guardar(): Promise<void> {
    const problemas = this.validar();
    this.errores.set(problemas);
    if (Object.keys(problemas).length) return;
    const requisitos: RequisitoEspecificoAlta[] = TIPOS.flatMap(({ tipo }) => this.lineas()[tipo].map((l) => ({
      ...(l.id !== null ? { id: l.id } : {}), tipo, gradoAcademicoId: tipo === 'Academico' ? l.gradoAcademicoId : null, texto: l.texto.trim(),
    })));
    this.guardando.set(true);
    this.error.set('');
    try {
      await this.api.guardarEspecifico(this.fila().plazaId, { colegioProfesional: this.colegio(), requisitos });
      await this.cargar(this.fila().plazaId, false, 'El manual se guard\u00f3');
    } catch (e) {
      this.error.set(mensajeEstructura(e, 'guardar el manual del puesto'));
    } finally {
      this.guardando.set(false);
    }
  }

  protected async confirmar(): Promise<void> {
    const accion = this.confirmando();
    if (!accion) return;
    this.guardando.set(true);
    try {
      if (accion === 'finalizar') await this.api.finalizarEspecifico(this.fila().plazaId);
      else await this.api.reabrirEspecifico(this.fila().plazaId);
      this.confirmando.set(null);
      await this.cargar(this.fila().plazaId, false, accion === 'finalizar' ? 'El manual se finaliz\u00f3' : 'El manual se reabri\u00f3');
    } catch (e) {
      this.confirmando.set(null);
      this.error.set(mensajeEstructura(e, accion === 'finalizar' ? 'finalizar el manual del puesto' : 'reabrir el manual del puesto'));
    } finally {
      this.guardando.set(false);
    }
  }
}
