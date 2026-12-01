import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { DomSanitizer } from '@angular/platform-browser';
import { MfaApi } from '@core/api/mfa.api';
import { SaldoVacaciones, VacacionesApi } from '@core/api/vacaciones.api';
import { AutoservicioApi, ExpedienteResumen } from '@core/api/autoservicio.api';
import { CuentaApi } from '@core/api/cuenta.api';
import { SesionStore } from '@core/auth/sesion.store';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

type Fase = 'cargando' | 'inactivo' | 'enrolando' | 'activo' | 'desactivando';

/** Mi portal: autoservicio de la verificacion en dos pasos (enrolar, confirmar, desactivar). */
@Component({
  selector: 'g360-portal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './portal.html',
})
export class PortalComponent implements OnInit {
  private readonly api = inject(MfaApi);
  private readonly shell = inject(ShellService);
  private readonly cuenta = inject(CuentaApi);
  private readonly sesion = inject(SesionStore);
  private readonly vacaciones = inject(VacacionesApi);

  // Resumen de vacaciones (null mientras carga o si el usuario no tiene persona ligada).
  protected readonly saldoVac = signal<SaldoVacaciones | null>(null);

  // Resumen de "Mi expediente" (null mientras carga o si el usuario no tiene persona ligada: 409).
  private readonly autoservicio = inject(AutoservicioApi);
  protected readonly expediente = signal<ExpedienteResumen | null>(null);
  protected readonly expedienteCargado = signal(false);
  protected readonly nombreExpediente = computed(() => {
    const p = this.expediente()?.persona;
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : '';
  });

  protected readonly fase = signal<Fase>('cargando');
  protected readonly secreto = signal('');
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly uri = signal('');
  // otpauth:// la genera el servidor (no es entrada del usuario); sin esto Angular la reescribe a unsafe:otpauth://.
  protected readonly uriSegura = computed(() => this.sanitizer.bypassSecurityTrustUrl(this.uri()));
  protected readonly codigo = signal('');
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  // Cambio de contrasena (autoservicio voluntario).
  protected readonly claveActual = signal('');
  protected readonly claveNueva = signal('');
  protected readonly claveConfirmar = signal('');
  protected readonly errorClave = signal('');
  protected readonly exitoClave = signal('');
  protected readonly enviandoClave = signal(false);

  /** Secreto en grupos de 4 para teclearlo a mano. */
  protected readonly secretoFormateado = computed(() => this.secreto().replace(/(.{4})/g, '$1 ').trim());

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi portal']);
    void this.cargar();
    void this.cargarVacaciones();
    void this.cargarExpediente();
  }

  private async cargarExpediente(): Promise<void> {
    try { this.expediente.set(await this.autoservicio.miExpediente()); } catch { this.expediente.set(null); }
    this.expedienteCargado.set(true);
  }

  private async cargarVacaciones(): Promise<void> {
    try { this.saldoVac.set(await this.vacaciones.miSaldo()); } catch { this.saldoVac.set(null); }
  }

  private async cargar(): Promise<void> {
    try {
      const e = await this.api.estado();
      this.fase.set(e.habilitado ? 'activo' : 'inactivo');
    } catch (e) {
      this.fase.set('inactivo');
      this.error.set(mensajeAccion(e, 'consultar su verificaci\u00f3n en dos pasos'));
    }
  }

  protected async iniciar(): Promise<void> {
    await this.ejecutar(async () => {
      const r = await this.api.iniciar();
      this.secreto.set(r.secretoBase32);
      this.uri.set(r.uriProvisionamiento);
      this.codigo.set('');
      this.fase.set('enrolando');
    });
  }

  protected async confirmar(): Promise<void> {
    await this.ejecutar(async () => {
      await this.api.confirmar(this.codigo().trim());
      this.limpiarSecreto();
      this.fase.set('activo');
      this.exito.set('La verificaci\u00f3n en dos pasos qued\u00f3 activada.');
    });
  }

  protected abrirDesactivar(): void {
    this.error.set('');
    this.exito.set('');
    this.codigo.set('');
    this.fase.set('desactivando');
  }

  protected cancelarDesactivar(): void {
    this.error.set('');
    this.codigo.set('');
    this.fase.set('activo');
  }

  protected async desactivar(): Promise<void> {
    await this.ejecutar(async () => {
      await this.api.desactivar(this.codigo().trim());
      this.codigo.set('');
      this.fase.set('inactivo');
      this.exito.set('La verificaci\u00f3n en dos pasos fue desactivada.');
    });
  }

  protected async cambiarClave(): Promise<void> {
    if (this.enviandoClave()) return;
    this.errorClave.set('');
    this.exitoClave.set('');
    if (this.claveNueva().length < 10) {
      this.errorClave.set('La nueva contrase\u00f1a debe tener al menos 10 caracteres.');
      return;
    }
    if (this.claveNueva() !== this.claveConfirmar()) {
      this.errorClave.set('La confirmaci\u00f3n no coincide con la nueva contrase\u00f1a.');
      return;
    }
    this.enviandoClave.set(true);
    try {
      const res = await this.cuenta.cambiarClave(this.claveActual(), this.claveNueva());
      this.sesion.entrar(res.token);
      this.claveActual.set('');
      this.claveNueva.set('');
      this.claveConfirmar.set('');
      this.exitoClave.set('Su contrase\u00f1a fue actualizada.');
    } catch (e) {
      this.errorClave.set(mensajeAccion(e, 'cambiar la contrase\u00f1a'));
    } finally {
      this.enviandoClave.set(false);
    }
  }

  private limpiarSecreto(): void {
    this.secreto.set('');
    this.uri.set('');
    this.codigo.set('');
  }

  private async ejecutar(accion: () => Promise<void>): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await accion();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cambiar la verificaci\u00f3n en dos pasos'));
    } finally {
      this.enviando.set(false);
    }
  }
}
