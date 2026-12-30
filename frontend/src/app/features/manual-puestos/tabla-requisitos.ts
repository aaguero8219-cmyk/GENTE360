import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { GradoAcademico, TipoRequisito } from './manual-puestos.service';

/** Linea local de un requisito; `clave` identifica la fila en pantalla (las nuevas no tienen `id`). */
export interface LineaRequisito { clave: number; id: number | null; gradoAcademicoId: number | null; gradoAcademico: string | null; texto: string }

let contadorClave = 0;
/** Clave unica de fila en pantalla. */
export function nuevaClave(): number { return ++contadorClave; }

/** Una de las cinco tablas de requisitos del puesto: agregar, quitar, reordenar y buscar. El orden enviado es el del arreglo completo. */
@Component({
  selector: 'g360-tabla-requisitos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [`.tr-fila{display:flex;gap:8px;align-items:center;margin-bottom:6px}.tr-fila .inp{flex:1}.tr-bar{display:flex;gap:10px;align-items:center;margin:8px 0}`],
  template: `
    <section class="card-pad" [attr.data-testid]="'tabla-' + tipo()" style="padding-left:0">
      <h3>{{ titulo() }}</h3>
      <div class="tr-bar">
        <input type="search" class="inp" style="max-width:260px" placeholder="Buscar en la tabla" [attr.aria-label]="'Buscar en ' + titulo()"
               [value]="filtro()" (input)="filtro.set($any($event.target).value)" />
        @if (editable()) { <button type="button" class="btn btn-sec" (click)="agregar()"><span>Agregar l&iacute;nea</span></button> }
      </div>
      @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:8px">{{ error() }}</div> }
      @if (lineas().length === 0) { <div class="muted">Sin l&iacute;neas.</div> }
      @for (l of visibles(); track l.clave) {
        <div class="tr-fila">
          @if (tipo() === 'Academico') {
            <select class="inp" style="max-width:240px" aria-label="Grado acad&eacute;mico" [disabled]="!editable()" (change)="cambiar(l, { gradoAcademicoId: valorGrado($event) })">
              <option value="" [selected]="l.gradoAcademicoId === null">&mdash; Grado &mdash;</option>
              @for (g of opciones(l); track g.id) { <option [value]="g.id" [selected]="g.id === l.gradoAcademicoId">{{ g.nombre }}</option> }
            </select>
          }
          <input type="text" class="inp" data-testid="texto" maxlength="1000" [attr.aria-label]="tipo() === 'Academico' ? '\u00c9nfasis' : 'Texto'"
                 [placeholder]="tipo() === 'Academico' ? '\u00c9nfasis (opcional)' : ''" [value]="l.texto" [disabled]="!editable()"
                 (input)="cambiar(l, { texto: $any($event.target).value })" />
          @if (editable()) {
            <button type="button" class="btn btn-sec" aria-label="Subir" [disabled]="filtro() !== '' || primera(l)" (click)="mover(l, -1)"><span>&uarr;</span></button>
            <button type="button" class="btn btn-sec" aria-label="Bajar" [disabled]="filtro() !== '' || ultima(l)" (click)="mover(l, 1)"><span>&darr;</span></button>
            <button type="button" class="btn btn-sec" aria-label="Quitar" (click)="quitar(l)"><span>Quitar</span></button>
          }
        </div>
      }
    </section>
  `,
})
export class TablaRequisitosComponent {
  readonly tipo = input.required<TipoRequisito>();
  readonly titulo = input.required<string>();
  readonly lineas = input.required<LineaRequisito[]>();
  readonly editable = input(false);
  /** Grados activos: lo unico que se ofrece para lineas nuevas o cambios. */
  readonly grados = input<GradoAcademico[]>([]);
  readonly error = input('');
  readonly cambio = output<LineaRequisito[]>();

  protected readonly filtro = signal('');
  protected readonly visibles = computed(() => {
    const q = this.filtro().trim().toLowerCase();
    if (!q) return this.lineas();
    return this.lineas().filter((l) => `${l.texto} ${l.gradoAcademico ?? ''}`.toLowerCase().includes(q));
  });

  /** Activos, mas el grado ya guardado de la linea aunque este inactivo (para que se vea su nombre). */
  protected opciones(l: LineaRequisito): { id: number; nombre: string }[] {
    const activos = this.grados().map((g) => ({ id: g.id, nombre: g.nombre }));
    if (l.gradoAcademicoId !== null && !activos.some((g) => g.id === l.gradoAcademicoId)) {
      activos.push({ id: l.gradoAcademicoId, nombre: l.gradoAcademico ?? `Grado #${l.gradoAcademicoId}` });
    }
    return activos;
  }

  protected valorGrado(e: Event): number | null {
    const v = (e.target as HTMLSelectElement).value;
    return v === '' ? null : Number(v);
  }

  protected primera(l: LineaRequisito): boolean { return this.lineas()[0]?.clave === l.clave; }
  protected ultima(l: LineaRequisito): boolean { return this.lineas().at(-1)?.clave === l.clave; }

  protected agregar(): void {
    this.filtro.set('');
    this.cambio.emit([...this.lineas(), { clave: nuevaClave(), id: null, gradoAcademicoId: null, gradoAcademico: null, texto: '' }]);
  }

  protected quitar(l: LineaRequisito): void { this.cambio.emit(this.lineas().filter((x) => x.clave !== l.clave)); }

  protected cambiar(l: LineaRequisito, parcial: Partial<LineaRequisito>): void {
    const grado = 'gradoAcademicoId' in parcial ? { gradoAcademico: this.grados().find((g) => g.id === parcial.gradoAcademicoId)?.nombre ?? null } : {};
    this.cambio.emit(this.lineas().map((x) => (x.clave === l.clave ? { ...x, ...parcial, ...grado } : x)));
  }

  protected mover(l: LineaRequisito, delta: number): void {
    const a = [...this.lineas()];
    const i = a.findIndex((x) => x.clave === l.clave);
    const j = i + delta;
    if (j < 0 || j >= a.length) return;
    [a[i], a[j]] = [a[j], a[i]];
    this.cambio.emit(a);
  }
}
