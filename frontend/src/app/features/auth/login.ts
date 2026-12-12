import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { SesionStore } from '@core/auth/sesion.store';
import { AuthService } from '@core/auth/auth.service';
import { environment } from '@env/environment';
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
  private readonly sesion = inject(SesionStore);

  protected readonly correo = signal('');
  protected readonly contrasena = signal('');
  protected readonly institucion = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  /** Accesos de un clic por perfil (solo build de demo/dev; vacio en produccion). */
  protected readonly perfilesDemo = environment.demo ?? [];

  /** Entra directo con las credenciales de un perfil demo. */
  protected entrarComo(correo: string, contrasena: string, institucion: string): void {
    this.correo.set(correo);
    this.contrasena.set(contrasena);
    this.institucion.set(institucion);
    void this.ingresar();
  }

  protected async ingresar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.enviando.set(true);
    try {
      const res = await this.auth.login(this.correo().trim(), this.contrasena(), this.institucion().trim() || undefined);
      if (res.requiereMfa) {
        await this.router.navigate(['/mfa']);
      } else if (this.sesion.haySesion()) {
        await this.router.navigate([this.sesion.debeCambiarClave() ? '/cambiar-clave' : '/']);
      } else {
        this.error.set('No se pudo iniciar la sesion. Intente de nuevo.');
      }
    } catch (e) {
      this.error.set(mensajeError(e, 'Credenciales o c\u00f3digo de instituci\u00f3n incorrectos.'));
    } finally {
      this.enviando.set(false);
    }
  }
}
