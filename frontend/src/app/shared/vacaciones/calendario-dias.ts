import { ChangeDetectionStrategy, Component, OnInit, computed, inject, model, signal } from '@angular/core';
import { DiaAlta } from '@core/api/vacaciones.api';
import { FeriadosService } from './feriados.service';

const MESES = ['Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio', 'Julio', 'Agosto', 'Septiembre', 'Octubre', 'Noviembre', 'Diciembre'];
const pad = (n: number): string => String(n).padStart(2, '0');
/** Clave yyyy-MM-dd de un dia (mes 0-11). */
export const claveFecha = (a: number, m: number, d: number): string => `${a}-${pad(m + 1)}-${pad(d)}`;

interface Celda { fecha: string; dia: number; finDeSemana: boolean; feriado: string | null; fraccion: number }

/**
 * Calendario de seleccion multiple no contigua para boletas de vacaciones.
 * Cada clic en un dia habil alterna: completo (1) -> medio dia (0,5) -> sin marcar.
 * Fines de semana y feriados quedan bloqueados (la API tambien los rechaza).
 */
@Component({
  selector: 'g360-calendario-dias',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="cal" id="calendario-dias">
      <div class="cal-nav">
        <button type="button" class="btn btn-sec btn-mini" name="mes-anterior" aria-label="Mes anterior" (click)="mover(-1)">&lsaquo;</button>
        <strong class="cal-titulo">{{ titulo() }}</strong>
        <button type="button" class="btn btn-sec btn-mini" name="mes-siguiente" aria-label="Mes siguiente" (click)="mover(1)">&rsaquo;</button>
      </div>
      <div class="cal-grid" role="grid">
        @for (d of cabecera; track d) { <div class="cal-h">{{ d }}</div> }
        @for (c of celdas(); track $index) {
          @if (c) {
            <button type="button" class="cal-d" [class.full]="c.fraccion === 1" [class.half]="c.fraccion === 0.5"
              [class.off]="c.finDeSemana || c.feriado" [attr.data-fecha]="c.fecha" [attr.data-fraccion]="c.fraccion || null"
              [disabled]="c.finDeSemana || !!c.feriado" [attr.title]="c.feriado"
              [attr.aria-pressed]="c.fraccion > 0" (click)="alternar(c)">
              {{ c.dia }}@if (c.fraccion === 0.5) { <small>&frac12;</small> }
            </button>
          } @else { <span></span> }
        }
      </div>
      <div class="cal-pie muted">
        Clic: d&iacute;a completo; segundo clic: medio d&iacute;a; tercero: quitar. Fines de semana y feriados no se pueden marcar.
      </div>
      <div class="cal-total">D&iacute;as seleccionados: <strong id="total-dias">{{ total() }}</strong></div>
    </div>
  `,
  styles: [`
    .cal{max-width:340px}
    .cal-nav{display:flex;align-items:center;justify-content:space-between;margin-bottom:8px}
    .cal-grid{display:grid;grid-template-columns:repeat(7,1fr);gap:4px}
    .cal-h{font-size:11px;font-weight:700;text-align:center;color:#6b7280}
    .cal-d{height:36px;border:1px solid #d9dde7;border-radius:8px;background:#fff;color:#1D2958;cursor:pointer;position:relative}
    .cal-d small{font-size:9px;position:absolute;right:3px;bottom:1px}
    .cal-d.full{background:#1D2958;border-color:#1D2958;color:#fff}
    .cal-d.half{background:#C9A84C;border-color:#C9A84C;color:#1D2958;font-weight:700}
    .cal-d.off{background:#f3f4f6;color:#9ca3af;cursor:not-allowed}
    .cal-pie{font-size:11px;margin-top:8px}
    .cal-total{margin-top:6px}
  `],
})
export class CalendarioDiasComponent implements OnInit {
  private readonly feriadosSrv = inject(FeriadosService);

  /** Dias marcados (enlazable con [(dias)]); siempre ordenados por fecha. */
  readonly dias = model<DiaAlta[]>([]);

  protected readonly cabecera = ['L', 'M', 'M', 'J', 'V', 'S', 'D'];
  private readonly hoy = new Date();
  protected readonly anio = signal(this.hoy.getFullYear());
  protected readonly mes = signal(this.hoy.getMonth());
  protected readonly feriados = signal<Record<string, string>>({});

  protected readonly titulo = computed(() => `${MESES[this.mes()]} ${this.anio()}`);
  protected readonly total = computed(() => this.dias().reduce((s, d) => s + d.fraccion, 0));
  protected readonly celdas = computed<(Celda | null)[]>(() => {
    const a = this.anio(), m = this.mes();
    const marcados = new Map(this.dias().map(d => [d.fecha, d.fraccion]));
    const fer = this.feriados();
    const primero = (new Date(Date.UTC(a, m, 1)).getUTCDay() + 6) % 7; // lunes = 0
    const nDias = new Date(Date.UTC(a, m + 1, 0)).getUTCDate();
    const out: (Celda | null)[] = Array.from({ length: primero }, () => null);
    for (let d = 1; d <= nDias; d++) {
      const fecha = claveFecha(a, m, d);
      const dow = new Date(Date.UTC(a, m, d)).getUTCDay();
      out.push({ fecha, dia: d, finDeSemana: dow === 0 || dow === 6, feriado: fer[fecha] ?? null, fraccion: marcados.get(fecha) ?? 0 });
    }
    return out;
  });

  ngOnInit(): void { void this.cargarFeriados(this.anio()); }

  protected mover(delta: number): void {
    const f = new Date(Date.UTC(this.anio(), this.mes() + delta, 1));
    this.anio.set(f.getUTCFullYear());
    this.mes.set(f.getUTCMonth());
    void this.cargarFeriados(this.anio());
  }

  protected alternar(c: Celda): void {
    if (c.finDeSemana || c.feriado) return;
    const actual = this.dias().find(d => d.fecha === c.fecha)?.fraccion ?? 0;
    const resto = this.dias().filter(d => d.fecha !== c.fecha);
    const siguiente = actual === 0 ? 1 : actual === 1 ? 0.5 : 0;
    if (siguiente > 0) resto.push({ fecha: c.fecha, fraccion: siguiente });
    this.dias.set(resto.sort((x, y) => x.fecha.localeCompare(y.fecha)));
  }

  /** Suma al calendario los feriados activos del anio; si la consulta falla, la API igual rechazara un feriado marcado. */
  private async cargarFeriados(anio: number): Promise<void> {
    try {
      const nuevos = await this.feriadosSrv.delAnio(anio);
      this.feriados.update(f => ({ ...f, ...nuevos }));
    } catch { /* sin feriados: solo bloquea fines de semana */ }
  }
}
