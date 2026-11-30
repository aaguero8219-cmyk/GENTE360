import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '@core/auth/auth.service';
import { SesionStore } from '@core/auth/sesion.store';
import { mensajeError } from './mensaje-error';

/** Segundo factor: confirma el codigo del reto emitido por /auth/login. Sin cascaron. */
@Component({
  selector: 'g360-mfa',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './mfa.html',
})
export class MfaComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly sesion = inject(SesionStore);

  protected readonly reto = this.auth.retoPendiente;
  protected readonly codigo = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  protected async confirmar(): Promise<void> {
    const reto = this.reto();
    if (!reto || this.enviando()) return;
    this.error.set('');
    this.enviando.set(true);
    try {
      await this.auth.confirmarMfa(reto, this.codigo().trim());
      await this.router.navigate([this.sesion.debeCambiarClave() ? '/cambiar-clave' : '/']);
    } catch (e) {
      this.error.set(mensajeError(e, 'El c\u00f3digo es incorrecto o venci\u00f3. Intente de nuevo.'));
    } finally {
      this.enviando.set(false);
    }
  }
}
