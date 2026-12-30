import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Corrida, PaginaResultados, PeriodoPago, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { colones, fechaCr, mensajePlanillas } from './cifras';

const REFRESCO_MS = 3000;

/**
 * Precalculo de la planilla (Inc 35): se lanza una corrida por periodo (planilla.calcular), se ve su avance y se revisan los
 * resultados por persona. Las cifras llegan calculadas por el servidor y aqui solo se muestran. Nada de esta pantalla paga.
 */
@Component({
  selector: 'g360-planillas-precalculo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './precalculo.html',
  styles: [`.rev{background:#fff8e1}.num{text-align:right;white-space:nowrap}`],
})
export class PrecalculoComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);
  private temporizador: ReturnType<typeof setTimeout> | null = null;
  private destruido = false;
  /** Identifica la ultima consulta de resultados: las respuestas de una seleccion anterior se descartan. */
  private consulta = 0;
  private fallos = 0;
  /** Identifica la ultima consulta de corridas (cambia con el periodo). */
  private consultaCorridas = 0;

  protected readonly periodos = signal<PeriodoPago[]>([]);
  protected readonly periodoId = signal('');
  protected readonly corridas = signal<Corrida[]>([]);
  protected readonly corridaId = signal<number | null>(null);
  protected readonly pagina = signal(1);
  protected readonly alerta = signal('');
  protected readonly datos = signal<PaginaResultados | null>(null);
  /** Codigos de alerta vistos en las corridas cargadas: alimentan el filtro. */
  protected readonly codigos = signal<{ codigo: string; mensaje: string }[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly trabajando = signal(false);

  protected readonly corrida = computed(() => this.corridas().find((c) => c.id === this.corridaId()) ?? null);
  protected readonly enCurso = computed(() => this.corrida()?.estado === 'Pendiente' || this.corrida()?.estado === 'EnProceso');
  protected readonly paginas = computed(() => {
    const d = this.datos();
    return d ? Math.max(1, Math.ceil(d.totalFiltrado / d.tamanoPagina)) : 1;
  });

  protected readonly fecha = fechaCr;
  protected readonly c = colones;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.destruido = true; this.detener(); });
  }

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Prec\u00e1lculo']);
    void this.iniciar();
  }

  protected puedeCalcular(): boolean { return this.auth.tienePermiso('planilla.calcular'); }

  private async iniciar(): Promise<void> {
    try {
      const todos = await this.api.periodos();
      this.periodos.set(todos);
      this.cargando.set(false);
      const pedida = Number(this.ruta.snapshot.queryParamMap.get('corrida')) || null;
      const abiertos = todos.filter((p) => p.estado === 'Abierto');
      const inicial = abiertos[0] ?? todos[todos.length - 1];
      if (inicial) {
        this.periodoId.set(String(inicial.id));
        await this.cargarCorridas(pedida);
      }
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver el prec\u00e1lculo'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected textoPeriodo(p: PeriodoPago): string {
    return `${p.anio} \u00b7 n.\u00ba ${p.numero} (${fechaCr(p.desde)} al ${fechaCr(p.hasta)})${p.estado === 'Cerrado' ? ' \u00b7 cerrado' : ''}`;
  }

  protected periodoAbierto(): boolean {
    return this.periodos().find((p) => String(p.id) === this.periodoId())?.estado === 'Abierto';
  }

  protected async cambiarPeriodo(v: string): Promise<void> {
    this.periodoId.set(v);
    this.datos.set(null);
    this.corridas.set([]);
    this.corridaId.set(null);
    this.fallos = 0;
    this.error.set('');
    this.consulta++;
    await this.cargarCorridas(null);
  }

  private async cargarCorridas(preferida: number | null): Promise<void> {
    this.detener();
    const id = Number(this.periodoId());
    if (!id || this.destruido) return;
    const mia = ++this.consultaCorridas;
    try {
      const lista = await this.api.corridas(id);
      if (this.destruido || mia !== this.consultaCorridas) return;
      this.corridas.set(lista);
      this.cargando.set(false);
      const vigente = lista.find((x) => x.id === preferida) ?? lista.find((x) => x.estado !== 'Anulada' && x.estado !== 'Sustituida') ?? lista[0] ?? null;
      this.corridaId.set(vigente?.id ?? null);
      this.pagina.set(1);
      this.alerta.set('');
      await this.cargarResultados();
    } catch (e) {
      if (this.destruido || mia !== this.consultaCorridas) return;
      this.error.set(mensajePlanillas(e, 'ver las corridas'));
    }
  }

  protected async elegir(c: Corrida): Promise<void> {
    this.detener();
    this.corridaId.set(c.id);
    this.pagina.set(1);
    this.alerta.set('');
    await this.cargarResultados();
  }

  private async cargarResultados(): Promise<void> {
    if (this.destruido) return;
    const c = this.corrida();
    const mia = ++this.consulta;
    if (!c) { this.datos.set(null); return; }
    try {
      const d = await this.api.resultados(c.id, this.pagina(), this.alerta() || undefined);
      if (this.destruido || mia !== this.consulta) return;
      this.fallos = 0;
      this.error.set('');
      this.datos.set(d);
      this.corridas.update((l) => l.map((x) => (x.id === d.corrida.id ? d.corrida : x)));
      const vistos = new Map(this.codigos().map((a) => [a.codigo, a]));
      for (const r of d.resultados) for (const a of r.alertas) if (!vistos.has(a.codigo)) vistos.set(a.codigo, a);
      this.codigos.set([...vistos.values()]);
      this.programar();
    } catch (e) {
      if (this.destruido || mia !== this.consulta) return;
      this.error.set(mensajePlanillas(e, 'ver los resultados'));
      this.fallos++;
      this.programar();
    }
  }

  /** Mientras la corrida esta pendiente o en proceso se vuelve a consultar su avance. */
  private programar(): void {
    this.detener();
    // Acotado: tras 5 fallos seguidos se deja de insistir y la persona puede recargar.
    if (this.destruido || !this.enCurso() || this.fallos >= 5) return;
    this.temporizador = setTimeout(() => { void this.cargarResultados(); }, REFRESCO_MS * (this.fallos + 1));
  }

  private detener(): void {
    if (this.temporizador !== null) clearTimeout(this.temporizador);
    this.temporizador = null;
  }

  protected async filtrar(codigo: string): Promise<void> {
    this.alerta.set(codigo);
    this.pagina.set(1);
    await this.cargarResultados();
  }

  protected async ir(n: number): Promise<void> {
    if (n < 1 || n > this.paginas()) return;
    this.pagina.set(n);
    await this.cargarResultados();
  }

  protected async lanzar(): Promise<void> {
    const id = Number(this.periodoId());
    if (!id || !this.puedeCalcular()) return;
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      const nueva = await this.api.lanzarCorrida(id);
      this.exito.set('Prec\u00e1lculo solicitado. Se procesa en segundo plano; el avance se actualiza solo.');
      await this.cargarCorridas(nueva.id);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'lanzar el prec\u00e1lculo'));
    } finally {
      this.trabajando.set(false);
    }
  }

  protected puedeAnular(c: Corrida): boolean {
    return this.puedeCalcular() && (c.estado === 'Pendiente' || c.estado === 'Terminada');
  }

  protected async anular(c: Corrida): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      await this.api.anularCorrida(c.id);
      this.exito.set(`Corrida ${c.id} anulada.`);
      await this.cargarCorridas(null);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'anular la corrida'));
    } finally {
      this.trabajando.set(false);
    }
  }

  protected textoEstado(e: string): string {
    return e === 'EnProceso' ? 'En proceso' : e;
  }

  protected claseEstado(e: string): string {
    return e === 'Terminada' ? 'b-ok' : e === 'Fallida' ? 'b-er' : e === 'Pendiente' || e === 'EnProceso' ? 'b-av' : 'b-gris';
  }
}
