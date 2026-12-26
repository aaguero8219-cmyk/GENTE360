import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, ResultadoCargaCsv } from './carrera.service';

/** Carga CSV del salario compuesto de referencia (carrera.gestionar), con reporte de errores por fila. */
@Component({
  selector: 'g360-salario-referencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './salario-referencia.component.html',
})
export class SalarioReferenciaComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly archivo = signal<File | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly resultado = signal<ResultadoCargaCsv | null>(null);

  ngOnInit(): void { this.shell.migas.set(['Gesti\u00f3n Humana', 'Salario de referencia']); }

  protected elegir(ev: Event): void { this.archivo.set((ev.target as HTMLInputElement).files?.[0] ?? null); this.resultado.set(null); }

  protected async cargar(): Promise<void> {
    const f = this.archivo();
    if (!f || this.ocupado()) return;
    this.error.set('');
    this.ocupado.set(true);
    try { const d = new FormData(); d.append('archivo', f); this.resultado.set(await this.api.cargarSalarios(d)); }
    catch (e) { this.error.set(mensajeAccion(e, 'cargar los salarios')); } finally { this.ocupado.set(false); }
  }
}
