import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { FiltroMovimientos, HistorialMovimientos, Movimiento, PeriodosApi, fechaCorta } from '@core/api/periodos.api';

const SIN_FILTRO: FiltroMovimientos = { tipo: '', desde: '', hasta: '' };
const PAGINA = 50;
/** Tipos cuya falta de fecha final significa que siguen vigentes. */
const ABIERTOS = ['Nombramiento', 'AccionPersonal'];
const CLASES: Record<string, string> = {
  Aprobada: 'b-ok', Aprobado: 'b-ok', Vigente: 'b-ok', Verificado: 'b-ok', Resuelta: 'b-ok', Registrada: 'b-in', Registrado: 'b-in', Programado: 'b-in',
  Rechazada: 'b-er', Rechazado: 'b-er', Denegada: 'b-er', Solicitada: 'b-av', Pendiente: 'b-av',
};

/** Historial de movimientos con filtro por tipo y fechas; exporta a Excel o PDF lo que se esta viendo. Persona null = lo propio. */
@Component({
  selector: 'g360-movimientos-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    <div class="card card-pad" style="margin-bottom:16px">
      <div class="row wrap-f" style="gap:12px;align-items:flex-end">
        <div class="campo" style="margin:0"><label for="mv-tipo">Tipo de movimiento</label>
          <select id="mv-tipo" class="inp" [ngModel]="filtro().tipo" (ngModelChange)="filtrar({ tipo: $event })">
            <option value="">Todos ({{ total() }})</option>
            @for (c of datos()?.conteos ?? []; track c.tipo) { <option [value]="c.tipo">{{ c.texto }} ({{ c.cantidad }})</option> }
          </select></div>
        <div class="campo" style="margin:0"><label for="mv-desde">Desde</label>
          <input id="mv-desde" class="inp" type="date" [ngModel]="filtro().desde" (ngModelChange)="filtrar({ desde: $event || '' })"></div>
        <div class="campo" style="margin:0"><label for="mv-hasta">Hasta</label>
          <input id="mv-hasta" class="inp" type="date" [ngModel]="filtro().hasta" (ngModelChange)="filtrar({ hasta: $event || '' })"></div>
        @if (hayFiltro()) { <button type="button" class="btn btn-sec btn-mini" name="limpiar" (click)="filtrar(sinFiltro)"><span>Quitar filtros</span></button> }
        <div class="row" style="gap:8px;margin-left:auto">
          <button type="button" class="btn btn-sec btn-mini" name="exportar-xls" [disabled]="exportando() || !datos()" (click)="exportar('xlsx')"><span>Exportar a Excel</span></button>
          <button type="button" class="btn btn-sec btn-mini" name="exportar-pdf" [disabled]="exportando() || !datos()" (click)="exportar('pdf')"><span>Exportar a PDF</span></button>
        </div>
      </div>
      <div class="muted" style="margin-top:10px">Se exporta {{ hayFiltro() ? 'lo que muestra el filtro' : 'todo el historial' }}.</div>
    </div>
    @if (error()) {
      <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }} <button type="button" class="btn btn-sec btn-mini" (click)="cargar()">Reintentar</button></div>
    }
    @if (cargando()) { <div class="card card-pad" role="status">Cargando&hellip;</div> }
    @else if (datos(); as d) {
      <div class="card">
        <div class="card-h"><h3>Historial de movimientos</h3><span class="tag">{{ d.movimientos.length }}</span></div>
        <div style="overflow-x:auto">
          <table class="tbl">
            <thead><tr><th>Fecha</th><th>Tipo</th><th>Movimiento</th><th>Per&iacute;odo</th><th>Cantidad</th><th>Estado</th><th>Referencia</th></tr></thead>
            <tbody>
              @for (m of visibles(); track $index) {
                <tr data-movimiento>
                  <td class="mono">{{ fecha(m.fecha) }}</td>
                  <td><span class="badge b-gris">{{ m.tipoTexto }}</span></td>
                  <td><b>{{ m.descripcion }}</b>@if (m.detalle) { <div class="muted">{{ m.detalle }}</div> }</td>
                  <td class="mono">{{ periodo(m) }}</td>
                  <td>{{ m.cantidad === null ? '\u2014' : m.cantidad + ' ' + (m.unidad ?? '') }}</td>
                  <td><span [class]="'badge ' + clase(m.estado)">{{ m.estado }}</span></td>
                  <td>{{ m.referencia ?? '\u2014' }}</td>
                </tr>
              } @empty { <tr><td colspan="7" class="muted">Sin movimientos con el filtro elegido.</td></tr> }
            </tbody>
          </table>
        </div>
        @if (d.movimientos.length > limite()) {
          <div class="card-pad"><button type="button" class="btn btn-sec btn-mini" name="ver-mas" (click)="limite.set(limite() + paso)"><span>Ver m&aacute;s ({{ d.movimientos.length - limite() }})</span></button></div>
        }
      </div>
    }
  `,
})
export class MovimientosPersonaComponent {
  readonly persona = input<number | null>(null);
  private readonly api = inject(PeriodosApi);
  private pedido = 0;

  protected readonly sinFiltro = SIN_FILTRO;
  protected readonly paso = PAGINA;
  protected readonly filtro = signal<FiltroMovimientos>(SIN_FILTRO);
  protected readonly datos = signal<HistorialMovimientos | null>(null);
  protected readonly cargando = signal(false);
  protected readonly exportando = signal(false);
  protected readonly error = signal('');
  protected readonly limite = signal(PAGINA);
  protected readonly visibles = computed(() => (this.datos()?.movimientos ?? []).slice(0, this.limite()));
  protected readonly total = computed(() => (this.datos()?.conteos ?? []).reduce((s, c) => s + c.cantidad, 0));
  protected readonly hayFiltro = computed(() => Object.values(this.filtro()).some(Boolean));
  protected readonly fecha = fechaCorta;
  protected readonly clase = (e: string) => CLASES[e] ?? 'b-gris';

  constructor() {
    effect(() => { this.persona(); untracked(() => { this.filtro.set(SIN_FILTRO); this.datos.set(null); void this.cargar(); }); });
  }

  protected periodo(m: Movimiento): string {
    if (!m.desde) return '\u2014';
    return m.desde === m.hasta ? fechaCorta(m.desde) : fechaCorta(m.desde) + (m.hasta ? ' \u2013 ' + fechaCorta(m.hasta) : ABIERTOS.includes(m.tipo) ? ' en adelante' : '');
  }

  protected filtrar(f: Partial<FiltroMovimientos>): void {
    this.filtro.update(x => ({ ...x, ...f }));
    void this.cargar();
  }

  /** Solo vale la ultima consulta: una respuesta atrasada no pisa el filtro actual. */
  protected async cargar(): Promise<void> {
    const n = ++this.pedido;
    this.cargando.set(true);
    this.error.set('');
    try {
      const d = await this.api.movimientos(this.persona(), this.filtro());
      if (n === this.pedido) { this.datos.set(d); this.limite.set(PAGINA); }
    } catch (e) {
      if (n === this.pedido) this.error.set(mensajeAccion(e, 'consultar los movimientos'));
    } finally {
      if (n === this.pedido) this.cargando.set(false);
    }
  }

  protected async exportar(formato: 'xlsx' | 'pdf'): Promise<void> {
    this.exportando.set(true);
    this.error.set('');
    try {
      await this.api.exportar(this.persona(), formato, this.filtro());
    } catch {
      this.error.set('No se pudo exportar el historial.');
    } finally {
      this.exportando.set(false);
    }
  }
}
