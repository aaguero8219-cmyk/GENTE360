import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '@core/auth/auth.service';
import { mensajeError } from './mensaje-error';

/** Ingreso con correo y contrasena (codigo de institucion opcional). Sin cascaron. */
@Component({
  selector: 'g360-login',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './login.html',
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly correo = signal('');
  protected readonly contrasena = signal('');
  protected readonly institucion = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  protected async ingresar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.enviando.set(true);
    try {
      const res = await this.auth.login(this.correo().trim(), this.contrasena(), this.institucion().trim() || undefined);
      await this.router.navigate([res.requiereMfa ? '/mfa' : '/']);
    } catch (e) {
      this.error.set(mensajeError(e, 'Credenciales o código de institución incorrectos.'));
    } finally {
      this.enviando.set(false);
    }
  }
}
