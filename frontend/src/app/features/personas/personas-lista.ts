import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PersonasApi, Persona } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';
import { TerminologiaService } from '@core/institucion/terminologia.service';

const TAMANO = 20;

/** Directorio de personas: busqueda con espera, estado, unidad y paginacion. */
@Component({
  selector: 'g360-personas-lista',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './personas-lista.html',
})
export class PersonasListaComponent implements OnInit, OnDestroy {
  private readonly api = inject(PersonasApi);
  private readonly shell = inject(ShellService);
  protected readonly term = inject(TerminologiaService);
  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private temporizadorUnidad: ReturnType<typeof setTimeout> | undefined;
  private peticion = 0;

  protected readonly estados = [
    { valor: '', texto: 'Todas' },
    { valor: 'Activo', texto: 'Activas' },
    { valor: 'Preingreso', texto: 'Preingreso' },
    { valor: 'Pasivo', texto: 'Pasivas' },
  ];

  protected readonly texto = signal('');
  protected readonly estado = signal('Activo');
  protected readonly unidad = signal('');
  protected readonly pagina = signal(1);
  protected readonly items = signal<Persona[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');

  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Personas']);
    void this.cargar();
  }

  ngOnDestroy(): void { this.cancelarEsperas(); }

  private cancelarEsperas(): void {
    clearTimeout(this.temporizador);
    clearTimeout(this.temporizadorUnidad);
  }

  protected alEscribir(v: string): void {
    this.texto.set(v);
    this.cancelarEsperas();
    this.temporizador = setTimeout(() => { this.pagina.set(1); void this.cargar(); }, 300);
  }

  protected elegirEstado(v: string): void { this.cancelarEsperas(); this.estado.set(v); this.pagina.set(1); void this.cargar(); }

  protected alCambiarUnidad(v: string): void {
    this.unidad.set(v);
    this.cancelarEsperas();
    this.temporizadorUnidad = setTimeout(() => { this.pagina.set(1); void this.cargar(); }, 300);
  }

  protected ir(delta: number): void { this.cancelarEsperas(); this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected iniciales(p: Persona): string {
    return ((p.nombre[0] ?? '') + (p.primerApellido[0] ?? '')).toUpperCase();
  }

  protected claseEstado(e: string): string {
    return e === 'Activo' ? 'b-ok' : e === 'Pasivo' ? 'b-gris' : 'b-av';
  }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    const u = Number(this.unidad());
    try {
      const r = await this.api.listar({
        q: this.texto().trim() || undefined,
        estado: this.estado() || undefined,
        unidadId: this.unidad().trim() && Number.isFinite(u) ? u : undefined,
        pagina: this.pagina(),
        tamano: TAMANO,
      });
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      this.error.set('No se pudo cargar el directorio de personas. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
