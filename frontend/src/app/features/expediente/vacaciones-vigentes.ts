import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Periodos, fechaCorta } from '@core/api/periodos.api';

/** Periodos de vacaciones vigentes: el que esta en curso y los que aun tienen dias por disfrutar. */
@Component({
  selector: 'g360-vacaciones-vigentes',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="card" style="margin-bottom:16px" data-vigentes>
      <div class="card-h"><h3>Per&iacute;odos de vacaciones vigentes</h3>
        @if (datos().tienePrograma) { <span class="badge b-in">{{ datos().totalDisponible }} d&iacute;as disponibles</span> }
      </div>
      @if (!datos().tienePrograma) {
        <div class="card-pad muted">La persona no tiene un programa de vacaciones asignado.</div>
      } @else {
        <div style="overflow-x:auto">
          <table class="tbl">
            <thead><tr><th>A&ntilde;o de servicio</th><th>Per&iacute;odo</th><th>Devengado</th><th>Consumido</th><th>Disponible</th><th>Estado</th></tr></thead>
            <tbody>
              @for (p of filas(); track p.anioOrdinal) {
                <tr [attr.data-periodo-vac]="p.anioOrdinal">
                  <td>A&ntilde;o {{ p.anioOrdinal }}</td>
                  <td class="mono">{{ fecha(p.fechaInicio) }} &ndash; {{ p.fechaFin ? fecha(p.fechaFin) : 'en curso' }}</td>
                  <td>{{ p.devengado }}</td><td>{{ p.consumido - p.reintegrado }}</td><td><b>{{ p.disponible }}</b></td>
                  <td><span [class]="'badge ' + (p.disponible < 0 ? 'b-er' : p.cerrado ? 'b-ok' : 'b-in')">{{ p.disponible < 0 ? 'En negativo' : p.cerrado ? 'Por disfrutar' : 'En curso' }}</span></td>
                </tr>
              } @empty { <tr><td colspan="6" class="muted">Sin per&iacute;odos vigentes.</td></tr> }
            </tbody>
          </table>
        </div>
        @if (datos().agotados.length; as n) {
          <div class="card-pad muted">{{ n }} {{ n === 1 ? 'per\u00edodo ya disfrutado' : 'per\u00edodos ya disfrutados' }} por completo; el detalle est&aacute; en Vacaciones.</div>
        }
      }
    </div>
  `,
})
export class VacacionesVigentesComponent {
  readonly datos = input.required<Periodos['vacaciones']>();
  protected readonly filas = computed(() => [...this.datos().vigentes].sort((a, b) => a.anioOrdinal - b.anioOrdinal));
  protected readonly fecha = fechaCorta;
}
