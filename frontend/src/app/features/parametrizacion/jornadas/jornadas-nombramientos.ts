import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ExpedienteAcciones, GrupoSinJornada, JornadaOpcion, porcentajeJornada } from '@core/api/expediente.api';
import { ShellService } from '@shared/layout/shell.service';

const normal = (s: string): string => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').trim().toLowerCase();

/** Asigna la jornada del catalogo a los nombramientos que solo la tienen como texto. Sugiere por nombre, pero una persona confirma cada grupo. */
@Component({
  selector: 'g360-jornadas-nombramientos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './jornadas-nombramientos.html',
})
export class JornadasNombramientosComponent implements OnInit {
  private readonly api = inject(ExpedienteAcciones);
  private readonly shell = inject(ShellService);

  protected readonly grupos = signal<GrupoSinJornada[]>([]);
  protected readonly jornadas = signal<JornadaOpcion[]>([]);
  protected readonly elegidas = signal<Record<string, string>>({});
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Jornada de nombramientos']);
    void this.cargar();
  }

  protected etiqueta(j: JornadaOpcion): string { return `${j.nombre} (${j.proporcion == null ? 'sin confirmar' : porcentajeJornada(j.proporcion) + ' %'})`; }
  protected elegir(texto: string, id: string): void { this.elegidas.update((e) => ({ ...e, [texto]: id })); }

  private async cargar(): Promise<void> {
    try {
      const [grupos, jornadas] = await Promise.all([this.api.sinJornada(), this.api.jornadas()]);
      this.grupos.set(grupos);
      this.jornadas.set(jornadas);
      const sugeridas: Record<string, string> = {};
      for (const g of grupos) {
        const j = jornadas.find((x) => x.proporcion != null && [x.nombre, x.codigo].some((n) => normal(n) === normal(g.texto)));
        sugeridas[g.texto] = j ? String(j.id) : '';
      }
      this.elegidas.set(sugeridas);
    } catch (e) { this.error.set(mensajeAccion(e, 'consultar los nombramientos sin jornada')); } finally { this.cargando.set(false); }
  }

  protected async asignar(g: GrupoSinJornada): Promise<void> {
    const id = Number(this.elegidas()[g.texto]);
    if (!id || this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    this.exito.set('');
    try {
      const r = await this.api.asignarJornada(g.texto, id);
      this.exito.set(`Jornada asignada a ${r.nombramientos} nombramiento(s) y ${r.plazas} plaza(s) con el texto \u00ab${g.texto}\u00bb.`);
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'asignar la jornada')); } finally { this.enviando.set(false); }
  }
}
