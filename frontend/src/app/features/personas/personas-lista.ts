import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PersonasApi, Persona } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';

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
  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private peticion = 0;

  protected readonly estados = [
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
    this.shell.migas.set(['Gestión Humana', 'Personas']);
    void this.cargar();
  }

  ngOnDestroy(): void { clearTimeout(this.temporizador); }

  protected alEscribir(v: string): void {
    this.texto.set(v);
    clearTimeout(this.temporizador);
    this.temporizador = setTimeout(() => { this.pagina.set(1); void this.cargar(); }, 300);
  }

  protected elegirEstado(v: string): void { this.estado.set(v); this.pagina.set(1); void this.cargar(); }

  protected alCambiarUnidad(v: string): void { this.unidad.set(v); this.pagina.set(1); void this.cargar(); }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(); }

  protected iniciales(p: Persona): string {
    return ((p.nombre[0] ?? '') + (p.primerApellido[0] ?? '')).toUpperCase();
  }

  protected claseEstado(e: string): string {
    return e === 'Activo' ? 'b-ok' : e === 'Pasivo' ? 'b-gris' : 'b-av';
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    const u = Number(this.unidad());
    try {
      const r = await this.api.listar({
        q: this.texto().trim() || undefined,
        estado: this.estado(),
        unidadId: this.unidad().trim() && Number.isFinite(u) ? u : undefined,
        pagina: this.pagina(),
        tamano: TAMANO,
      });
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch {
      if (id !== this.peticion) return;
      this.error.set('No se pudo cargar el directorio de personas. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
