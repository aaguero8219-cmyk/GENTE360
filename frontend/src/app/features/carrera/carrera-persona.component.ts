import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { CarreraService, LineaTiempo, MiCarrera } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

/**
 * Puntos, saldo de horas y linea de tiempo de una persona. La usan Mi carrera (solo consulta) y el expediente; con <code>gestiona</code> ofrece
 * marcar sin vencimiento los puntos vigentes anteriores al corte de la Ley 9635.
 */
@Component({
  selector: 'g360-carrera-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './carrera-persona.component.html',
})
export class CarreraPersonaComponent {
  private readonly api = inject(CarreraService);

  readonly datos = input.required<MiCarrera>();
  readonly gestiona = input(false);
  /** Fecha de corte de la institucion (AAAA-MM-DD); vacia = no se ofrece la accion. */
  readonly fechaCorte = input('');
  readonly cambiada = output<void>();

  protected readonly abierto = signal<number | null>(null);
  protected readonly documentos = signal<{ id: number; nombre: string }[]>([]);
  protected readonly norma = signal('');
  protected readonly documento = signal('');
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  protected puedeMarcar(l: LineaTiempo): boolean {
    return l.estado === 'Vigente' && !l.sinVencimiento && !!this.fechaCorte() && l.rige.slice(0, 10) < this.fechaCorte();
  }

  protected async abrir(id: number): Promise<void> {
    this.abierto.set(id);
    this.norma.set(''); this.documento.set(''); this.error.set(''); this.aviso.set('');
    try { this.documentos.set(await this.api.documentosPersona(this.datos().personaId)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar los documentos de la persona')); }
  }

  protected async marcar(id: number): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      const r = await this.api.marcarSinVencimiento(id, this.norma().trim(), Number(this.documento()));
      this.aviso.set(r.estado === 'Marcado' ? 'Los puntos quedaron sin vencimiento.'
        : 'Hay una interrupci\u00f3n en los nombramientos de la persona: los puntos quedaron En revisi\u00f3n y conservan su vencimiento.');
      this.abierto.set(null);
      this.cambiada.emit();
    } catch (e) { this.error.set(mensajeAccion(e, 'marcar los puntos sin vencimiento')); } finally { this.enviando.set(false); }
  }
}
