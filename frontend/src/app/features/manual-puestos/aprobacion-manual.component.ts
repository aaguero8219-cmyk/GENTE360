import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { ItemBandejaManual, ManualPuestosApi } from './manual-puestos.service';

type Resolucion = 'rechazar' | 'devolver';

/** Bandeja del aprobador del Manual de Puestos (RQ 08-09): aprobar (clave o firma digital RUBRICA), rechazar y devolver. */
@Component({
  selector: 'g360-aprobacion-manual',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './aprobacion-manual.component.html',
})
export class AprobacionManualComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<ItemBandejaManual[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly firmando = signal<ItemBandejaManual | null>(null);
  protected readonly resolviendo = signal<{ item: ItemBandejaManual; accion: Resolucion } | null>(null);
  /** El backend no expone si RUBRICA esta habilitada: se asume que si y se oculta la opcion ante el 400 de "no habilitada". */
  protected readonly firmaDigitalDisponible = signal(true);

  protected readonly puedeAprobar = computed(() => this.auth.tienePermiso('manual-puestos.aprobar'));
  /** Una clave por version y accion: Angular recrea el formulario y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const r = this.resolviendo(); return r ? [r.accion + r.item.id] : []; });

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Manual de puestos', 'Aprobaci\u00f3n']);
    void this.cargar();
  }

  /** EnFirma ya no se resuelve por clic (la cierra el callback de RUBRICA). */
  protected esPendiente(i: ItemBandejaManual): boolean { return i.estado === 'Pendiente'; }

  protected abrirFirma(i: ItemBandejaManual): void { this.errorAccion.set(''); this.resolviendo.set(null); this.firmando.set(i); }
  protected cerrarFirma(): void { this.firmando.set(null); this.errorAccion.set(''); }
  protected abrirResolucion(item: ItemBandejaManual, accion: Resolucion): void {
    this.errorAccion.set(''); this.firmando.set(null); this.resolviendo.set({ item, accion });
  }
  protected cerrarResolucion(): void { this.resolviendo.set(null); this.errorAccion.set(''); }

  protected async firmarConClave(): Promise<void> {
    const i = this.firmando();
    if (!i) return;
    if (await this.ejecutar(() => this.api.aprobarPorClave(i.id), 'aprobar el manual')) this.firmando.set(null);
  }

  protected async firmarDigital(): Promise<void> {
    const i = this.firmando();
    if (!i || this.enviando()) return;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      const r = await this.api.aprobarPorFirma(i.id);
      this.enviando.set(false);
      this.firmando.set(null);
      this.abrirUrl(r.urlFirma);
      await this.cargar();
    } catch (e) {
      this.enviando.set(false);
      if (e instanceof HttpErrorResponse && e.status === 409 && typeof e.error?.urlFirma === 'string') {
        this.firmando.set(null);
        this.abrirUrl(e.error.urlFirma);
        await this.cargar();
      } else if (e instanceof HttpErrorResponse && e.status === 400 && JSON.stringify(e.error ?? '').includes('no est\u00e1 habilitada')) {
        this.firmaDigitalDisponible.set(false);
        this.errorAccion.set('La firma digital no est\u00e1 habilitada para esta instituci\u00f3n; use la confirmaci\u00f3n con clave.');
      } else {
        this.errorAccion.set(mensajeAccion(e, 'aprobar el manual'));
      }
    }
  }

  protected async confirmarResolucion(justificacion: string): Promise<void> {
    const r = this.resolviendo();
    if (!r) return;
    const llamada = r.accion === 'rechazar' ? () => this.api.rechazar(r.item.id, justificacion) : () => this.api.devolver(r.item.id, justificacion);
    if (await this.ejecutar(llamada, r.accion === 'rechazar' ? 'rechazar el manual' : 'devolver el manual')) this.resolviendo.set(null);
  }

  private abrirUrl(url: string | null | undefined): void {
    if (!url) return;
    // window.open con 'noopener' devuelve null aunque abra bien: se abre sin el feature y se corta el opener a mano.
    const w = window.open(url, '_blank');
    if (w) w.opener = null; else window.location.assign(url);
  }

  private async ejecutar(accion: () => Promise<unknown>, verbo: string): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try { await accion(); }
    catch (e) { this.errorAccion.set(mensajeAccion(e, verbo)); this.enviando.set(false); return false; }
    this.enviando.set(false);
    await this.cargar();
    return true;
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try { this.items.set((await this.api.bandejaAprobacion()).items); }
    catch (e) {
      this.error.set(e instanceof HttpErrorResponse && e.status === 403
        ? 'No tiene permiso para consultar la bandeja de aprobaci\u00f3n del manual de puestos.'
        : 'No se pudo cargar la bandeja. Intente de nuevo.');
    } finally { this.cargando.set(false); }
  }
}
