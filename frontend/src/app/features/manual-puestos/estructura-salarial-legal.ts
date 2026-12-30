import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Autorizacion } from '@core/auth/autorizacion';
import { EstadoPlusPuesto, EstructuraSalarialClase, ManualPuestosApi, PlusMonto, PuestoSalarial } from './manual-puestos.service';
import { mensajeEstructura } from './mensaje-estructura';
import { ValoresPlusModalComponent } from './valores-plus-modal';

export const TEXTO_ESTADO_PLUS: Record<EstadoPlusPuesto, string> = {
  Calculado: 'Calculado', SinValores: 'Sin valores', SinEscala: 'Sin escala aprobada', SegunPersona: 'Seg\u00fan la persona',
  SegunCarrera: 'Seg\u00fan carrera profesional', NoAplicaSalarioGlobal: 'No aplica (salario global)', SoloInformativo: 'Solo informativo',
};

const TEXTO_BASE: Record<string, string> = { SinCategoria: 'Puesto sin categor\u00eda salarial', SinEscala: 'Sin escala aprobada' };

/** Pestana "Estructura salarial legal": base, pluses con su monto y total fijo de cada puesto de la clase. */
@Component({
  selector: 'g360-estructura-salarial-legal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ValoresPlusModalComponent],
  templateUrl: './estructura-salarial-legal.html',
})
export class EstructuraSalarialLegalComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly claseId = input.required<number>();

  protected readonly datos = signal<EstructuraSalarialClase | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly abiertos = signal<number[]>([]);
  protected readonly dialogo = signal<{ plazaId: number; plusId: number; puesto: string } | null>(null);
  protected readonly puedeConfigurar = computed(() => this.auth.tienePermiso('planilla.configurar'));

  constructor() {
    effect(() => {
      const id = this.claseId();
      untracked(() => void this.cargar(id));
    });
  }

  private token = 0;

  private async cargar(id: number): Promise<void> {
    const t = ++this.token;
    this.cargando.set(true);
    this.error.set('');
    try {
      const d = await this.api.estructuraSalarial(id);
      if (t === this.token) this.datos.set(d);
    } catch (e) {
      if (t === this.token) { this.datos.set(null); this.error.set(mensajeEstructura(e, 'ver la estructura salarial legal')); }
    } finally {
      if (t === this.token) this.cargando.set(false);
    }
  }

  protected abierto(p: PuestoSalarial): boolean { return this.abiertos().includes(p.plazaId); }
  protected alternar(p: PuestoSalarial): void {
    this.abiertos.update((a) => (a.includes(p.plazaId) ? a.filter((x) => x !== p.plazaId) : [...a, p.plazaId]));
  }
  protected textoBase(p: PuestoSalarial): string { return TEXTO_BASE[p.estadoBase ?? ''] ?? ''; }
  protected estado(p: PlusMonto): string { return p.estado ? TEXTO_ESTADO_PLUS[p.estado] : ''; }
  protected puedeValores(p: PlusMonto): boolean { return !!this.datos()?.veMontos && this.puedeConfigurar() && p.estado !== 'SegunCarrera'; }
  protected abrir(f: PuestoSalarial, p: PlusMonto): void { this.dialogo.set({ plazaId: f.plazaId, plusId: p.plusId, puesto: f.puesto }); }
  protected cerrar(): void { this.dialogo.set(null); }
  protected guardado(): void { this.dialogo.set(null); void this.cargar(this.claseId()); }
}
