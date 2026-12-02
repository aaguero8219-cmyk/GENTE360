import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { EquipoApi, EquipoPagina, EquipoResumen, PlazaDotacionEquipo, VencimientosEquipo } from '@core/api/equipo.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

/** Tablero de jefatura: dotacion y vacaciones del equipo, roster, pendientes y proximos vencimientos. */
@Component({
  selector: 'g360-mi-equipo',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './mi-equipo.html',
})
export class MiEquipoComponent implements OnInit {
  private readonly api = inject(EquipoApi);
  private readonly shell = inject(ShellService);

  protected readonly resumen = signal<EquipoResumen | null>(null);
  protected readonly roster = signal<EquipoPagina | null>(null);
  protected readonly vencimientos = signal<VencimientosEquipo | null>(null);
  protected readonly plazas = signal<PlazaDotacionEquipo[]>([]);
  protected readonly pendientes = signal(0);
  protected readonly cargando = signal(true);
  protected readonly sinEquipo = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Trabajo', 'Mi equipo']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const [r, ro, v, p, pl] = await Promise.all([
        this.api.resumen(), this.api.roster({ pagina: 1, tamano: 20 }), this.api.vencimientos(), this.api.pendientes(1, 1), this.api.plazas(),
      ]);
      this.resumen.set(r);
      this.roster.set(ro);
      this.vencimientos.set(v);
      this.pendientes.set(p.total);
      this.plazas.set(pl);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinEquipo.set(true);
      else this.error.set(mensajeAccion(e, 'ver su equipo'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected totalVencimientos(): number {
    const v = this.vencimientos();
    return (v?.nombramientos.length ?? 0) + (v?.incapacidades.length ?? 0);
  }
}
