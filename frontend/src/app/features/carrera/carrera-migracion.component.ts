import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, ResultadoConciliacion, ResultadoMigracion, ResultadoSiembra } from './carrera.service';

/** Migracion de puntos de Carrera Profesional (carrera.gestionar): sembrar, validar/aplicar CSV con reporte por fila y conciliar con planilla. */
@Component({
  selector: 'g360-carrera-migracion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './carrera-migracion.component.html',
})
export class CarreraMigracionComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly archivo = signal<File | null>(null);
  protected readonly archivoPlanilla = signal<File | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly siembra = signal<ResultadoSiembra | null>(null);
  protected readonly resultado = signal<ResultadoMigracion | null>(null);
  protected readonly aplicado = signal(false);
  protected readonly conciliacion = signal<ResultadoConciliacion | null>(null);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Migraci\u00f3n de carrera']);
  }

  protected elegir(ev: Event, destino: 'csv' | 'planilla'): void {
    const f = (ev.target as HTMLInputElement).files?.[0] ?? null;
    if (destino === 'csv') { this.archivo.set(f); this.resultado.set(null); } else { this.archivoPlanilla.set(f); this.conciliacion.set(null); }
  }

  private datos(f: File): FormData { const d = new FormData(); d.append('archivo', f); return d; }

  private async correr(f: () => Promise<void>, accion: string): Promise<void> {
    this.error.set('');
    this.ocupado.set(true);
    try { await f(); } catch (e) { this.error.set(mensajeAccion(e, accion)); } finally { this.ocupado.set(false); }
  }

  protected sembrar(): Promise<void> {
    return this.correr(async () => this.siembra.set(await this.api.sembrar()), 'sembrar los reconocimientos');
  }

  protected validar(): Promise<void> {
    const f = this.archivo();
    if (!f) return Promise.resolve();
    return this.correr(async () => { this.aplicado.set(false); this.resultado.set(await this.api.validar(this.datos(f))); }, 'validar el archivo');
  }

  protected aplicar(): Promise<void> {
    const f = this.archivo();
    if (!f) return Promise.resolve();
    return this.correr(async () => { this.resultado.set(await this.api.aplicar(this.datos(f))); this.aplicado.set(true); }, 'aplicar la migraci\u00f3n');
  }

  protected conciliar(): Promise<void> {
    const f = this.archivoPlanilla();
    if (!f) return Promise.resolve();
    return this.correr(async () => this.conciliacion.set(await this.api.conciliar(this.datos(f))), 'conciliar con la planilla');
  }
}
