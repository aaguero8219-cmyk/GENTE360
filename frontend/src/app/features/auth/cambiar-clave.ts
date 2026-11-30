import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { CuentaApi } from '@core/api/cuenta.api';
import { mensajeAccion } from '@core/api/errores-api';
import { SesionStore } from '@core/auth/sesion.store';

/** Cambio de clave obligatorio (primer ingreso o clave temporal). Sin cascaron. */
@Component({
  selector: 'g360-cambiar-clave',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './cambiar-clave.html',
})
export class CambiarClaveComponent {
  private readonly cuenta = inject(CuentaApi);
  private readonly sesion = inject(SesionStore);
  private readonly router = inject(Router);

  protected readonly claveActual = signal('');
  protected readonly claveNueva = signal('');
  protected readonly confirmar = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  protected salir(): void {
    this.sesion.salir();
    void this.router.navigate(['/login']);
  }

  protected async cambiar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    if (this.claveNueva().length < 10) {
      this.error.set('La nueva contrase\u00f1a debe tener al menos 10 caracteres.');
      return;
    }
    if (this.claveNueva() !== this.confirmar()) {
      this.error.set('La confirmaci\u00f3n no coincide con la nueva contrase\u00f1a.');
      return;
    }
    this.enviando.set(true);
    try {
      const res = await this.cuenta.cambiarClave(this.claveActual(), this.claveNueva());
      this.sesion.entrar(res.token);
      await this.router.navigate(['/']);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cambiar la contrase\u00f1a'));
    } finally {
      this.enviando.set(false);
    }
  }
}
