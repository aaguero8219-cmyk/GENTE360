import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DiaAlta, SaldoVacaciones, SolicitudVacaciones, VacacionesApi } from '@core/api/vacaciones.api';
import { mensajeAccion } from '@core/api/errores-api';
import { CalendarioDiasComponent } from '@shared/vacaciones/calendario-dias';
import { SaldoPeriodosComponent } from '@shared/vacaciones/saldo-periodos';
import { ReintegroDiasComponent } from '@shared/vacaciones/reintegro-dias';
import { ShellService } from '@shared/layout/shell.service';

/** Autoservicio de vacaciones: saldo, nueva solicitud y mis solicitudes (con cancelar). */
@Component({
  selector: 'g360-mis-vacaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, CalendarioDiasComponent, SaldoPeriodosComponent, ReintegroDiasComponent],
  templateUrl: './mis-vacaciones.html',
})
export class MisVacacionesComponent implements OnInit {
  private readonly api = inject(VacacionesApi);
  private readonly shell = inject(ShellService);

  protected readonly saldo = signal<SaldoVacaciones | null>(null);
  protected readonly solicitudes = signal<SolicitudVacaciones[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly dias = signal<DiaAlta[]>([]);
  /** Madre sobre la que se esta armando un reintegro (su formulario se abre bajo la fila). */
  protected readonly reintegrando = signal<SolicitudVacaciones | null>(null);
  protected readonly errorReintegro = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis vacaciones']);
    void this.cargar();
  }

  protected puedeCancelar(s: SolicitudVacaciones): boolean { return s.estado === 'Solicitada'; }

  protected puedeReintegrar(s: SolicitudVacaciones): boolean { return s.estado === 'Aprobada' && (s.tipo ?? 'Madre') === 'Madre' && !!s.dias?.length; }

  protected abrirReintegro(s: SolicitudVacaciones): void {
    this.errorReintegro.set('');
    this.reintegrando.set(this.reintegrando()?.id === s.id ? null : s);
  }

  protected async reintegrar(madre: SolicitudVacaciones, dias: DiaAlta[]): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.errorReintegro.set('');
    this.enviando.set(true);
    try {
      await this.api.crearReintegroMio(madre.id, { dias });
      this.reintegrando.set(null);
      this.exito.set('Su reintegro fue registrado y qued\u00f3 pendiente de aprobaci\u00f3n.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.errorReintegro.set(mensajeAccion(e, 'solicitar el reintegro'));
      this.enviando.set(false);
    }
  }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    if (!this.dias().length) { this.error.set('Marque en el calendario al menos un d\u00eda de vacaciones.'); return; }
    this.enviando.set(true);
    try {
      await this.api.crearMia({ dias: this.dias() });
      this.dias.set([]);
      this.exito.set('Su solicitud fue registrada y qued\u00f3 pendiente de aprobaci\u00f3n.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'solicitar vacaciones'));
      this.enviando.set(false);
    }
  }

  protected async cancelar(s: SolicitudVacaciones): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.cancelarMia(s.id);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cancelar la solicitud'));
      this.enviando.set(false);
    }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const [saldo, sols] = await Promise.all([this.api.miSaldo(), this.api.misSolicitudes()]);
      this.saldo.set(saldo);
      this.solicitudes.set(sols);
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus vacaciones'));
    } finally {
      this.cargando.set(false);
    }
  }
}
