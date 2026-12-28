import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ModalFocoDirective } from './modal-foco.directive';
import { ManualPuestosApi } from './manual-puestos.service';
import { hoyIso, mensajeEstructura } from './mensaje-estructura';

/** Registro de la ausencia del propietario o reintegro (cierre de la ausencia activa). Muestra el 409 del API tal cual. */
@Component({
  selector: 'g360-ausencia-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ModalFocoDirective],
  template: `
    <div class="mp-fondo" g360ModalFoco (keydown.escape)="cerrar.emit()">
      <form class="mp-caja" role="dialog" aria-modal="true" aria-labelledby="aus-titulo" (submit)="$event.preventDefault(); guardar()" novalidate>
        <h3 id="aus-titulo">{{ ausenciaId() === null ? 'Registrar ausencia' : 'Registrar reintegro' }} &middot; {{ puesto() }}</h3>
        @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:12px">{{ error() }}</div> }
        <div class="campo">
          <label for="aus-fecha">{{ ausenciaId() === null ? 'Desde' : 'Fecha de reintegro' }}</label>
          <input class="inp" id="aus-fecha" type="date" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" name="fecha">
        </div>
        @if (ausenciaId() === null) {
          <div class="campo">
            <label for="aus-motivo">Motivo</label>
            <input class="inp" id="aus-motivo" maxlength="200" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)" name="motivo">
          </div>
          <div class="campo">
            <label for="aus-obs">Observaci&oacute;n <span class="muted">(opcional)</span></label>
            <textarea class="inp" rows="2" id="aus-obs" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)" name="obs"></textarea>
          </div>
        }
        <div class="mp-acc">
          <button type="button" class="btn btn-sec" (click)="cerrar.emit()"><span>Cancelar</span></button>
          <button type="submit" class="btn" [disabled]="enviando()"><span>Guardar</span></button>
        </div>
      </form>
    </div>
  `,
})
export class AusenciaModalComponent {
  private readonly api = inject(ManualPuestosApi);
  readonly plazaId = input.required<number>();
  readonly puesto = input.required<string>();
  /** null = registrar ausencia; con id = reintegro de esa ausencia. */
  readonly ausenciaId = input<number | null>(null);
  readonly cerrar = output<void>();
  readonly guardado = output<void>();

  protected readonly fecha = signal(hoyIso());
  protected readonly motivo = signal('');
  protected readonly observacion = signal('');
  protected readonly enviando = signal(false);
  protected readonly error = signal('');

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    const id = this.ausenciaId();
    if (!this.fecha()) { this.error.set('La fecha es obligatoria.'); return; }
    if (id === null && !this.motivo().trim()) { this.error.set('El motivo es obligatorio.'); return; }
    this.enviando.set(true);
    this.error.set('');
    try {
      if (id === null) await this.api.registrarAusencia(this.plazaId(), { desde: this.fecha(), motivo: this.motivo().trim(), observacion: this.observacion().trim() || null });
      else await this.api.reintegrar(this.plazaId(), id, this.fecha());
      this.guardado.emit();
    } catch (e) {
      this.error.set(mensajeEstructura(e, id === null ? 'registrar la ausencia' : 'registrar el reintegro'));
    } finally {
      this.enviando.set(false);
    }
  }
}
