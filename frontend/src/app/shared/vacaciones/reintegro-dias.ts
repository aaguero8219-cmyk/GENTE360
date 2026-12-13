import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { DiaAlta, SolicitudVacaciones } from '@core/api/vacaciones.api';

/**
 * Reintegro de dias trabajados sobre una boleta madre aprobada: lista SOLO los dias de la madre y, por dia,
 * deja devolver nada, medio dia o el dia completo sin superar lo que la madre consumio ese dia.
 * El padre hace la llamada a la API (self-service o RH) y devuelve el error en [error].
 */
@Component({
  selector: 'g360-reintegro-dias',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="card card-pad" style="margin:8px 0" (submit)="$event.preventDefault(); enviar()" novalidate>
      <div class="form-sec" style="margin-top:0">Reintegrar d&iacute;as trabajados de la boleta #{{ madre().id }}</div>
      <p class="muted" style="margin:0 0 10px">Indique cu&aacute;nto de cada d&iacute;a se trabaj&oacute;. El saldo se devuelve cuando la jefatura apruebe el reintegro.</p>
      @if (aviso()) { <div class="nota n-er" role="alert" style="margin-bottom:10px">{{ aviso() }}</div> }
      @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:10px">{{ error() }}</div> }
      <table class="tbl">
        <thead><tr><th>D&iacute;a</th><th>Tomado</th><th>Reintegrar</th></tr></thead>
        <tbody>
          @for (d of diasMadre(); track d.fecha) {
            <tr>
              <td class="mono">{{ d.fecha }}</td>
              <td>{{ d.fraccion }}</td>
              <td>
                <select [attr.data-fecha]="d.fecha" [attr.aria-label]="'Reintegrar ' + d.fecha" (change)="poner(d.fecha, $any($event.target).value)">
                  @for (o of opciones(d.fraccion); track o) { <option [value]="o" [selected]="(marcado()[d.fecha] ?? 0) === o">{{ etiqueta(o) }}</option> }
                </select>
              </td>
            </tr>
          }
        </tbody>
      </table>
      <div style="margin:8px 0">D&iacute;as a reintegrar: <strong id="total-reintegro">{{ total() }}</strong></div>
      <div class="row" style="gap:8px">
        <button type="submit" class="btn btn-mini" name="enviar-reintegro" [disabled]="enviando()"><span>{{ enviando() ? 'Enviando\u2026' : 'Solicitar reintegro' }}</span></button>
        <button type="button" class="btn btn-sec btn-mini" name="cancelar-reintegro" (click)="cancelado.emit()"><span>Cancelar</span></button>
      </div>
    </form>
  `,
})
export class ReintegroDiasComponent {
  /** Boleta madre aprobada (con sus dias). */
  readonly madre = input.required<SolicitudVacaciones>();
  readonly enviando = input(false);
  readonly error = input('');
  readonly confirmado = output<DiaAlta[]>();
  readonly cancelado = output<void>();

  protected readonly marcado = signal<Record<string, number>>({});
  protected readonly aviso = signal('');
  protected readonly diasMadre = computed(() => [...(this.madre().dias ?? [])].sort((a, b) => a.fecha.localeCompare(b.fecha)));
  protected readonly total = computed(() => Object.values(this.marcado()).reduce((s, f) => s + f, 0));

  protected opciones(consumido: number): number[] { return consumido >= 1 ? [0, 0.5, 1] : [0, 0.5]; }
  protected etiqueta(o: number): string { return o === 0 ? 'No' : o === 0.5 ? 'Medio d\u00eda' : 'D\u00eda completo'; }

  protected poner(fecha: string, valor: string): void {
    const f = Number(valor);
    this.marcado.update(m => { const n = { ...m }; if (f > 0) n[fecha] = f; else delete n[fecha]; return n; });
  }

  protected enviar(): void {
    const dias = this.diasMadre()
      .filter(d => (this.marcado()[d.fecha] ?? 0) > 0)
      .map(d => ({ fecha: d.fecha, fraccion: Math.min(this.marcado()[d.fecha], d.fraccion) }));
    if (!dias.length) { this.aviso.set('Marque al menos un d\u00eda a reintegrar.'); return; }
    this.aviso.set('');
    this.confirmado.emit(dias);
  }
}
