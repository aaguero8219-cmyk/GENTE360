import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { Incapacidad, IncapacidadesRegistroApi } from '@core/api/incapacidades.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

/** Autoservicio de incapacidades: consulta de solo lectura de las propias (el registro lo hace Gestion Humana). */
@Component({
  selector: 'g360-mis-incapacidades',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './mis-incapacidades.html',
})
export class MisIncapacidadesComponent implements OnInit {
  private readonly api = inject(IncapacidadesRegistroApi);
  private readonly shell = inject(ShellService);

  protected readonly incapacidades = signal<Incapacidad[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis incapacidades']);
    void this.cargar();
  }

  protected fecha(iso: string): string {
    const [a, m, d] = iso.split('-');
    return `${d}/${m}/${a}`;
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.incapacidades.set(await this.api.mias());
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus incapacidades'));
    } finally {
      this.cargando.set(false);
    }
  }
}
