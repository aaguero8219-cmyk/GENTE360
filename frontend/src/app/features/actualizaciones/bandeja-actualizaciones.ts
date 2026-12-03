import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActualizacionesApi, ItemBandejaActualizacion } from '@core/api/actualizaciones.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { filasDiff } from './diff-actualizacion';

const TAMANO = 20;

/** Bandeja de Gestion Humana: solicitudes de actualizacion de datos pendientes, con el diff actual vs. propuesto. */
@Component({
  selector: 'g360-bandeja-actualizaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja-actualizaciones.html',
})
export class BandejaActualizacionesComponent implements OnInit {
  private readonly api = inject(ActualizacionesApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly pagina = signal(1);
  protected readonly items = signal<ItemBandejaActualizacion[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<ItemBandejaActualizacion | null>(null);

  protected readonly claveMotivo = computed(() => { const r = this.rechazando(); return r ? ['r' + r.solicitud.id] : []; });
  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());
  protected readonly diff = (i: ItemBandejaActualizacion) => filasDiff(i.solicitud.cambios, i.solicitud.valoresAnteriores);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00c3\u00b3n Humana', 'Aprobar datos']);
    void this.cargar();
  }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected async aprobar(i: ItemBandejaActualizacion): Promise<void> {
    await this.ejecutar(() => this.api.aprobar(i.solicitud.id));
  }

  protected abrirRechazo(i: ItemBandejaActualizacion): void { this.errorAccion.set(''); this.rechazando.set(i); }
  protected cerrarRechazo(): void { this.rechazando.set(null); this.errorAccion.set(''); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const i = this.rechazando();
    if (!i) return;
    if (await this.ejecutar(() => this.api.rechazar(i.solicitud.id, motivo))) this.rechazando.set(null);
  }

  /** Corre la accion y recarga; devuelve false si fallo (el mensaje queda en errorAccion). */
  private async ejecutar(accion: () => Promise<unknown>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'resolver solicitudes de actualizaci\u00c3\u00b3n de datos'));
      this.enviando.set(false);
      return false;
    }
    this.enviando.set(false);
    await this.cargar();
    return true;
  }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.api.bandeja(this.pagina(), TAMANO);
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      this.error.set(e instanceof HttpErrorResponse && e.status === 403
        ? 'No tiene permiso para consultar las solicitudes de actualizaci\u00c3\u00b3n de datos.'
        : 'No se pudo cargar la bandeja. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
