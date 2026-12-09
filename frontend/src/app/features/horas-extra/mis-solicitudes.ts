import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { mensajeAccion } from '@core/api/errores-api';
import { DetalleHE, HorasExtraApi, SolicitudHE } from '@core/api/horas-extra.api';
import { ShellService } from '@shared/layout/shell.service';

/** Seguimiento de las solicitudes de horas extra propuestas por el usuario: estado, cadena y cancelación. */
@Component({
  selector: 'g360-mis-solicitudes-horas-extra',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe],
  templateUrl: './mis-solicitudes.html',
})
export class MisSolicitudesHorasExtraComponent implements OnInit {
  private readonly api = inject(HorasExtraApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<SolicitudHE[]>([]);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly detalle = signal<DetalleHE | null>(null);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Horas extra', 'Mis solicitudes']);
    void this.cargar();
  }

  protected async ver(s: SolicitudHE): Promise<void> {
    this.error.set('');
    try { this.detalle.set(await this.api.detalle(s.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar la solicitud')); }
  }

  protected cerrarDetalle(): void { this.detalle.set(null); }

  protected async cancelar(id: number): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      await this.api.cancelar(id);
      this.detalle.set(null);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cancelar la solicitud'));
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
      this.error.set(mensajeAccion(e, 'consultar las solicitudes de horas extra'));
    } finally {
      this.cargando.set(false);
    }
  }
}
