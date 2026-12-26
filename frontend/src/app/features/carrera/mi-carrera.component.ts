import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, MiCarrera } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

/** Autoservicio: pesta\u00f1a "Carrera profesional" de Mi expediente (puntos, monto de referencia, vencimiento, saldo de horas, linea de tiempo). */
@Component({
  selector: 'g360-mi-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './mi-carrera.component.html',
})
export class MiCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly datos = signal<MiCarrera | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly sinPersona = signal(false);
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi expediente', 'Carrera profesional']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.datos.set(await this.api.miCarrera());
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar su carrera profesional'));
    } finally {
      this.cargando.set(false);
    }
  }
}
