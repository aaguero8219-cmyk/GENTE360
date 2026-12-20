import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { ClasificacionPlaza, CondicionPlaza, PlazasApi, clasificacionParaEnviar } from '@core/api/plazas.api';
import { ShellService } from '@shared/layout/shell.service';
import { ClasificacionCamposComponent } from './clasificacion-campos';

/** Alta de una plaza presupuestada (exige plazas.gestionar). */
@Component({
  selector: 'g360-plaza-form',
  imports: [FormsModule, RouterLink, ClasificacionCamposComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plaza-form.html',
})
export class PlazaFormComponent implements OnInit {
  private readonly api = inject(PlazasApi);
  private readonly router = inject(Router);
  private readonly shell = inject(ShellService);

  protected readonly numero = signal('');
  protected readonly clase = signal('');
  protected readonly jornada = signal('');
  protected readonly condicion = signal<CondicionPlaza>('Propiedad');
  protected readonly unidad = signal('');
  protected readonly categoria = signal('');
  protected readonly monto = signal('');
  protected readonly partida = signal('');
  protected readonly clasif = signal<ClasificacionPlaza>({});
  protected readonly justificacion = signal('');
  protected readonly error = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly enviando = signal(false);

  ngOnInit(): void { this.shell.migas.set(['Gesti\u00f3n Humana', 'Plazas', 'Nueva plaza']); }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    const falta: string[] = [];
    if (!this.numero().trim()) falta.push('El n\u00famero es obligatorio.');
    if (!this.clase().trim()) falta.push('La clase es obligatoria.');
    if (!this.jornada().trim()) falta.push('La jornada es obligatoria.');
    if (!this.justificacion().trim()) falta.push('La justificaci\u00f3n es obligatoria.');
    const u = this.unidad().trim();
    if (u && (!Number.isInteger(Number(u)) || Number(u) <= 0)) falta.push('La unidad debe ser un n\u00famero entero positivo.');
    const m = this.monto().trim();
    if (m && (Number.isNaN(Number(m)) || Number(m) < 0)) falta.push('El monto base no puede ser negativo.');
    this.faltantes.set(falta);
    if (falta.length) return;

    this.enviando.set(true);
    try {
      const p = await this.api.crear({
        numero: this.numero().trim(), clase: this.clase().trim(), jornada: this.jornada().trim(), condicion: this.condicion(),
        unidadId: u ? Number(u) : null, categoriaSalarial: this.categoria().trim() || null,
        montoBase: m ? Number(m) : null, partida: this.partida().trim() || null, justificacion: this.justificacion().trim(),
        ...clasificacionParaEnviar(this.clasif()),
      });
      await this.router.navigate(['/plazas', p.id]);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'crear plazas'));
    } finally {
      this.enviando.set(false);
    }
  }
}
