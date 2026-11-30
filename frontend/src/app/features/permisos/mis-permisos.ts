import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SaldoTipoPermiso, SolicitudPermiso, PermisosSolicitudesApi } from '@core/api/permisos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { construirAlta, puedeCancelarPermiso, textoCantidad, textoPeriodo } from './alta-permiso';

/** Autoservicio de permisos y licencias: saldos por tipo, nueva solicitud (dias u horas segun el tipo) y seguimiento. */
@Component({
  selector: 'g360-mis-permisos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './mis-permisos.html',
})
export class MisPermisosComponent implements OnInit {
  private readonly api = inject(PermisosSolicitudesApi);
  private readonly shell = inject(ShellService);

  protected readonly saldos = signal<SaldoTipoPermiso[]>([]);
  protected readonly solicitudes = signal<SolicitudPermiso[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected readonly tipoId = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly fecha = signal('');
  protected readonly horaInicio = signal('');
  protected readonly horaFin = signal('');
  protected readonly justificacion = signal('');

  protected readonly tipo = computed(() => this.saldos().find(s => String(s.tipoPermisoId) === this.tipoId()));
  protected readonly cantidad = textoCantidad;
  protected readonly periodo = textoPeriodo;
  protected readonly puedeCancelar = (s: SolicitudPermiso) => puedeCancelarPermiso(s.estado);

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis permisos']);
    void this.cargar();
  }

  protected nombreTipo(id: number): string { return this.saldos().find(s => s.tipoPermisoId === id)?.nombre ?? '#' + id; }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const r = construirAlta(this.tipo(), {
      desde: this.desde(), hasta: this.hasta(), fecha: this.fecha(), horaInicio: this.horaInicio(),
      horaFin: this.horaFin(), justificacion: this.justificacion(),
    });
    if (!r.alta) { this.error.set(r.error!); return; }
    this.enviando.set(true);
    try {
      await this.api.crearMia(r.alta);
      for (const s of [this.desde, this.hasta, this.fecha, this.horaInicio, this.horaFin, this.justificacion]) s.set('');
      this.exito.set('Su solicitud fue registrada y qued\u00f3 pendiente de aprobaci\u00f3n.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'solicitar el permiso'));
      this.enviando.set(false);
    }
  }

  protected async cancelar(s: SolicitudPermiso): Promise<void> {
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
      const [saldos, sols] = await Promise.all([this.api.misSaldos(), this.api.misSolicitudes()]);
      this.saldos.set(saldos);
      this.solicitudes.set(sols);
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus permisos'));
    } finally {
      this.cargando.set(false);
    }
  }
}
