import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AdjuntoContexto, AsistenciaApi, ContextoSolicitud, SolicitudBandeja, TipoSolicitudAsistencia } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { claseEstado, etiquetaEstado, hhmm } from '../asistencia-util';

export type VistaBandeja = 'pendientes' | 'historico';

/**
 * Bandeja de jefatura/RH (pantalla del APROBADOR, distinta de marcar / mi asistencia del funcionario): pendientes de su alcance
 * con aprobar y rechazar (motivo obligatorio), historico de resueltas, y al abrir una solicitud la tarjeta de contexto real del
 * dia (marcas, estado calculado, jornada, ubicacion con distancia y adjuntos) para decidir con evidencia.
 */
@Component({
  selector: 'g360-bandeja-asistencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja-asistencia.html',
  styleUrl: './bandeja-asistencia.scss',
})
export class BandejaAsistenciaComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<SolicitudBandeja[]>([]);
  protected readonly vista = signal<VistaBandeja>('pendientes');
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly sinPermiso = signal(false);
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<SolicitudBandeja | null>(null);

  /** Solicitud abierta en la tarjeta de contexto y su contexto (null mientras carga). */
  protected readonly abierta = signal<SolicitudBandeja | null>(null);
  protected readonly contexto = signal<ContextoSolicitud | null>(null);
  protected readonly cargandoContexto = signal(false);
  protected readonly errorContexto = signal('');

  /** Una clave por solicitud: Angular recrea el formulario de motivo al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const s = this.rechazando(); return s ? [s.id] : []; });

  protected readonly hhmm = hhmm;
  protected readonly etiquetaEstado = etiquetaEstado;
  protected readonly claseEstado = claseEstado;
  protected readonly nombreTipo = (t: TipoSolicitudAsistencia) => ({
    CorreccionMarca: 'Correcci\u00f3n de marca', JustificacionAusencia: 'Justificaci\u00f3n de ausencia',
    JustificacionTardia: 'Justificaci\u00f3n de tard\u00eda', JustificacionSalidaTemprana: 'Justificaci\u00f3n de salida temprana',
  }[t] ?? t);

  /** Hora local de Costa Rica (HH:mm) de un instante ISO. */
  protected readonly horaCR = (iso: string): string =>
    new Date(iso).toLocaleTimeString('es-CR', { timeZone: 'America/Costa_Rica', hour: '2-digit', minute: '2-digit', hour12: false });
  protected readonly ubicacionMarca = (dentro: boolean | null | undefined): string =>
    dentro === true ? 'Dentro del sitio' : dentro === false ? 'Fuera del sitio' : 'Sin dato de ubicaci\u00f3n';
  protected readonly kb = (b: number): string => (b < 1024 ? `${b} B` : `${Math.round(b / 1024)} KB`);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Solicitudes de asistencia']);
    void this.cargar();
  }

  protected cambiarVista(v: VistaBandeja): void {
    if (this.vista() === v) return;
    this.vista.set(v);
    this.cerrarContexto();
    this.rechazando.set(null);
    void this.cargar();
  }

  protected async abrir(s: SolicitudBandeja): Promise<void> {
    this.abierta.set(s);
    this.contexto.set(null);
    this.errorContexto.set('');
    this.cargandoContexto.set(true);
    try {
      const c = await this.api.contexto(s.id);
      if (this.abierta()?.id === s.id) this.contexto.set(c);
    } catch (e) {
      if (this.abierta()?.id !== s.id) return;
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.errorContexto.set(mensajeAccion(e, 'consultar el contexto de la solicitud'));
      this.abierta.set(null);
    } finally {
      this.cargandoContexto.set(false);
    }
  }

  protected cerrarContexto(): void {
    this.abierta.set(null);
    this.contexto.set(null);
    this.errorContexto.set('');
  }

  protected async descargar(a: AdjuntoContexto): Promise<void> {
    const s = this.abierta();
    if (!s) return;
    try {
      await this.api.descargarAdjunto(s.id, a.id, a.nombre);
    } catch (e) {
      this.errorContexto.set(mensajeAccion(e, 'descargar el adjunto'));
    }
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
    this.cerrarContexto();
    await this.cargar();
    return true;
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.items.set(this.vista() === 'historico' ? await this.api.bandejaHistorico() : await this.api.bandeja('Solicitada'));
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set(mensajeAccion(e, 'consultar la bandeja'));
    } finally {
      this.cargando.set(false);
    }
  }
}
