import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { ItemBandejaVacaciones, VacacionesApi } from '@core/api/vacaciones.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

const TAMANO = 20;

/** Bandeja del aprobador: solicitudes de vacaciones pendientes de su alcance (la API filtra). */
@Component({
  selector: 'g360-bandeja-vacaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja-vacaciones.html',
})
export class BandejaVacacionesComponent implements OnInit {
  private readonly api = inject(VacacionesApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly pagina = signal(1);
  protected readonly items = signal<ItemBandejaVacaciones[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<ItemBandejaVacaciones | null>(null);

  /** Una clave por solicitud: Angular recrea el formulario al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const r = this.rechazando(); return r ? ['r' + r.id] : []; });
  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Aprobaci\u00f3n de vacaciones']);
    void this.cargar();
  }

  /** Boleta hija: devuelve dias a una madre ya aprobada (el saldo se mueve solo al aprobarla). */
  protected esReintegro(i: ItemBandejaVacaciones): boolean { return i.tipo === 'Hija'; }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected async aprobar(i: ItemBandejaVacaciones): Promise<void> {
    await this.ejecutar(() => this.api.aprobar(i.id));
  }

  protected abrirRechazo(i: ItemBandejaVacaciones): void { this.errorAccion.set(''); this.rechazando.set(i); }
  protected cerrarRechazo(): void { this.rechazando.set(null); this.errorAccion.set(''); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const i = this.rechazando();
    if (!i) return;
    if (await this.ejecutar(() => this.api.rechazar(i.id, motivo))) this.rechazando.set(null);
  }

  /** Corre la accion y recarga; devuelve false si fallo (el mensaje queda en errorAccion). */
  private async ejecutar(accion: () => Promise<unknown>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'resolver solicitudes de vacaciones'));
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
        ? 'No tiene permiso para consultar la bandeja de vacaciones.'
        : 'No se pudo cargar la bandeja. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
