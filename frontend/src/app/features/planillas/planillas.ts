import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ShellService } from '@shared/layout/shell.service';

/**
 * Entrada del modulo de planillas (Inc 28, cimientos). Solo llega aqui quien tiene el modulo activo y planilla.ver
 * confirmado (moduloGuard + permisoGuard; la API exige lo mismo). Las pantallas de calculo llegan en tareas siguientes.
 */
@Component({
  selector: 'g360-planillas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="ph">
      <div>
        <h1>Planillas</h1>
        <div class="sub">C\u00e1lculo de planillas de la instituci\u00f3n</div>
      </div>
    </div>
    <div class="card"><div class="card-pad">El m\u00f3dulo est\u00e1 activo. Las funciones de c\u00e1lculo se habilitar\u00e1n pr\u00f3ximamente.</div></div>
  `,
})
export class PlanillasComponent implements OnInit {
  private readonly shell = inject(ShellService);

  ngOnInit(): void {
    this.shell.migas.set(['Planillas']);
  }
}
