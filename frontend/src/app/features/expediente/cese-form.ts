import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { CeseAlta, ExpedienteAcciones } from '@core/api/expediente.api';

/** Registro de cese: la persona queda Pasiva y se conserva todo su expediente. */
@Component({
  selector: 'g360-cese-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './cese-form.html',
})
export class CeseFormComponent {
  private readonly acciones = inject(ExpedienteAcciones);

  readonly personaId = input.required<number>();
  readonly cesado = output<void>();
  readonly cancelado = output<void>();

  protected readonly motivo = signal('');
  protected readonly fecha = signal('');
  protected readonly accion = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const falta: string[] = [];
    const motivo = this.motivo().trim();
    if (!motivo) falta.push('El motivo es obligatorio.');
    else if (motivo.length > 500) falta.push('El motivo admite 500 caracteres como m\u00e1ximo.');
    if (this.accion().trim().length > 100) falta.push('El n\u00famero de acci\u00f3n de personal admite 100 caracteres como m\u00e1ximo.');
    this.faltantes.set(falta);
    if (falta.length) return;

    const dto: CeseAlta = { motivo };
    if (this.fecha()) dto.fecha = this.fecha();
    if (this.accion().trim()) dto.numeroAccionPersonal = this.accion().trim();
    this.enviando.set(true);
    try {
      await this.acciones.cesar(this.personaId(), dto);
      this.exito.set('Cese registrado. La persona queda en estado Pasivo y su expediente se conserva.');
      this.cesado.emit();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar ceses'));
    } finally {
      this.enviando.set(false);
    }
  }
}
