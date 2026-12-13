import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { DetalleColectiva, ExcluidoColectiva, ResumenColectiva, TramoColectivo, VacacionesColectivasApi } from '@core/api/vacaciones.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

const TAMANO_PERSONAS = 50;
interface TramoForm { desde: string; hasta: string }

/**
 * Procesos colectivos de vacaciones de la UTH. Una sola pantalla con dos modos segun la ruta:
 * "generar" (arma el proceso y lo solicita) y "aprobar" (la jefa lo aprueba o rechaza en bloque). La API valida permisos y separacion de deberes.
 */
@Component({
  selector: 'g360-colectivas-vacaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, MotivoFormComponent],
  templateUrl: './colectivas-vacaciones.html',
})
export class ColectivasVacacionesComponent implements OnInit {
  private readonly api = inject(VacacionesColectivasApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);
  private peticionPersonas = 0;

  protected readonly modoAprobar = this.ruta.snapshot.data?.['modo'] === 'aprobar';

  protected readonly procesos = signal<ResumenColectiva[]>([]);
  protected readonly detalle = signal<DetalleColectiva | null>(null);
  protected readonly excluidosSolicitud = signal<ExcluidoColectiva[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly exito = signal('');
  protected readonly rechazando = signal(false);

  // Formulario de generacion.
  protected readonly nombre = signal('');
  protected readonly tramos = signal<TramoForm[]>([{ desde: '', hasta: '' }]);
  protected readonly q = signal('');
  protected readonly pagina = signal(1);
  protected readonly candidatos = signal<Persona[]>([]);
  protected readonly totalCandidatos = signal(0);
  protected readonly cargandoPersonas = signal(false);
  protected readonly seleccion = signal<Record<number, string>>({});
  protected readonly faltantes = signal<string[]>([]);

  protected readonly idsSeleccionados = computed(() => Object.keys(this.seleccion()).map(Number));
  protected readonly nombresSeleccionados = computed(() => Object.entries(this.seleccion()).map(([id, n]) => ({ id: Number(id), nombre: n })));
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO_PERSONAS < this.totalCandidatos());
  protected readonly clavesRechazo = computed(() => (this.rechazando() && this.detalle() ? ['r' + this.detalle()!.id] : []));

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', this.modoAprobar ? 'Aprobaci\u00f3n de vacaciones colectivas' : 'Vacaciones colectivas']);
    void this.cargarLista();
    if (!this.modoAprobar) void this.cargarPersonas();
  }

  protected estaSeleccionada(p: Persona): boolean { return p.id in this.seleccion(); }
  protected nombreCompleto(p: Persona): string { return [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' '); }

  protected alternar(p: Persona): void {
    this.seleccion.update(s => {
      const n = { ...s };
      if (p.id in n) delete n[p.id]; else n[p.id] = this.nombreCompleto(p);
      return n;
    });
  }
  protected seleccionarPagina(): void {
    this.seleccion.update(s => { const n = { ...s }; for (const p of this.candidatos()) n[p.id] = this.nombreCompleto(p); return n; });
  }
  protected limpiarSeleccion(): void { this.seleccion.set({}); }

  protected buscar(texto: string): void { this.q.set(texto); this.pagina.set(1); void this.cargarPersonas(); }
  protected irPagina(delta: number): void { this.pagina.update(p => p + delta); void this.cargarPersonas(delta); }

  protected agregarTramo(): void { this.tramos.update(t => [...t, { desde: '', hasta: '' }]); }
  protected quitarTramo(i: number): void { this.tramos.update(t => (t.length > 1 ? t.filter((_, k) => k !== i) : t)); }
  protected cambiarTramo(i: number, campo: 'desde' | 'hasta', valor: string): void {
    this.tramos.update(t => t.map((x, k) => (k === i ? { ...x, [campo]: valor } : x)));
  }

  /** Valida y envia el alta; deja el proceso en Borrador para revisarlo antes de solicitarlo. */
  protected async generar(): Promise<void> {
    if (this.enviando()) return;
    const falta: string[] = [];
    const nombre = this.nombre().trim();
    if (!nombre) falta.push('El nombre del proceso es obligatorio.');
    else if (nombre.length > 200) falta.push('El nombre admite 200 caracteres como m\u00e1ximo.');
    const tramos: TramoColectivo[] = this.tramos().map(t => ({ fechaDesde: t.desde, fechaHasta: t.hasta }));
    if (tramos.some(t => !t.fechaDesde || !t.fechaHasta)) falta.push('Complete las fechas de cada tramo.');
    else if (tramos.some(t => t.fechaHasta < t.fechaDesde)) falta.push('En cada tramo la fecha final no puede ser anterior a la inicial.');
    if (!this.idsSeleccionados().length) falta.push('Seleccione al menos un funcionario.');
    this.faltantes.set(falta);
    if (falta.length) return;

    this.enviando.set(true);
    this.errorAccion.set('');
    this.exito.set('');
    try {
      const d = await this.api.generar({ nombre, tramos, personaIds: this.idsSeleccionados() });
      this.detalle.set(d);
      this.excluidosSolicitud.set([]);
      this.exito.set('Proceso generado en Borrador. Rev\u00edselo y presione Solicitar para enviarlo a la jefatura.');
      this.nombre.set('');
      this.tramos.set([{ desde: '', hasta: '' }]);
      this.seleccion.set({});
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'generar procesos colectivos de vacaciones'));
      this.enviando.set(false);
      return;
    }
    this.enviando.set(false);
    await this.cargarLista();
  }

  protected async abrir(p: ResumenColectiva): Promise<void> {
    this.errorAccion.set('');
    this.exito.set('');
    this.rechazando.set(false);
    this.excluidosSolicitud.set([]);
    try { this.detalle.set(await this.api.detalle(p.id)); }
    catch (e) { this.errorAccion.set(mensajeAccion(e, 'consultar el proceso')); }
  }
  protected cerrarDetalle(): void { this.detalle.set(null); this.rechazando.set(false); this.errorAccion.set(''); this.exito.set(''); }

  protected async solicitar(): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    await this.ejecutar(async () => {
      const r = await this.api.solicitar(d.id);
      this.excluidosSolicitud.set(r.excluidos);
      this.detalle.set(await this.api.detalle(d.id));
      this.exito.set(r.estado === 'Solicitado'
        ? `Proceso solicitado: ${r.generadas.length} boleta(s) generada(s), ${r.excluidos.length} funcionario(s) excluido(s).`
        : 'No se gener\u00f3 ninguna boleta; el proceso sigue en Borrador.');
    });
  }

  protected async aprobar(): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    await this.ejecutar(async () => {
      this.detalle.set(await this.api.aprobar(d.id));
      this.exito.set('Proceso aprobado: las boletas quedaron aprobadas en bloque.');
    });
  }

  protected abrirRechazo(): void { this.errorAccion.set(''); this.rechazando.set(true); }
  protected cerrarRechazo(): void { this.rechazando.set(false); this.errorAccion.set(''); }
  protected async confirmarRechazo(motivo: string): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    if (await this.ejecutar(async () => {
      this.detalle.set(await this.api.rechazar(d.id, motivo));
      this.exito.set('Proceso rechazado: se anularon las boletas.');
    })) this.rechazando.set(false);
  }

  protected claseEstado(e: string): string {
    return e === 'Aprobado' ? 'b-ok' : e === 'Rechazado' ? 'b-er' : 'b-gris';
  }
  protected motivoExclusion(id: number): string | null {
    return this.detalle()?.excluidos.find(x => x.personaId === id)?.motivo ?? null;
  }

  private async ejecutar(accion: () => Promise<void>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    this.exito.set('');
    try { await accion(); }
    catch (e) {
      this.errorAccion.set(mensajeAccion(e, this.modoAprobar ? 'aprobar procesos colectivos de vacaciones' : 'generar procesos colectivos de vacaciones'));
      this.enviando.set(false);
      return false;
    }
    this.enviando.set(false);
    await this.cargarLista();
    return true;
  }

  private async cargarLista(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try { this.procesos.set(await this.api.listar()); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar los procesos colectivos')); }
    finally { this.cargando.set(false); }
  }

  private async cargarPersonas(deltaPagina = 0): Promise<void> {
    const id = ++this.peticionPersonas;
    this.cargandoPersonas.set(true);
    try {
      const r = await this.personasApi.listar({ estado: 'Activo', q: this.q().trim() || undefined, pagina: this.pagina(), tamano: TAMANO_PERSONAS });
      if (id !== this.peticionPersonas) return;
      this.candidatos.set(r.items);
      this.totalCandidatos.set(r.total);
    } catch {
      if (id !== this.peticionPersonas) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      this.error.set('No se pudo cargar la lista de funcionarios. Intente de nuevo.');
    } finally {
      if (id === this.peticionPersonas) this.cargandoPersonas.set(false);
    }
  }
}
