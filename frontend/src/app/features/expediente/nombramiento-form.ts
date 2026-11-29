import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ExpedienteAcciones, NombramientoAlta } from '@core/api/expediente.api';

/** Alta de nombramiento; el API responde 409 si se traslapa con otro de la persona. */
@Component({
  selector: 'g360-nombramiento-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './nombramiento-form.html',
})
export class NombramientoFormComponent {
  private readonly acciones = inject(ExpedienteAcciones);

  readonly personaId = input.required<number>();
  readonly creado = output<void>();
  readonly cancelado = output<void>();

  protected readonly puesto = signal('');
  protected readonly clase = signal('');
  protected readonly especialidad = signal('');
  protected readonly unidad = signal('');
  protected readonly jornada = signal('');
  protected readonly condicion = signal('');
  protected readonly accion = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const falta: string[] = [];
    if (!this.puesto().trim()) falta.push('El puesto es obligatorio.');
    if (!this.clase().trim()) falta.push('La clase es obligatoria.');
    if (!this.jornada().trim()) falta.push('La jornada es obligatoria.');
    if (!this.condicion()) falta.push('La condici\u00f3n es obligatoria.');
    const u = this.unidad().trim();
    if (u && (!Number.isInteger(Number(u)) || Number(u) <= 0)) falta.push('La unidad debe ser un n\u00famero entero positivo.');
    if (this.desde() && this.hasta() && this.hasta() <= this.desde()) falta.push('La vigencia final debe ser posterior a la inicial.');
    this.faltantes.set(falta);
    if (falta.length) return;

    const dto: NombramientoAlta = {
      puesto: this.puesto().trim(), clase: this.clase().trim(), jornada: this.jornada().trim(), condicion: this.condicion(),
    };
    if (this.especialidad().trim()) dto.especialidad = this.especialidad().trim();
    if (u) dto.unidadId = Number(u);
    if (this.accion().trim()) dto.numeroAccionPersonal = this.accion().trim();
    if (this.desde()) dto.vigenciaDesde = this.desde();
    if (this.hasta()) dto.vigenciaHasta = this.hasta();
    this.enviando.set(true);
    try {
      await this.acciones.crearNombramiento(this.personaId(), dto);
      this.exito.set('Nombramiento registrado.');
      this.creado.emit();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar nombramientos'));
    } finally {
      this.enviando.set(false);
    }
  }
}
