import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { HorasExtraApi, ResumenHE } from '@core/api/horas-extra.api';
import { ShellService } from '@shared/layout/shell.service';

function iso(d: Date): string { return d.toISOString().slice(0, 10); }

/** Reporte de horas y costo de horas extra aprobadas, por persona y por unidad, en un rango. Exige horas-extra.ver. */
@Component({
  selector: 'g360-reporte-horas-extra',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, DecimalPipe],
  templateUrl: './reporte.html',
})
export class ReporteHorasExtraComponent implements OnInit {
  private readonly api = inject(HorasExtraApi);
  private readonly shell = inject(ShellService);

  protected readonly desde = signal(iso(new Date(new Date().getFullYear(), new Date().getMonth(), 1)));
  protected readonly hasta = signal(iso(new Date()));
  protected readonly resumen = signal<ResumenHE | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Horas extra', 'Reporte']);
  }

  protected async consultar(): Promise<void> {
    if (this.cargando()) return;
    if (!this.desde() || !this.hasta()) { this.error.set('Indique las fechas desde y hasta.'); return; }
    if (this.hasta() < this.desde()) { this.error.set('La fecha hasta no puede ser anterior a la fecha desde.'); return; }
    this.error.set('');
    this.cargando.set(true);
    try {
      this.resumen.set(await this.api.resumen(this.desde(), this.hasta()));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar el reporte de horas extra'));
    } finally {
      this.cargando.set(false);
    }
  }
}
