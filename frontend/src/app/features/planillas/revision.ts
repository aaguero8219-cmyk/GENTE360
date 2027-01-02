import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PlanillasApi, PorRevisar } from '@core/api/planillas.api';
import { ShellService } from '@shared/layout/shell.service';
import { fechaCr, mensajePlanillas } from './cifras';

/**
 * Revision de esquemas, cuentas y creditos (planilla.revisar). La cuenta se aprueba copiandola del documento de respaldo:
 * el servidor la compara con la registrada y esta pantalla nunca la muestra completa.
 */
@Component({
  selector: 'g360-planillas-revision',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="ph">
      <div>
        <h1>Por revisar</h1>
        <div class="sub">Esquemas salariales, cuentas de pago, cr\u00e9ditos fiscales, pluses reconocidos, rebajas y lotes de rebajas que otra persona propuso</div>
      </div>
    </div>
    @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div> }
    @if (exito()) { <div class="nota n-ok" role="status" style="margin-bottom:14px">{{ exito() }}</div> }
    @for (x of items(); track x.tipo + x.id) {
      <div class="card" style="margin-bottom:12px">
        <div class="card-pad">
          <div class="row" style="justify-content:space-between;gap:12px;align-items:start">
            <div>
              <b>{{ x.tipo === 'lote_rebajos' ? 'Archivo ' + x.persona : x.persona }}</b>
              <div>{{ titulo(x) }}: {{ x.detalle }}</div>
              <div class="muted" style="font-size:12.5px">@if (x.tipo === 'lote_rebajos') { Cargado el {{ fecha(x.vigenteDesde) }} \u00b7 <a [routerLink]="['/planillas/rebajos/lotes']" [queryParams]="{ lote: x.id }">Ver el detalle y los errores</a> } @else { Respaldo: {{ x.respaldo }}@if (x.tipo !== 'cuenta') { \u00b7 Rige desde {{ fecha(x.vigenteDesde) }} }@if (x.tipo === 'rebajo') { \u00b7 <a [routerLink]="['/planillas/personas', x.personaId, 'rebajos']">Ver monto, beneficiario y rebajas de la persona</a> } }</div>
              @for (a of x.alertas; track a) { <div class="nota n-av" style="margin-top:8px">{{ a }}</div> }
            </div>
            @if (x.impedimento) {
              <span class="muted" style="max-width:320px">{{ x.impedimento }}</span>
            } @else if (abierto() !== x) {
              <div class="row" style="gap:8px">
                <button type="button" class="btn btn-ghost" [attr.aria-label]="'Aprobar ' + titulo(x).toLowerCase() + ' de ' + x.persona" [disabled]="enviando()" (click)="aprobar(x)"><span>Aprobar</span></button>
                <button type="button" class="btn btn-ghost" [attr.aria-label]="'Rechazar ' + titulo(x).toLowerCase() + ' de ' + x.persona" [disabled]="enviando()" (click)="abrir(x, 'rechazar')"><span>Rechazar</span></button>
              </div>
            }
          </div>
          @if (abierto() === x) {
            <form style="margin-top:12px" (submit)="$event.preventDefault(); confirmar(x)" novalidate>
              <div class="campo" style="max-width:520px">
                <label for="rv-texto">{{ modo() === 'aprobar' ? 'Cuenta IBAN, copiada del documento de respaldo' : 'Motivo del rechazo (lo ver\u00e1 la persona)' }}</label>
                <input id="rv-texto" name="rv-texto" class="inp" autocomplete="off" [attr.maxlength]="modo() === 'aprobar' ? 40 : 500" [ngModel]="texto()" (ngModelChange)="texto.set($event)">
              </div>
              @if (errorForm()) { <div class="nota n-er" role="alert" style="margin-bottom:12px">{{ errorForm() }}</div> }
              <div class="row" style="gap:10px">
                <button type="submit" class="btn" [disabled]="enviando()"><span>{{ modo() === 'aprobar' ? 'Confirmar cuenta' : 'Confirmar rechazo' }}</span></button>
                <button type="button" class="btn btn-sec" (click)="abierto.set(null)"><span>Cancelar</span></button>
              </div>
            </form>
          }
        </div>
      </div>
    } @empty {
      <div class="muted" role="status">{{ cargando() ? 'Cargando\u2026' : 'No hay solicitudes por revisar.' }}</div>
    }
  `,
})
export class RevisionPlanillaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<PorRevisar[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly abierto = signal<PorRevisar | null>(null);
  protected readonly modo = signal<'aprobar' | 'rechazar'>('rechazar');
  protected readonly texto = signal('');
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);
  protected readonly fecha = fechaCr;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Por revisar']);
    void this.cargar();
  }

  protected titulo(x: PorRevisar): string {
    switch (x.tipo) {
      case 'perfil': return 'Esquema salarial';
      case 'cuenta': return 'Cuenta de pago';
      case 'componente': return 'Plus reconocido';
      case 'rebajo': return 'Rebaja';
      case 'lote_rebajos': return 'Lote de rebajas';
      default: return 'Cr\u00e9dito fiscal';
    }
  }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.porRevisar());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las solicitudes por revisar'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected abrir(x: PorRevisar, modo: 'aprobar' | 'rechazar'): void {
    this.abierto.set(x);
    this.modo.set(modo);
    this.texto.set('');
    this.errorForm.set('');
    this.exito.set('');
  }

  protected aprobar(x: PorRevisar): void {
    if (x.tipo === 'cuenta') this.abrir(x, 'aprobar');
    else void this.enviar(x, () => this.api.aprobarInsumo(x, null), 'aprobada', this.error);
  }

  protected confirmar(x: PorRevisar): void {
    const t = this.texto().trim();
    if (!t) {
      this.errorForm.set(this.modo() === 'aprobar' ? 'Escriba la cuenta que aparece en el documento.' : 'Indique el motivo.');
      return;
    }
    const aprobar = this.modo() === 'aprobar';
    void this.enviar(x, () => (aprobar ? this.api.aprobarInsumo(x, t) : this.api.rechazarInsumo(x, t)), aprobar ? 'aprobada' : 'rechazada', this.errorForm);
  }

  private async enviar(x: PorRevisar, accion: () => Promise<void>, resultado: string, destino: { set(v: string): void }): Promise<void> {
    this.error.set('');
    this.errorForm.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await accion();
      this.exito.set(x.tipo === 'lote_rebajos' ? `Lote de rebajas ${x.persona}: ${resultado.replace('aprobada', 'aprobado').replace('rechazada', 'rechazado')} completo.` : `${this.titulo(x)} de ${x.persona}: solicitud ${resultado}.`);
      this.abierto.set(null);
      await this.cargar();
    } catch (e) {
      destino.set(mensajePlanillas(e, 'resolver la solicitud'));
    } finally {
      this.enviando.set(false);
    }
  }
}
