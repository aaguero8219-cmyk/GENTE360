import { ChangeDetectionStrategy, Component, effect, inject, input, signal, untracked } from '@angular/core';
import { Autorizacion } from '@core/auth/autorizacion';
import { TEXTO_ESTADO } from './estructura-organizacional';
import { EstructuraClase, ManualPuestosApi, PuestoFila } from './manual-puestos.service';
import { mensajeEstructura } from './mensaje-estructura';
import { PuestoEspecificoDetalleComponent } from './puesto-especifico-detalle';

/** Pestana "Puestos especificos": indice de puestos de la clase; Ver detalle / Editar reemplazan el indice por el detalle del puesto. */
@Component({
  selector: 'g360-puestos-especificos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PuestoEspecificoDetalleComponent],
  templateUrl: './puestos-especificos.html',
})
export class PuestosEspecificosComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly claseId = input.required<number>();

  protected readonly datos = signal<EstructuraClase | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly seleccion = signal<{ fila: PuestoFila; editar: boolean } | null>(null);
  protected readonly puedeGestionar = () => this.auth.tienePermiso('manual-puestos.gestionar');
  private token = 0;

  constructor() {
    effect(() => {
      const id = this.claseId();
      untracked(() => { this.seleccion.set(null); void this.cargar(id); });
    });
  }

  private async cargar(id: number): Promise<void> {
    const t = ++this.token;
    this.cargando.set(true);
    this.error.set('');
    try {
      const d = await this.api.estructura(id);
      if (t === this.token) this.datos.set(d);
    } catch (e) {
      if (t === this.token) { this.datos.set(null); this.error.set(mensajeEstructura(e, 'ver los puestos de la clase')); }
    } finally {
      if (t === this.token) this.cargando.set(false);
    }
  }

  protected estado(f: PuestoFila): string { return TEXTO_ESTADO[f.estado]; }
  protected abrir(fila: PuestoFila, editar: boolean): void { this.seleccion.set({ fila, editar }); }
  /** Al volver del detalle se recarga el indice: guardar, finalizar o reabrir cambian la marca y las acciones de la fila. */
  protected volver(): void { this.seleccion.set(null); void this.cargar(this.claseId()); }
}
