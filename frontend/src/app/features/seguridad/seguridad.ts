import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ShellService } from '@shared/layout/shell.service';

/** Bitacora de seguridad: pendiente del endpoint GET /bitacora en el backend. */
@Component({
  selector: 'g360-seguridad',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './seguridad.html',
})
export class SeguridadComponent implements OnInit {
  private readonly shell = inject(ShellService);

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Seguridad y bit\u00e1cora']);
  }
}
