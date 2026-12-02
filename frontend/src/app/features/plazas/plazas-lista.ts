import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { PlazaFila, PlazasApi } from '@core/api/plazas.api';
import { ShellService } from '@shared/layout/shell.service';

const TAMANO = 25;

/** Listado de plazas con filtros por numero, clase, estado y ocupacion. */
@Component({
  selector: 'g360-plazas-lista',
  imports: [FormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plazas-lista.html',
})
export class PlazasListaComponent implements OnInit {
  private readonly api = inject(PlazasApi);
  private readonly shell = inject(ShellService);
  protected readonly puedeGestionar = inject(Autorizacion).tienePermiso('plazas.gestionar');

  protected readonly items = signal<PlazaFila[]>([]);
  protected readonly total = signal(0);
  protected readonly pagina = signal(1);
  protected readonly numero = signal('');
  protected readonly clase = signal('');
  protected readonly estado = signal('');
  protected readonly ocupacion = signal('');
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Plazas', 'Listado']);
    void this.cargar();
  }

  protected buscar(): void {
    this.pagina.set(1);
    void this.cargar();
  }

  protected cambiarPagina(delta: number): void {
    this.pagina.update((p) => Math.max(1, p + delta));
    void this.cargar();
  }

  protected hayMas(): boolean { return this.pagina() * TAMANO < this.total(); }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.api.listar({
        numero: this.numero().trim() || undefined, clase: this.clase().trim() || undefined,
        estado: (this.estado() || undefined) as 'Activa' | 'Congelada' | 'Eliminada' | undefined,
        ocupacion: this.ocupacion() || undefined, pagina: this.pagina(), tamano: TAMANO,
      });
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver las plazas'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected claseEstado(e: string): string {
    return e === 'Activa' ? 'b-ok' : e === 'Congelada' ? 'b-av' : 'b-gris';
  }
}
