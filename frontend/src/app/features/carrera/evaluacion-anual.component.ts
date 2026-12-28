import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, ResultadoCargaCsv } from './carrera.service';

/** Carga CSV de la evaluacion anual del desempeno (carrera.gestionar), con reporte de errores por fila. */
@Component({
  selector: 'g360-evaluacion-anual',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './evaluacion-anual.component.html',
})
export class EvaluacionAnualComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly archivo = signal<File | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly resultado = signal<ResultadoCargaCsv | null>(null);

  ngOnInit(): void { this.shell.migas.set(['Gesti\u00f3n Humana', 'Evaluaci\u00f3n anual']); }

  protected elegir(ev: Event): void { this.archivo.set((ev.target as HTMLInputElement).files?.[0] ?? null); this.resultado.set(null); }

  protected async cargar(): Promise<void> {
    const f = this.archivo();
    if (!f || this.ocupado()) return;
    this.error.set('');
    this.ocupado.set(true);
    try { const d = new FormData(); d.append('archivo', f); this.resultado.set(await this.api.cargarEvaluaciones(d)); }
    catch (e) { this.error.set(mensajeAccion(e, 'cargar las evaluaciones')); } finally { this.ocupado.set(false); }
  }
}
