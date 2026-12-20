import { ChangeDetectionStrategy, Component, OnInit, computed, inject, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CategoriaSalarial, ClaseClasificacion, ClasificacionApi, Especialidad } from '@core/api/clasificacion.api';
import { ClasificacionPlaza } from '@core/api/plazas.api';

type CampoTexto = 'programa' | 'subprograma' | 'actividad' | 'subpartida' | 'fuenteFinanciamiento';

/** Seleccion clasificada de una plaza (clase, especialidad, categoria) y su codigo presupuestario. Todo opcional. */
@Component({
  selector: 'g360-clasificacion-campos',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="campo">
      <label for="cl-clase">Clase de puesto (cat&aacute;logo) <span class="muted">(opcional)</span></label>
      <select id="cl-clase" class="inp" [ngModelOptions]="{ standalone: true }"
        [ngModel]="valor().claseDePuestoId ?? null" (ngModelChange)="elegirClase($event)">
        <option [ngValue]="null">Sin clasificar</option>
        @for (c of clases(); track c.id) { <option [ngValue]="c.id">{{ c.codigo }} &mdash; {{ c.nombre }}</option> }
      </select>
    </div>
    <div class="campo">
      <label for="cl-especialidad">Especialidad <span class="muted">(opcional)</span></label>
      <select id="cl-especialidad" class="inp" [ngModelOptions]="{ standalone: true }"
        [ngModel]="valor().especialidadId ?? null" (ngModelChange)="poner('especialidadId', $event)">
        <option [ngValue]="null">Sin especialidad</option>
        @for (e of especialidadesVisibles(); track e.id) { <option [ngValue]="e.id">{{ e.codigo }} &mdash; {{ e.nombre }}</option> }
      </select>
    </div>
    <div class="campo">
      <label for="cl-categoria">Categor&iacute;a salarial (cat&aacute;logo) <span class="muted">(opcional)</span></label>
      <select id="cl-categoria" class="inp" [ngModelOptions]="{ standalone: true }"
        [ngModel]="valor().categoriaSalarialId ?? null" (ngModelChange)="poner('categoriaSalarialId', $event)">
        <option [ngValue]="null">Sin categor&iacute;a</option>
        @for (c of categorias(); track c.id) { <option [ngValue]="c.id">{{ c.codigoCategoria }}{{ c.nivelSalarial ? ' &mdash; ' + c.nivelSalarial : '' }}</option> }
      </select>
    </div>
    @for (t of textos; track t.campo) {
      <div class="campo">
        <label [for]="'cl-' + t.campo">{{ t.etiqueta }} <span class="muted">(opcional)</span></label>
        <input [id]="'cl-' + t.campo" class="inp" type="text" [ngModelOptions]="{ standalone: true }"
          [ngModel]="valor()[t.campo] ?? ''" (ngModelChange)="poner(t.campo, $event)">
      </div>
    }
  `,
})
export class ClasificacionCamposComponent implements OnInit {
  private readonly api = inject(ClasificacionApi);

  readonly valor = model<ClasificacionPlaza>({});

  protected readonly textos: { campo: CampoTexto; etiqueta: string }[] = [
    { campo: 'programa', etiqueta: 'Programa' }, { campo: 'subprograma', etiqueta: 'Subprograma' },
    { campo: 'actividad', etiqueta: 'Actividad' }, { campo: 'subpartida', etiqueta: 'Subpartida' },
    { campo: 'fuenteFinanciamiento', etiqueta: 'Fuente de financiamiento' },
  ];

  private readonly todasClases = signal<ClaseClasificacion[]>([]);
  private readonly todasEspecialidades = signal<Especialidad[]>([]);
  private readonly todasCategorias = signal<CategoriaSalarial[]>([]);

  protected readonly clases = computed(() => this.todasClases().filter(c => c.activo));
  protected readonly categorias = computed(() => this.todasCategorias().filter(c => c.activo));
  /** Solo las especialidades activas de la clase elegida (o sin clase propia); sin clase elegida, todas las activas. */
  protected readonly especialidadesVisibles = computed(() => {
    const clase = this.valor().claseDePuestoId;
    return this.todasEspecialidades().filter(e => e.activo && (clase == null || e.claseDePuestoId == null || e.claseDePuestoId === clase));
  });

  ngOnInit(): void { void this.cargar(); }

  private async cargar(): Promise<void> {
    try {
      const [c, e, k] = await Promise.all([this.api.clases(), this.api.especialidades(), this.api.categorias()]);
      this.todasClases.set(c);
      this.todasEspecialidades.set(e);
      this.todasCategorias.set(k);
    } catch { /* los catalogos son opcionales: sin ellos el formulario sigue siendo usable */ }
  }

  protected elegirClase(id: number | null): void {
    const esp = this.valor().especialidadId;
    const sigue = esp != null && this.todasEspecialidades().some(e => e.id === esp && (id == null || e.claseDePuestoId == null || e.claseDePuestoId === id));
    this.valor.set({ ...this.valor(), claseDePuestoId: id, especialidadId: sigue ? esp : null });
  }

  protected poner(campo: keyof ClasificacionPlaza, v: unknown): void {
    this.valor.set({ ...this.valor(), [campo]: v });
  }
}
