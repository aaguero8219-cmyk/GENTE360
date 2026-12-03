import { ChangeDetectionStrategy, Component, OnInit, computed, inject } from '@angular/core';
import { PushService } from '@core/notificaciones/push.service';

/** Interruptor "Activar notificaciones" (Web Push). Degrada con texto explicativo si no hay soporte o permiso. */
@Component({
  selector: 'g360-activar-push',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './activar-push.html',
})
export class ActivarPushComponent implements OnInit {
  protected readonly push = inject(PushService);
  protected readonly activo = computed(() => this.push.estado() === 'activo');
  protected readonly bloqueado = computed(() => ['no-soportado', 'denegado', 'sin-configurar'].includes(this.push.estado()));

  ngOnInit(): void { void this.push.inicializar(); }

  protected alternar(): void {
    void (this.activo() ? this.push.desactivar() : this.push.activar());
  }
}
