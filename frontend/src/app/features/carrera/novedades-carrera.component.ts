import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, ConciliacionPlanilla, FilaNovedad } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

/** Novedades de carrera para planilla (carrera.gestionar): se consultan sin efectos, se entregan en CSV con confirmacion y se concilian con lo pagado. */
@Component({
  selector: 'g360-novedades-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './novedades-carrera.component.html',
})
export class NovedadesCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly periodo = signal('');
  protected readonly entregadas = signal(false);
  protected readonly filas = signal<FilaNovedad[]>([]);
  protected readonly pendientes = computed(() => this.filas().filter((f) => f.estadoEntrega === 'Pendiente').length);
  protected readonly cargando = signal(true);
  protected readonly confirmando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly archivo = signal<File | null>(null);
  protected readonly conciliacion = signal<ConciliacionPlanilla | null>(null);
  protected readonly errorConciliar = signal('');
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Novedades a planilla']);
    void this.consultar();
  }

  protected async consultar(): Promise<void> {
    this.confirmando.set(false);
    this.error.set('');
    this.cargando.set(true);
    try { this.filas.set(await this.api.novedades(this.periodo(), this.entregadas())); }
    catch (e) { this.filas.set([]); this.error.set(mensajeAccion(e, 'consultar las novedades')); } finally { this.cargando.set(false); }
  }

  protected async exportar(): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    this.aviso.set('');
    const n = this.pendientes();
    try {
      await this.api.exportarNovedades(this.periodo(), this.entregadas());
      this.aviso.set(n ? `Archivo descargado. ${n} ${n === 1 ? 'novedad qued\u00f3 entregada' : 'novedades quedaron entregadas'}.` : 'Archivo descargado de nuevo. No cambi\u00f3 ning\u00fan estado.');
      await this.consultar();
    } catch (e) { this.error.set(mensajeAccion(e, 'exportar las novedades')); } finally { this.enviando.set(false); }
  }

  protected elegir(ev: Event): void { this.archivo.set((ev.target as HTMLInputElement).files?.item(0) ?? null); this.conciliacion.set(null); this.errorConciliar.set(''); }

  protected async conciliar(): Promise<void> {
    const a = this.archivo();
    if (!a || this.enviando()) return;
    this.enviando.set(true);
    this.errorConciliar.set('');
    try {
      const datos = new FormData();
      datos.append('archivo', a);
      this.conciliacion.set(await this.api.conciliarNovedades(datos));
    } catch (e) { this.errorConciliar.set(mensajeAccion(e, 'comparar con planilla')); } finally { this.enviando.set(false); }
  }
}
