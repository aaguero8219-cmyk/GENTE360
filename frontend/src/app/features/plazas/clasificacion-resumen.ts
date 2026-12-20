import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { CategoriaSalarial, ClaseClasificacion, ClasificacionApi, Especialidad } from '@core/api/clasificacion.api';
import { ClasificacionPlaza } from '@core/api/plazas.api';

/** Muestra (solo lectura) la clasificacion de una plaza por codigo y nombre; no pinta filas vacias. */
@Component({
  selector: 'g360-clasificacion-resumen',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (filas().length) {
      <div data-seccion="clasificacion" style="display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px">
        @for (f of filas(); track f.etiqueta) {
          <div><div class="muted">{{ f.etiqueta }}</div><div class="strong">{{ f.valor }}</div></div>
        }
      </div>
    }
  `,
})
export class ClasificacionResumenComponent {
  private readonly api = inject(ClasificacionApi);

  readonly clasificacion = input<ClasificacionPlaza | null>(null);

  private readonly clases = signal<ClaseClasificacion[]>([]);
  private readonly especialidades = signal<Especialidad[]>([]);
  private readonly categorias = signal<CategoriaSalarial[]>([]);
  private cargado = false;

  protected readonly filas = computed(() => {
    const c = this.clasificacion();
    if (!c) return [];
    const r: { etiqueta: string; valor: string }[] = [];
    const cl = this.clases().find(x => x.id === c.claseDePuestoId);
    const es = this.especialidades().find(x => x.id === c.especialidadId);
    const ca = this.categorias().find(x => x.id === c.categoriaSalarialId);
    if (c.claseDePuestoId != null) r.push({ etiqueta: 'Clase de puesto', valor: cl ? `${cl.codigo} \u2014 ${cl.nombre}` : `#${c.claseDePuestoId}` });
    if (c.especialidadId != null) r.push({ etiqueta: 'Especialidad', valor: es ? `${es.codigo} \u2014 ${es.nombre}` : `#${c.especialidadId}` });
    if (c.categoriaSalarialId != null) r.push({ etiqueta: 'Categor\u00eda (cat\u00e1logo)', valor: ca ? ca.codigoCategoria : `#${c.categoriaSalarialId}` });
    const pres: [string, string | null | undefined][] = [
      ['Programa', c.programa], ['Subprograma', c.subprograma], ['Actividad', c.actividad], ['Subpartida', c.subpartida],
      ['Fuente de financiamiento', c.fuenteFinanciamiento],
    ];
    for (const [e, v] of pres) if (v) r.push({ etiqueta: e, valor: v });
    return r;
  });

  constructor() {
    effect(() => {
      const c = this.clasificacion();
      if (this.cargado || !c || (c.claseDePuestoId == null && c.especialidadId == null && c.categoriaSalarialId == null)) return;
      this.cargado = true;
      void this.cargar();
    });
  }

  private async cargar(): Promise<void> {
    try {
      const [c, e, k] = await Promise.all([this.api.clases(), this.api.especialidades(), this.api.categorias()]);
      this.clases.set(c);
      this.especialidades.set(e);
      this.categorias.set(k);
    } catch { /* se muestran los codigos presupuestarios y el id si el catalogo no responde */ }
  }
}
