import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, Vencimientos, Vigencia } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

const iso = (d: Date): string => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const hoy = (): string => iso(new Date());
const enUnAnio = (): string => { const d = new Date(); d.setFullYear(d.getFullYear() + 1); return iso(d); };

/** Reportes de Carrera Profesional (carrera.gestionar): vigencia a una fecha y vencimientos por mes/unidad/tipo. */
@Component({
  selector: 'g360-carrera-reportes',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './carrera-reportes.component.html',
})
export class CarreraReportesComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly fechaCorte = signal(hoy());
  protected readonly desde = signal(hoy());
  protected readonly hasta = signal(enUnAnio());
  protected readonly vigencia = signal<Vigencia | null>(null);
  protected readonly vencimientos = signal<Vencimientos | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Reportes de carrera']);
  }

  protected async consultarVigencia(): Promise<void> {
    if (!this.fechaCorte()) { this.error.set('Indique la fecha de corte.'); return; }
    await this.correr(async () => this.vigencia.set(await this.api.vigencia(this.fechaCorte())));
  }

  protected async consultarVencimientos(): Promise<void> {
    if (!this.desde() || !this.hasta()) { this.error.set('Indique el rango de fechas.'); return; }
    await this.correr(async () => this.vencimientos.set(await this.api.vencimientos(this.desde(), this.hasta())));
  }

  private async correr(f: () => Promise<void>): Promise<void> {
    this.error.set('');
    this.cargando.set(true);
    try { await f(); } catch (e) { this.error.set(mensajeAccion(e, 'consultar el reporte')); } finally { this.cargando.set(false); }
  }
}
