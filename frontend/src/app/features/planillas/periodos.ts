import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PeriodoPago, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { fechaCr, mensajePlanillas } from './cifras';

const DIAS = /^\d{1,2}$/;

/** Calendario de periodos de pago (HU-PLA-05): se genera por anio y luego solo se ajustan el corte y la fecha de pago. */
@Component({
  selector: 'g360-planillas-periodos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './periodos.html',
})
export class PeriodosComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly todos = signal<PeriodoPago[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly anioVisto = signal<number | null>(null);
  protected readonly anios = computed(() => [...new Set(this.todos().map((p) => p.anio))]);
  protected readonly visibles = computed(() => this.todos().filter((p) => p.anio === this.anioVisto()));

  protected readonly formAbierto = signal(false);
  protected readonly anio = signal('');
  protected readonly inicio = signal('');
  protected readonly diasPago = signal('0');
  protected readonly diasCorte = signal('5');
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  protected readonly editando = signal<number | null>(null);
  protected readonly corte = signal('');
  protected readonly pago = signal('');
  protected readonly adelanto = signal('');
  protected readonly conAdelanto = computed(() => this.visibles().some((p) => p.fechaAdelanto));
  protected readonly errorFila = signal('');

  protected readonly fecha = fechaCr;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Calendario de pagos']);
    void this.cargar();
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }

  private async cargar(ver?: number): Promise<void> {
    this.error.set('');
    try {
      this.todos.set(await this.api.periodos());
      const anios = this.anios();
      const actual = ver ?? this.anioVisto() ?? new Date().getFullYear();
      this.anioVisto.set(anios.includes(actual) ? actual : (anios[anios.length - 1] ?? null));
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver el calendario de pagos'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected abrir(): void {
    const anios = this.anios();
    this.anio.set(String(anios.length ? anios[anios.length - 1] + 1 : new Date().getFullYear()));
    this.inicio.set('');
    this.errorForm.set('');
    this.exito.set('');
    this.formAbierto.set(true);
  }

  protected async generar(): Promise<void> {
    if (!this.puedeConfigurar()) return;
    this.errorForm.set('');
    if (!/^\d{4}$/.test(this.anio().trim()) || !DIAS.test(this.diasPago().trim()) || !DIAS.test(this.diasCorte().trim())) {
      this.errorForm.set('Indique el a\u00f1o y los d\u00edas con n\u00fameros enteros.');
      return;
    }
    this.enviando.set(true);
    try {
      const anio = Number(this.anio().trim());
      const r = await this.api.generarPeriodos({
        anio, inicio: this.inicio() || null, diasPagoAntes: Number(this.diasPago().trim()), diasCorteAntes: Number(this.diasCorte().trim()),
      });
      this.exito.set(`Calendario de ${anio} generado: ${r.length} periodos.`);
      this.formAbierto.set(false);
      await this.cargar(anio);
    } catch (e) {
      this.errorForm.set(mensajePlanillas(e, 'generar el calendario'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected editar(p: PeriodoPago): void {
    this.editando.set(p.id);
    this.corte.set(p.corteNovedades);
    this.pago.set(p.fechaPago);
    this.adelanto.set(p.fechaAdelanto ?? '');
    this.errorFila.set('');
    this.exito.set('');
  }

  protected async guardar(p: PeriodoPago): Promise<void> {
    this.errorFila.set('');
    if (!this.corte() || !this.pago() || (p.fechaAdelanto && !this.adelanto())) {
      this.errorFila.set('Indique todas las fechas.');
      return;
    }
    this.enviando.set(true);
    try {
      await this.api.ajustarPeriodo(p.id, this.corte(), this.pago(), this.adelanto() || null);
      this.exito.set(`Periodo ${p.numero} actualizado.`);
      this.editando.set(null);
      await this.cargar();
    } catch (e) {
      this.errorFila.set(mensajePlanillas(e, 'ajustar el periodo'));
    } finally {
      this.enviando.set(false);
    }
  }
}
