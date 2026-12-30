import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Autorizacion } from '@core/auth/autorizacion';
import { AusenciaModalComponent } from './ausencia-modal';
import { EstadoPuesto, EstructuraClase, ManualPuestosApi, PuestoFila } from './manual-puestos.service';
import { diaSiguienteIso, mensajeEstructura } from './mensaje-estructura';
import { ResolucionModalComponent } from './resolucion-modal';
import { TitularesModalComponent } from './titulares-modal';

export const TEXTO_ESTADO: Record<EstadoPuesto, string> = {
  VacanteEnPropiedad: 'Vacante en propiedad', VacanteInterina: 'Vacante interina', Propiedad: 'Propiedad', Interino: 'Interino',
};

type Dialogo =
  | { tipo: 'titulares' | 'historial-res' | 'editar-res' | 'ausencia'; fila: PuestoFila }
  | { tipo: 'reintegro'; fila: PuestoFila; ausenciaId: number; desde: string };

/** Pestana "Estructura organizacional": puestos (plazas) de la clase con estado, titular, resolucion legal e historiales. */
@Component({
  selector: 'g360-estructura-organizacional',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, AusenciaModalComponent, ResolucionModalComponent, TitularesModalComponent],
  templateUrl: './estructura-organizacional.html',
  styles: [`.acc{display:flex;flex-wrap:wrap;gap:6px}.sec{display:block;font-size:12px}`],
})
export class EstructuraOrganizacionalComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly claseId = input.required<number>();

  protected readonly datos = signal<EstructuraClase | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly dialogo = signal<Dialogo | null>(null);
  protected readonly puedePluses = computed(() => this.auth.tienePermiso('manual-puestos.gestionar'));
  protected readonly puedeAusencia = computed(() => this.auth.tienePermiso('plazas.gestionar'));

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
      const d = await this.api.estructura(id);
      if (t === this.token) this.datos.set(d);
    } catch (e) {
      if (t === this.token) { this.datos.set(null); this.error.set(mensajeEstructura(e, 'ver la estructura organizacional')); }
    } finally {
      if (t === this.token) this.cargando.set(false);
    }
  }

  protected estado(f: PuestoFila): string { return TEXTO_ESTADO[f.estado]; }
  protected abrir(d: Dialogo): void { this.dialogo.set(d); }
  protected cerrar(): void { this.dialogo.set(null); }
  protected guardado(): void { this.dialogo.set(null); void this.cargar(this.claseId()); }
  protected plazaDe(d: Dialogo): number { return d.fila.plazaId; }
  protected ausenciaDe(d: Dialogo): number | null { return d.tipo === 'reintegro' ? d.ausenciaId : null; }
  protected desdeDe(d: Dialogo): string | null { return d.tipo === 'reintegro' ? d.desde : null; }
  /** Dia de regreso programado: el API guarda en hasta el ultimo dia ausente. */
  protected regreso(hasta: string): string { return diaSiguienteIso(hasta); }
}
