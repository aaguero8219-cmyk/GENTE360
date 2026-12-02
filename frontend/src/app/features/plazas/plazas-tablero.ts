import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { PlazaDotacionUnidad, PlazasApi } from '@core/api/plazas.api';
import { ShellService } from '@shared/layout/shell.service';

/** Tablero de dotacion de plazas presupuestadas: KPIs institucionales y detalle por unidad. */
@Component({
  selector: 'g360-plazas-tablero',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plazas-tablero.html',
})
export class PlazasTableroComponent implements OnInit {
  private readonly api = inject(PlazasApi);
  private readonly shell = inject(ShellService);

  protected readonly filas = signal<PlazaDotacionUnidad[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  protected readonly totales = computed(() => {
    const f = this.filas();
    const suma = (k: 'plazas' | 'ocupadas' | 'vacantes' | 'congeladas' | 'montoAutorizado' | 'montoOcupado') =>
      f.reduce((a, x) => a + x[k], 0);
    return {
      plazas: suma('plazas'), ocupadas: suma('ocupadas'), vacantes: suma('vacantes'), congeladas: suma('congeladas'),
      montoAutorizado: suma('montoAutorizado'), montoOcupado: suma('montoOcupado'),
    };
  });

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Plazas']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.filas.set(await this.api.dotacion());
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver las plazas'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async descargarCsv(): Promise<void> {
    this.error.set('');
    try {
      await this.api.descargarDotacionCsv();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'descargar la dotaci\u00f3n'));
    }
  }
}
