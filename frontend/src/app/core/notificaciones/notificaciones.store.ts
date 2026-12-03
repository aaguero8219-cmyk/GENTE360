import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { EMPTY, switchMap, timer } from 'rxjs';
import { Notificacion, NotificacionesApi } from '@core/api/notificaciones.api';
import { SesionStore } from '@core/auth/sesion.store';

export const INTERVALO_POLL_MS = 60000;
const RECIENTES = 6;

/**
 * Estado de las notificaciones in-app: contador de no leidas y las mas recientes (campana del cascaron).
 * Sondea la API cada minuto SOLO mientras hay sesion: al cerrarla el timer se cancela (switchMap a EMPTY)
 * y el estado se limpia; al iniciar sesion arranca de inmediato. Se activa al inyectarlo por primera vez.
 */
@Injectable({ providedIn: 'root' })
export class NotificacionesStore {
  private readonly api = inject(NotificacionesApi);
  private readonly sesion = inject(SesionStore);

  readonly noLeidas = signal(0);
  readonly recientes = signal<Notificacion[]>([]);

  constructor() {
    toObservable(this.sesion.haySesion).pipe(
      switchMap((hay) => {
        if (!hay) { this.noLeidas.set(0); this.recientes.set([]); return EMPTY; }
        return timer(0, INTERVALO_POLL_MS);
      }),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(() => void this.refrescar());
  }

  /** Vuelve a consultar el conteo y las recientes (la falla de red se ignora: el siguiente ciclo reintenta). */
  async refrescar(): Promise<void> {
    if (!this.sesion.haySesion()) return;
    try {
      const [c, p] = await Promise.all([this.api.conteo(), this.api.listar(false, 1, RECIENTES)]);
      // La respuesta pudo llegar despues de cerrar sesion (o de que entrara otro usuario): no se escribe estado viejo.
      if (!this.sesion.haySesion()) return;
      this.noLeidas.set(c.noLeidas);
      this.recientes.set(p.items);
    } catch { /* sin conexion: se conserva el ultimo estado */ }
  }

  /** Marca una notificacion como leida y actualiza el estado local sin esperar al siguiente ciclo. */
  async marcarLeida(id: number): Promise<void> {
    const previa = this.recientes().find((n) => n.id === id);
    await this.api.marcarLeida(id);
    this.recientes.update((l) => l.map((n) => (n.id === id ? { ...n, leida: true } : n)));
    if (!previa || !previa.leida) this.noLeidas.update((n) => Math.max(0, n - 1));
  }

  async leerTodas(): Promise<void> {
    await this.api.leerTodas();
    this.recientes.update((l) => l.map((n) => ({ ...n, leida: true })));
    this.noLeidas.set(0);
  }
}
