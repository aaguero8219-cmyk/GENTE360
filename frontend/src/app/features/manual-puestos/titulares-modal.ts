import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { ModalFocoDirective } from './modal-foco.directive';
import { ManualPuestosApi, TitularHistorial } from './manual-puestos.service';
import { mensajeEstructura } from './mensaje-estructura';

/** Historial de titulares de un puesto (solo lectura). La pantalla de acciones de personal no abre una solicitud por id: se muestra su numero. */
@Component({
  selector: 'g360-titulares-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ModalFocoDirective],
  template: `
    <div class="mp-fondo" g360ModalFoco (keydown.escape)="cerrar.emit()">
      <div class="mp-caja" role="dialog" aria-modal="true" aria-labelledby="tit-titulo">
        <h3 id="tit-titulo">Historial de titulares &middot; {{ puesto() }}</h3>
        @if (error()) { <div class="nota n-er" role="alert">{{ error() }}</div> }
        @if (cargando()) { <div class="muted" role="status">Cargando&hellip;</div> }
        @else if (!error()) {
          @if (filas().length === 0) { <div class="muted">Este puesto no tiene nombramientos registrados.</div> }
          @else {
            <table class="tbl">
              <thead><tr><th>Titular</th><th>Desde</th><th>Hasta</th><th>AP</th><th>Sustituci&oacute;n</th><th>Movimiento</th><th>Observaci&oacute;n</th></tr></thead>
              <tbody>
                @for (t of filas(); track t.nombramientoId) {
                  <tr>
                    <td>{{ t.persona.nombre }}<div class="muted">{{ t.condicion }}</div></td>
                    <td>{{ t.desde }}</td><td>{{ t.hasta ?? 'Vigente' }}</td>
                    <td>{{ t.numeroAccionPersonal ?? '' }}@if (t.solicitudId !== null) { <div class="muted">Solicitud #{{ t.solicitudId }}</div> }</td>
                    <td>{{ t.sustitucion ? 'S\u00ed' : 'No' }}</td>
                    <td>{{ t.tipoMovimiento ?? '' }}</td><td>{{ t.observacion ?? '' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        }
        <div class="mp-acc"><button type="button" class="btn btn-sec" (click)="cerrar.emit()"><span>Cerrar</span></button></div>
      </div>
    </div>
  `,
})
export class TitularesModalComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  readonly plazaId = input.required<number>();
  readonly puesto = input.required<string>();
  readonly cerrar = output<void>();
  protected readonly filas = signal<TitularHistorial[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.api.titulares(this.plazaId()).then(
      (t) => { this.filas.set(t); this.cargando.set(false); },
      (e) => { this.error.set(mensajeEstructura(e, 'ver el historial de titulares')); this.cargando.set(false); },
    );
  }
}
