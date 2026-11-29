import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { BitacoraApi, EntradaBitacora } from '@core/api/bitacora.api';
import { ShellService } from '@shared/layout/shell.service';

const TAMANO = 20;

/** Bitacora de seguridad: lectura paginada con filtros por entidad y rango de fechas. */
@Component({
  selector: 'g360-seguridad',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './seguridad.html',
})
export class SeguridadComponent implements OnInit {
  private readonly api = inject(BitacoraApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly entidad = signal('');
  protected readonly desdeFecha = signal('');
  protected readonly hastaFecha = signal('');
  protected readonly pagina = signal(1);
  protected readonly items = signal<EntradaBitacora[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly sinPermiso = signal(false);

  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Seguridad y bit\u00e1cora']);
    void this.cargar();
  }

  protected filtrar(): void { this.pagina.set(1); void this.cargar(); }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  private inicioDia(f: string): string | undefined { return f ? new Date(f + 'T00:00:00').toISOString() : undefined; }
  private finDia(f: string): string | undefined { return f ? new Date(f + 'T23:59:59.999').toISOString() : undefined; }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.api.listar({
        pagina: this.pagina(), tamano: TAMANO,
        entidad: this.entidad().trim() || undefined,
        desde: this.inicioDia(this.desdeFecha()), hasta: this.finDia(this.hastaFecha()),
      });
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set('No se pudo cargar la bit\u00e1cora. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
