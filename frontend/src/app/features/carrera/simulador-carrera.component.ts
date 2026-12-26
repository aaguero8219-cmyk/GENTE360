import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, Simulacion } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';

interface CursoFila { modalidad: string; horas: string; nombre: string }
interface GradoFila { nivel: string; origen: string; requisito: boolean; nombre: string }

/** Simulador de puntos (HU-CAR): estima con cursos/grados hipoteticos; no persiste ni es un reconocimiento (el servidor devuelve el aviso). */
@Component({
  selector: 'g360-simulador-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './simulador-carrera.component.html',
})
export class SimuladorCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly tipo = signal('Ajuste');
  protected readonly cursos = signal<CursoFila[]>([]);
  protected readonly grados = signal<GradoFila[]>([]);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly resultado = signal<Simulacion | null>(null);
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;
  protected readonly puedeSimular = computed(() => (this.cursos().length + this.grados().length) > 0 && !this.enviando());

  ngOnInit(): void { this.shell.migas.set(['Autoservicio', 'Mi expediente', 'Simulador de carrera profesional']); }

  protected agregarCurso(): void { this.cursos.update((c) => [...c, { modalidad: 'Aprovechamiento', horas: '', nombre: '' }]); }
  protected agregarGrado(): void { this.grados.update((g) => [...g, { nivel: 'Bachillerato', origen: '', requisito: false, nombre: '' }]); }
  protected quitarCurso(i: number): void { this.cursos.update((c) => c.filter((_, k) => k !== i)); }
  protected quitarGrado(i: number): void { this.grados.update((g) => g.filter((_, k) => k !== i)); }
  protected editarCurso(i: number, campo: keyof CursoFila, valor: string): void { this.cursos.update((c) => c.map((f, k) => k === i ? { ...f, [campo]: valor } : f)); }
  protected editarGrado(i: number, campo: keyof GradoFila, valor: string | boolean): void { this.grados.update((g) => g.map((f, k) => k === i ? { ...f, [campo]: valor } : f)); }

  protected async simular(): Promise<void> {
    if (!this.puedeSimular()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      this.resultado.set(await this.api.simular({
        tipo: this.tipo(),
        cursos: this.cursos().map((c) => ({ modalidad: c.modalidad, horas: Number(c.horas), nombre: c.nombre.trim() || null })),
        grados: this.grados().map((g) => ({ nivel: g.nivel, origen: g.nivel === 'Licenciatura' ? g.origen || null : null, esRequisitoDelPuesto: g.requisito, nombre: g.nombre.trim() || null })),
      }));
    } catch (e) { this.error.set(mensajeAccion(e, 'simular')); } finally { this.enviando.set(false); }
  }
}
