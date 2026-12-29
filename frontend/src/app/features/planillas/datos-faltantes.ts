import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DatoFaltante, PlanillasApi } from '@core/api/planillas.api';
import { ShellService } from '@shared/layout/shell.service';
import { mensajePlanillas } from './cifras';

/**
 * Datos faltantes o inconsistentes de la planilla, agrupados por severidad: primero los que bloquean el calculo y despues
 * las alertas. Los datos de una persona enlazan a su detalle; los de la institucion no. El mensaje nunca lleva montos.
 */
@Component({
  selector: 'g360-planillas-datos-faltantes',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  templateUrl: './datos-faltantes.html',
})
export class DatosFaltantesComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<DatoFaltante[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  protected readonly bloquean = computed(() => this.items().filter((d) => d.severidad === 'Bloquea'));
  protected readonly alertas = computed(() => this.items().filter((d) => d.severidad !== 'Bloquea'));
  /** Bloquean primero, sin importar el orden en que llegan. */
  protected readonly grupos = computed(() => [
    { titulo: 'Bloquean el c\u00e1lculo', clase: 'b-er', texto: 'Bloquea', lista: this.bloquean() },
    { titulo: 'Alertas', clase: 'b-av', texto: 'Alerta', lista: this.alertas() },
  ].filter((g) => g.lista.length > 0));

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Datos faltantes']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.datosFaltantes());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver los datos faltantes'));
    } finally {
      this.cargando.set(false);
    }
  }
}
