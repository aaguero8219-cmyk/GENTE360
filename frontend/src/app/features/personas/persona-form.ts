import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PersonasApi, PersonaAlta } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';

/** Mensaje claro a partir de un error del API de alta (400 validacion, 409 duplicada). */
export function mensajeAlta(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 409) {
      return (e.error?.error as string | undefined) ?? 'Ya existe un expediente activo con esa identificación.';
    }
    if (e.status === 400) {
      const errores = e.error?.errors as Record<string, string[]> | undefined;
      const msgs = errores ? Object.values(errores).flat() : [];
      return msgs.length ? msgs.join(' ') : 'Los datos enviados no son válidos. Revise el formulario.';
    }
    if (e.status === 403) return 'No tiene permiso para crear personas.';
    if (e.status === 0) return 'No se pudo contactar al servidor. Verifique su conexión e intente de nuevo.';
  }
  return 'Ocurrió un error inesperado. Intente de nuevo.';
}

/** Alta de persona. Si la identificacion esta pasiva, el backend la reingresa. */
@Component({
  selector: 'g360-persona-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './persona-form.html',
})
export class PersonaFormComponent implements OnInit {
  private readonly api = inject(PersonasApi);
  private readonly router = inject(Router);
  private readonly shell = inject(ShellService);

  protected readonly tipo = signal('Cedula');
  protected readonly numero = signal('');
  protected readonly nombre = signal('');
  protected readonly apellido1 = signal('');
  protected readonly apellido2 = signal('');
  protected readonly correo = signal('');
  protected readonly telefono = signal('');
  protected readonly fechaIngreso = signal('');
  protected readonly unidad = signal('');
  protected readonly error = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly enviando = signal(false);

  ngOnInit(): void { this.shell.migas.set(['Gestión Humana', 'Personas', 'Nueva persona']); }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    const falta: string[] = [];
    if (!this.numero().trim()) falta.push('La identificación es obligatoria.');
    if (!this.nombre().trim()) falta.push('El nombre es obligatorio.');
    if (!this.apellido1().trim()) falta.push('El primer apellido es obligatorio.');
    const u = this.unidad().trim();
    if (u && !Number.isInteger(Number(u))) falta.push('La unidad debe ser un número.');
    this.faltantes.set(falta);
    if (falta.length) return;

    const dto: PersonaAlta = {
      tipoIdentificacion: this.tipo(),
      numeroIdentificacion: this.numero().trim(),
      nombre: this.nombre().trim(),
      primerApellido: this.apellido1().trim(),
    };
    if (this.apellido2().trim()) dto.segundoApellido = this.apellido2().trim();
    if (this.correo().trim()) dto.correo = this.correo().trim();
    if (this.telefono().trim()) dto.telefono = this.telefono().trim();
    if (this.fechaIngreso()) dto.fechaIngreso = this.fechaIngreso();
    if (u) dto.unidadId = Number(u);

    this.enviando.set(true);
    try {
      const p = await this.api.crear(dto);
      await this.router.navigate(['/personas', p.id]);
    } catch (e) {
      this.error.set(mensajeAlta(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
