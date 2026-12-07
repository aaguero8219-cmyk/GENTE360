import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AsistenciaApi, SolicitudBandeja, TipoSolicitudAsistencia } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { hhmm } from '../asistencia-util';

/** Bandeja de jefatura/RH: solicitudes de asistencia pendientes de su alcance, con aprobar y rechazar (motivo obligatorio). */
@Component({
  selector: 'g360-bandeja-asistencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja-asistencia.html',
})
export class BandejaAsistenciaComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<SolicitudBandeja[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly sinPermiso = signal(false);
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<SolicitudBandeja | null>(null);

  /** Una clave por solicitud: Angular recrea el formulario de motivo al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const s = this.rechazando(); return s ? [s.id] : []; });

  protected readonly hhmm = hhmm;
  protected readonly nombreTipo = (t: TipoSolicitudAsistencia) => (t === 'CorreccionMarca' ? 'Correcci\u00f3n de marca' : 'Justificaci\u00f3n de ausencia');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Solicitudes de asistencia']);
    void this.cargar();
  }

  protected async aprobar(s: SolicitudBandeja): Promise<void> {
    await this.ejecutar(() => this.api.aprobar(s.id));
  }

  protected abrirRechazo(s: SolicitudBandeja): void {
    this.errorAccion.set('');
    this.rechazando.set(s);
  }

  protected cerrarRechazo(): void { this.rechazando.set(null); this.errorAccion.set(''); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const s = this.rechazando();
    if (!s) return;
    if (await this.ejecutar(() => this.api.rechazar(s.id, motivo))) this.rechazando.set(null);
  }

  /** Corre la accion y recarga; devuelve false si fallo (el mensaje del servidor, p. ej. 409 de no autoaprobacion, queda en errorAccion). */
  private async ejecutar(accion: () => Promise<unknown>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.errorAccion.set(mensajeAccion(e, 'resolver solicitudes de asistencia'));
      this.enviando.set(false);
      return false;
    }
    this.enviando.set(false);
    await this.cargar();
    return true;
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.items.set(await this.api.bandeja('Solicitada'));
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set(mensajeAccion(e, 'consultar la bandeja'));
    } finally {
      this.cargando.set(false);
    }
  }
}
