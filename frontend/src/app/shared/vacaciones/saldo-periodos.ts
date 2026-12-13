import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { SaldoVacaciones } from '@core/api/vacaciones.api';

const fmt = (iso: string | null): string => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '');

/** Desglose del saldo de vacaciones por periodo (a\u00f1o de servicio), del m\u00e1s antiguo al m\u00e1s nuevo. */
@Component({
  selector: 'g360-saldo-periodos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="card-pad row" style="gap:32px;padding:20px">
      <div><div class="muted">Reservado</div><strong id="reservado" data-saldo="reservado">{{ saldo().reservado }}</strong></div>
      <div><div class="muted">Disponible total</div><strong id="disponible" data-saldo="disponible">{{ saldo().totalDisponible }}</strong></div>
    </div>
    @if (filas().length) {
      <table class="tbl" id="periodos" style="margin:0 20px 16px;width:calc(100% - 40px)">
        <thead><tr>
          <th>A&ntilde;o de servicio</th><th>Per&iacute;odo</th><th>Devengado</th><th>Consumido</th><th>Reintegrado</th><th>Disponible</th>
        </tr></thead>
        <tbody>
          @for (p of filas(); track p.anioOrdinal) {
            <tr [attr.data-periodo]="p.anioOrdinal">
              <td>A&ntilde;o {{ p.anioOrdinal }}@if (!p.cerrado) { <span class="badge" data-proporcional> proporcional</span> }</td>
              <td class="mono">{{ p.desde }} &ndash; {{ p.hasta }}</td>
              <td>{{ p.devengado }}</td><td>{{ p.consumido }}</td><td>{{ p.reintegrado }}</td><td><strong>{{ p.disponible }}</strong></td>
            </tr>
          }
        </tbody>
      </table>
    }
  `,
})
export class SaldoPeriodosComponent {
  readonly saldo = input.required<SaldoVacaciones>();
  protected readonly filas = computed(() =>
    [...this.saldo().periodos].sort((a, b) => a.anioOrdinal - b.anioOrdinal)
      .map(p => ({ ...p, desde: fmt(p.fechaInicio), hasta: p.fechaFin ? fmt(p.fechaFin) : 'en curso' })));
}
