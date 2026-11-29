import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer } from '@angular/platform-browser';
import { MfaApi } from '@core/api/mfa.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

type Fase = 'cargando' | 'inactivo' | 'enrolando' | 'activo' | 'desactivando';

/** Mi portal: autoservicio de la verificacion en dos pasos (enrolar, confirmar, desactivar). */
@Component({
  selector: 'g360-portal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './portal.html',
})
export class PortalComponent implements OnInit {
  private readonly api = inject(MfaApi);
  private readonly shell = inject(ShellService);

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

  /** Secreto en grupos de 4 para teclearlo a mano. */
  protected readonly secretoFormateado = computed(() => this.secreto().replace(/(.{4})/g, '$1 ').trim());

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi portal']);
    void this.cargar();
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
