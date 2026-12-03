import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Notificacion, NotificacionesApi, SeveridadNotificacion } from '@core/api/notificaciones.api';
import { mensajeAccion } from '@core/api/errores-api';
import { NotificacionesStore } from '@core/notificaciones/notificaciones.store';
import { ActivarPushComponent } from './activar-push';
import { ShellService } from '@shared/layout/shell.service';

const CLASE: Record<SeveridadNotificacion, string> = { Info: 'b-ok', Aviso: 'b-av', Error: 'b-er' };

/** Bandeja completa de notificaciones del usuario: paginada, con filtro de no leidas. */
@Component({
  selector: 'g360-mis-notificaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActivarPushComponent],
  templateUrl: './mis-notificaciones.html',
})
export class MisNotificacionesComponent implements OnInit {
  private readonly api = inject(NotificacionesApi);
  private readonly store = inject(NotificacionesStore);
  private readonly router = inject(Router);
  private readonly shell = inject(ShellService);

  protected readonly tamano = 10;
  protected readonly items = signal<Notificacion[]>([]);
  protected readonly total = signal(0);
  protected readonly pagina = signal(1);
  protected readonly soloNoLeidas = signal(false);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly paginas = computed(() => Math.max(1, Math.ceil(this.total() / this.tamano)));

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis notificaciones']);
    void this.cargar();
  }

  protected clase(s: SeveridadNotificacion): string { return CLASE[s] ?? 'b-ok'; }

  protected fecha(iso: string): string {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? '' : d.toLocaleString('es-CR', { dateStyle: 'short', timeStyle: 'short' });
  }

  protected async alternarFiltro(valor: boolean): Promise<void> {
    this.soloNoLeidas.set(valor);
    await this.irA(1);
  }

  protected async irA(p: number): Promise<void> {
    this.pagina.set(Math.min(Math.max(1, p), this.paginas()));
    await this.cargar();
  }

  protected async abrir(n: Notificacion): Promise<void> {
    try {
      if (!n.leida) {
        await this.store.marcarLeida(n.id);
        this.items.update((l) => l.map((x) => (x.id === n.id ? { ...x, leida: true } : x)));
      }
    } catch { /* igual se navega */ }
    if (n.ruta) await this.router.navigateByUrl(n.ruta);
  }

  protected async leerTodas(): Promise<void> {
    try {
      await this.store.leerTodas();
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'marcar las notificaciones como le\u00eddas'));
    }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.api.listar(this.soloNoLeidas(), this.pagina(), this.tamano);
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar sus notificaciones'));
    } finally {
      this.cargando.set(false);
    }
  }
}
