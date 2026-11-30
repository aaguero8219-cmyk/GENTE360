import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';

/** Captura del motivo de un rechazo o de una solicitud de subsanacion (1 a 1000 caracteres). */
@Component({
  selector: 'g360-motivo-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './motivo-form.html',
})
export class MotivoFormComponent {
  readonly titulo = input('Motivo');
  readonly etiquetaAccion = input('Confirmar');
  readonly enviando = input(false);
  readonly error = input('');
  readonly confirmado = output<string>();
  readonly cancelado = output<void>();

  protected readonly motivo = signal('');
  protected readonly faltantes = signal<string[]>([]);

  protected confirmar(): void {
    const m = this.motivo().trim();
    const falta: string[] = [];
    if (!m) falta.push('El motivo es obligatorio.');
    else if (m.length > 1000) falta.push('El motivo admite 1000 caracteres como m\u00e1ximo.');
    this.faltantes.set(falta);
    if (falta.length) return;
    this.confirmado.emit(m);
  }
}
