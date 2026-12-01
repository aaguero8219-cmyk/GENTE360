import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AccionesPersonalApi, DetalleAccion, SolicitudAccion } from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

/** Seguimiento de las acciones propuestas por el usuario: estado, nivel y cadena; cancelar mientras est\u00e9n en aprobaci\u00f3n. */
@Component({
  selector: 'g360-seguimiento-acciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './seguimiento.html',
})
export class SeguimientoAccionesComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<SolicitudAccion[]>([]);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly detalle = signal<DetalleAccion | null>(null);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Acciones de personal', 'Seguimiento']);
    void this.cargar();
  }

  protected async ver(s: SolicitudAccion): Promise<void> {
    this.error.set('');
    try { this.detalle.set(await this.api.detalle(s.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar la acci\u00f3n')); }
  }

  protected cerrarDetalle(): void { this.detalle.set(null); }

  protected async cancelar(s: SolicitudAccion): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      await this.api.cancelar(s.id);
      this.detalle.set(null);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cancelar la acci\u00f3n'));
      this.enviando.set(false);
      return;
    }
    this.enviando.set(false);
    await this.cargar();
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.items.set(await this.api.listar());
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar las acciones'));
    } finally {
      this.cargando.set(false);
    }
  }
}
