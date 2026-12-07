import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ShellService } from '@shared/layout/shell.service';
import { MarcarComponent } from './marcar';

/** Pagina de escritorio que aloja el componente reutilizable de marca (la app movil usa MarcarComponent directo). */
@Component({
  selector: 'g360-marcar-pagina',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MarcarComponent],
  template: `
    <div class="ph"><div><h1>Marcar asistencia</h1><div class="sub">Registre su entrada y su salida</div></div></div>
    <g360-marcar />
  `,
})
export class MarcarPaginaComponent implements OnInit {
  private readonly shell = inject(ShellService);
  ngOnInit(): void { this.shell.migas.set(['Autoservicio', 'Marcar asistencia']); }
}
