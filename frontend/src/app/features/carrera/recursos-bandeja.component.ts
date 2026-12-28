import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, FilaRecurso } from './carrera.service';
import { fechaCR } from './formato';

/** Recursos contra denegatorias de carrera (carrera.resolver). Acoger consolida los puntos y pide la clave; el servidor vuelve a evaluar los requisitos. */
@Component({
  selector: 'g360-recursos-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './recursos-bandeja.component.html',
})
export class RecursosBandejaComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly vista = signal<'pendiente' | 'resuelto'>('pendiente');
  protected readonly filas = signal<FilaRecurso[]>([]);
  protected readonly cargando = signal(true);
  protected readonly abierto = signal<number | null>(null);
  protected readonly fundamento = signal('');
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly fecha = fechaCR;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Recursos de carrera']);
    void this.cargar();
  }

  protected ver(v: 'pendiente' | 'resuelto'): void { this.vista.set(v); this.abierto.set(null); this.aviso.set(''); void this.cargar(); }
  protected abrir(id: number): void { this.abierto.set(id); this.fundamento.set(''); this.error.set(''); }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try { this.filas.set(await this.api.recursos(this.vista())); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar los recursos')); } finally { this.cargando.set(false); }
  }

  protected async resolver(f: FilaRecurso, acoger: boolean): Promise<void> {
    const texto = this.fundamento().trim();
    if (!texto || this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      await (acoger ? this.api.acogerRecurso(f.id, texto) : this.api.rechazarRecurso(f.id, texto));
      this.aviso.set(`Recurso de ${f.persona} ${acoger ? 'acogido: los puntos quedaron reconocidos' : 'rechazado'}.`);
      this.abierto.set(null);
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'resolver el recurso')); } finally { this.enviando.set(false); }
  }
}
