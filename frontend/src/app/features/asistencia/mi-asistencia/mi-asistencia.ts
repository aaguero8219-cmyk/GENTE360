import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AsistenciaApi, ResultadoDia } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, etiquetaEstado, hhmm, hoyCR } from '../asistencia-util';

const MESES = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];
const p2 = (n: number) => String(n).padStart(2, '0');

/** Mi asistencia: estado diario del mes (calculado por el servidor) con navegacion entre meses. */
@Component({
  selector: 'g360-mi-asistencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './mi-asistencia.html',
})
export class MiAsistenciaComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);

  private readonly hoy = hoyCR();
  protected readonly anio = signal(Number(this.hoy.slice(0, 4)));
  protected readonly mes = signal(Number(this.hoy.slice(5, 7)));
  protected readonly dias = signal<ResultadoDia[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');

  protected readonly titulo = computed(() => `${MESES[this.mes() - 1]} de ${this.anio()}`);
  protected readonly etiqueta = etiquetaEstado;
  protected readonly clase = claseEstado;
  protected readonly hhmm = hhmm;

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi asistencia']);
    void this.cargar();
  }

  protected cambiarMes(delta: number): void {
    const m = this.mes() - 1 + delta;
    this.anio.update(a => a + Math.floor(m / 12));
    this.mes.set(((m % 12) + 12) % 12 + 1);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    const a = this.anio(), m = this.mes();
    const ultimo = new Date(a, m, 0).getDate();
    try {
      const r = await this.api.miAsistencia(`${a}-${p2(m)}-01`, `${a}-${p2(m)}-${p2(ultimo)}`);
      this.dias.set(r.dias);
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar su asistencia'));
    } finally {
      this.cargando.set(false);
    }
  }
}
