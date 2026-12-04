import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AccionesPersonalApi, DetalleAccion, SolicitudAccion } from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

/** Seguimiento de las acciones propuestas por el usuario: estado, nivel y cadena; cancelar mientras est\u00e9n en aprobaci\u00f3n. */
@Component({
  selector: 'g360-seguimiento-acciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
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
  protected readonly rechazando = signal(false);
  /** Se llena si el navegador bloque\u00f3 la ventana de R\u00daBRICA: se ofrece la URL como enlace. */
  protected readonly enlaceFirma = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Acciones de personal', 'Seguimiento']);
    void this.cargar();
  }

  protected async ver(s: SolicitudAccion): Promise<void> {
    this.error.set('');
    try { this.detalle.set(await this.api.detalle(s.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar la acci\u00f3n')); }
  }

  protected cerrarDetalle(): void { this.detalle.set(null); this.rechazando.set(false); this.enlaceFirma.set(''); }

  /** Avance de la cadena bajo demanda: vuelve a consultar el detalle (el backend consulta a R\u00daBRICA). */
  protected async actualizar(): Promise<void> {
    const d = this.detalle();
    if (!d || this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try { this.detalle.set(await this.api.detalle(d.solicitud.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar el avance de la firma')); }
    finally { this.enviando.set(false); }
  }

  protected firmar(): void {
    const url = this.detalle()?.firma?.urlFirma;
    if (!url) return;
    // window.open con 'noopener' devuelve null aunque abra bien: se abre sin el feature y se corta el opener a mano.
    const w = window.open(url, '_blank');
    if (w) { w.opener = null; this.enlaceFirma.set(''); } else { this.enlaceFirma.set(url); }
  }

  protected abrirRechazo(): void { this.error.set(''); this.rechazando.set(true); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    if (await this.resolver(() => this.api.rechazar(d.solicitud.id, motivo), 'rechazar la acci\u00f3n')) this.rechazando.set(false);
  }

  /** RH re-aplica el nombramiento tras resolver el conflicto afuera; si vuelve a chocar, el 409 trae el nuevo motivo. */
  protected async aplicar(): Promise<void> {
    const d = this.detalle();
    if (d) await this.resolver(() => this.api.aplicar(d.solicitud.id), 'aplicar la acci\u00f3n');
  }

  private async resolver(accion: () => Promise<unknown>, verbo: string): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.error.set('');
    try { await accion(); }
    catch (e) { this.error.set(mensajeAccion(e, verbo)); this.enviando.set(false); return false; }
    this.enviando.set(false);
    this.detalle.set(null);
    this.enlaceFirma.set('');
    await this.cargar();
    return true;
  }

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
