import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AccionesPersonalApi, CLASES_SALARIALES, ItemBandejaAccion, textoNoAprobada } from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

const TAMANO = 20;

interface ResumenLote { aprobadas: number; pendientesAplicar: number; noAprobadas: { id: number; persona: string; texto: string }[] }

/** Bandeja del aprobador: acciones de personal pendientes de su nivel (la API filtra). */
@Component({
  selector: 'g360-bandeja-acciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent],
  templateUrl: './bandeja.html',
})
export class BandejaAccionesComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly etiquetaSel = (sufijo: string) => 'Seleccionar la acci\u00f3n ' + sufijo;
  protected readonly pagina = signal(1);
  protected readonly items = signal<ItemBandejaAccion[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<ItemBandejaAccion | null>(null);
  /** Inc 38: acciones salariales marcadas para aprobar en lote (una sola confirmacion de clave). */
  protected readonly seleccion = signal<ReadonlySet<number>>(new Set());
  protected readonly resumenLote = signal<ResumenLote | null>(null);
  protected readonly haySeleccion = computed(() => this.seleccion().size > 0);
  protected readonly hayDeLote = computed(() => this.items().some((i) => this.deLote(i)));

  /** Una clave por solicitud: Angular recrea el formulario al cambiar de fila y arranca limpio. */
  protected readonly claveMotivo = computed(() => { const r = this.rechazando(); return r ? ['r' + r.id] : []; });
  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Acciones de personal', 'Bandeja']);
    void this.cargar();
  }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected async aprobar(i: ItemBandejaAccion): Promise<void> {
    this.resumenLote.set(null);
    await this.ejecutar(() => this.api.aprobar(i.id));
  }

  protected deLote(i: ItemBandejaAccion): boolean { return CLASES_SALARIALES.includes(i.clase); }

  protected alternar(id: number, marcada: boolean): void {
    this.seleccion.update((s) => {
      const n = new Set(s);
      if (marcada) n.add(id); else n.delete(id);
      return n;
    });
  }

  /** Aprueba las marcadas con una confirmacion de clave; lista las que no se aprobaron con su motivo (nunca el codigo). */
  protected async aprobarSeleccionadas(): Promise<void> {
    const ids = [...this.seleccion()].sort((a, b) => a - b);
    if (!ids.length) return;
    const nombres = new Map(this.items().map((i) => [i.id, i.personaNombre]));
    this.resumenLote.set(null);
    await this.ejecutar(async () => {
      const r = await this.api.aprobarLote(ids);
      const aprobadas = r.resultados.filter((x) => x.codigo === 'aprobada');
      this.resumenLote.set({
        aprobadas: aprobadas.length,
        pendientesAplicar: aprobadas.filter((x) => x.estado === 'FirmadaPendienteAplicar').length,
        noAprobadas: r.resultados.filter((x) => x.codigo !== 'aprobada')
          .map((x) => ({ id: x.id, persona: nombres.get(x.id) ?? `Acci\u00f3n ${x.id}`, texto: textoNoAprobada(x.codigo) })),
      });
    });
  }

  protected textoAprobadas(n: number): string {
    return n === 1 ? 'Se aprob\u00f3 1 acci\u00f3n.' : `Se aprobaron ${n} acciones.`;
  }

  protected abrirRechazo(i: ItemBandejaAccion): void { this.errorAccion.set(''); this.rechazando.set(i); }
  protected cerrarRechazo(): void { this.rechazando.set(null); this.errorAccion.set(''); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const i = this.rechazando();
    if (!i) return;
    if (await this.ejecutar(() => this.api.rechazar(i.id, motivo))) this.rechazando.set(null);
  }

  /** Corre la accion y recarga; devuelve false si fallo (el mensaje queda en errorAccion). */
  private async ejecutar(accion: () => Promise<unknown>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'resolver acciones de personal'));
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
      const r = await this.api.misBandeja(this.pagina(), TAMANO);
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
      this.seleccion.set(new Set());
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      this.error.set(e instanceof HttpErrorResponse && e.status === 403
        ? 'No tiene permiso para consultar la bandeja de acciones de personal.'
        : 'No se pudo cargar la bandeja. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
