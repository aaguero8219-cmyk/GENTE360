import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AtestadosApi, ItemBandeja } from '@core/api/atestados.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

const TAMANO = 20;

type AccionMotivo = 'rechazar' | 'subsanar';

/** Bandeja del verificador: atestados pendientes de la poblacion visible, con acciones por fila. */
@Component({
  selector: 'g360-bandeja-atestados',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja-atestados.html',
})
export class BandejaAtestadosComponent implements OnInit {
  private readonly api = inject(AtestadosApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly pagina = signal(1);
  protected readonly items = signal<ItemBandeja[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly sinPermiso = signal(false);
  protected readonly enviando = signal(false);
  protected readonly motivoPara = signal<{ item: ItemBandeja; accion: AccionMotivo } | null>(null);

  /** Una clave por (atestado, accion): Angular recrea el formulario al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const m = this.motivoPara(); return m ? [m.item.tipo + m.item.id + m.accion] : []; });
  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Verificaci\u00f3n de atestados']);
    void this.cargar();
  }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected etiquetaTipo(t: string): string {
    const m: Record<string, string> = {
      grado: 'Grado acad\u00e9mico', certificacion: 'Certificaci\u00f3n', capacitacion: 'Capacitaci\u00f3n',
      experiencia: 'Experiencia', idioma: 'Idioma',
    };
    return m[t] ?? t;
  }

  protected etiquetaEstado(e: string): string { return e === 'EnRevision' ? 'En revisi\u00f3n' : e; }

  protected async tomar(i: ItemBandeja): Promise<void> {
    await this.ejecutar(() => this.api.tomar(i.personaId, i.tipo, i.id));
  }

  protected async verificar(i: ItemBandeja): Promise<void> {
    await this.ejecutar(() => this.api.verificar(i.personaId, i.tipo, i.id));
  }

  protected abrirMotivo(item: ItemBandeja, accion: AccionMotivo): void {
    this.errorAccion.set('');
    this.motivoPara.set({ item, accion });
  }

  protected cerrarMotivo(): void { this.motivoPara.set(null); this.errorAccion.set(''); }

  protected async confirmarMotivo(motivo: string): Promise<void> {
    const m = this.motivoPara();
    if (!m) return;
    const { item, accion } = m;
    const ok = await this.ejecutar(() => accion === 'rechazar'
      ? this.api.rechazar(item.personaId, item.tipo, item.id, motivo)
      : this.api.subsanar(item.personaId, item.tipo, item.id, motivo));
    if (ok) this.motivoPara.set(null);
  }

  /** Corre la accion y recarga; devuelve false si fallo (el mensaje queda en errorAccion). */
  private async ejecutar(accion: () => Promise<void>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.errorAccion.set(mensajeAccion(e, 'verificar atestados'));
      this.enviando.set(false);
      return false;
    }
    this.enviando.set(false);
    await this.cargar();
    return true;
  }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.api.bandeja(this.pagina(), TAMANO);
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set('No se pudo cargar la bandeja. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
