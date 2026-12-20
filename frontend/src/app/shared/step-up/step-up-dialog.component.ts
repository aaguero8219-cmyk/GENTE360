import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MetodoStepUp, StepUpService } from './step-up.service';

/** Dialogo de re-verificacion del aprobador (clave o TOTP). Se monta una vez en el shell. */
@Component({
  selector: 'g360-step-up-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  styles: [`
    .su-fondo{position:fixed;inset:0;background:rgba(15,23,42,.45);display:flex;align-items:center;justify-content:center;z-index:1000;padding:16px}
    .su-caja{background:#fff;border-radius:14px;max-width:420px;width:100%;padding:22px;box-shadow:0 20px 50px rgba(15,23,42,.3)}
    .su-caja h3{margin:0 0 6px}
    .su-acc{display:flex;gap:10px;justify-content:flex-end;margin-top:16px}
    .su-met{display:flex;gap:14px;margin-bottom:12px}
  `],
  template: `
    @if (sol(); as s) {
      <div class="su-fondo" (keydown.escape)="cancelar()">
        <form class="su-caja" role="dialog" aria-modal="true" aria-labelledby="su-titulo" (submit)="$event.preventDefault(); aceptar()" novalidate>
          <h3 id="su-titulo">Confirme su identidad</h3>
          <p class="muted">Para aprobar debe volver a verificarse. @if (s.puedeTotp) { Ingrese su contrase&ntilde;a o un c&oacute;digo de su aplicaci&oacute;n de autenticaci&oacute;n. } @else { Ingrese su contrase&ntilde;a. }</p>
          @if (s.error) {
            <div class="nota n-er" role="alert" style="margin-bottom:12px">{{ s.error }}</div>
          }
          @if (s.puedeTotp) {
            <div class="su-met">
              <label><input type="radio" name="su-metodo" [checked]="metodo() === 'clave'" (change)="metodo.set('clave')"> Contrase&ntilde;a</label>
              <label><input type="radio" name="su-metodo" [checked]="metodo() === 'totp'" (change)="metodo.set('totp')"> C&oacute;digo TOTP</label>
            </div>
          }
          <div class="campo">
            <label for="su-codigo">{{ etiqueta() }}</label>
            <input id="su-codigo" class="inp" name="su-codigo" autocomplete="off"
                   [type]="metodo() === 'clave' ? 'password' : 'text'"
                   [attr.inputmode]="metodo() === 'totp' ? 'numeric' : null"
                   [ngModel]="codigo()" (ngModelChange)="codigo.set($event)">
          </div>
          <div class="su-acc">
            <button type="button" class="btn btn-sec" (click)="cancelar()"><span>Cancelar</span></button>
            <button type="submit" class="btn" [disabled]="!codigo().trim()"><span>Confirmar</span></button>
          </div>
        </form>
      </div>
    }
  `,
})
export class StepUpDialogComponent {
  private readonly svc = inject(StepUpService);
  protected readonly sol = this.svc.solicitud;
  protected readonly metodo = signal<MetodoStepUp>('clave');
  protected readonly codigo = signal('');
  protected readonly etiqueta = computed(() => (this.metodo() === 'clave' ? 'Contrase\u00f1a' : 'C\u00f3digo de 6 d\u00edgitos'));

  constructor() {
    // Cada vez que se abre (o reabre tras un error) el dialogo parte limpio.
    effect(() => {
      if (this.sol()) { this.codigo.set(''); this.metodo.set('clave'); }
    });
  }

  protected aceptar(): void {
    const c = this.codigo().trim();
    if (!c) return;
    this.sol()?.resolver({ metodo: this.metodo(), codigo: c });
  }

  protected cancelar(): void { this.sol()?.resolver(null); }
}
