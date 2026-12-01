import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import {
  AtestadosReporte, DotacionReporte, IncapacidadesReporte, PermisosReporte, ReportesApi, VacacionesReporte,
} from '@core/api/reportes.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

type Reporte = 'dotacion' | 'vacaciones' | 'permisos' | 'incapacidades' | 'atestados';

/** Tablero de Gestion Humana: resumenes de dotacion, vacaciones, permisos, incapacidades y atestados. */
@Component({
  selector: 'g360-tablero',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './tablero.html',
})
export class TableroComponent implements OnInit {
  private readonly api = inject(ReportesApi);
  private readonly shell = inject(ShellService);

  protected readonly dotacion = signal<DotacionReporte | null>(null);
  protected readonly vacaciones = signal<VacacionesReporte | null>(null);
  protected readonly permisos = signal<PermisosReporte | null>(null);
  protected readonly incapacidades = signal<IncapacidadesReporte | null>(null);
  protected readonly atestados = signal<AtestadosReporte | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Reportes']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const [d, v, p, i, a] = await Promise.all([
        this.api.dotacion(), this.api.vacaciones(), this.api.permisos(), this.api.incapacidades(), this.api.atestados(),
      ]);
      this.dotacion.set(d);
      this.vacaciones.set(v);
      this.permisos.set(p);
      this.incapacidades.set(i);
      this.atestados.set(a);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver los reportes'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected totalPermisos(): number { return (this.permisos()?.porTipo ?? []).reduce((s, t) => s + t.solicitudes, 0); }
  protected totalIncapacidades(): number { return (this.incapacidades()?.porTipo ?? []).reduce((s, t) => s + t.cantidad, 0); }

  protected async exportar(reporte: Reporte): Promise<void> {
    this.error.set('');
    try {
      switch (reporte) {
        case 'dotacion': await this.api.descargarDotacion(); break;
        case 'vacaciones': await this.api.descargarVacaciones(); break;
        case 'permisos': await this.api.descargarPermisos(); break;
        case 'incapacidades': await this.api.descargarIncapacidades(); break;
        case 'atestados': await this.api.descargarAtestados(); break;
      }
    } catch (e) {
      this.error.set(mensajeAccion(e, 'exportar el reporte'));
    }
  }
}
