import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Concepto, Novedad, PersonaPlanilla, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { esPropia, fechaCr, mensajePlanillas, montoValido } from './cifras';

const ESTADOS = ['Recibida', 'Sustituida', 'Error', 'Propuesta', 'Aprobada', 'Rechazada', 'Anulada'];
const TEXTO_ESTADO: Record<string, string> = { Propuesta: 'Propuesta, por aprobar' };

/**
 * Novedades de planilla: las que llegan de Gente 360 (recibidas) y las manuales. Registrar y sincronizar piden
 * planilla.calcular; aprobar y rechazar piden planilla.revisar y nunca son sobre la novedad propia. Solo se anulan las
 * novedades manuales propuestas o aprobadas. Monto y cantidad viajan como texto.
 */
@Component({
  selector: 'g360-planillas-novedades',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './novedades.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class NovedadesComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);

  protected readonly estados = ESTADOS;
  protected readonly items = signal<Novedad[]>([]);
  protected readonly cargando = signal(true);
  protected readonly trabajando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  protected readonly fDesde = signal('');
  protected readonly fHasta = signal('');
  protected readonly fEstado = signal('');

  protected readonly abierto = signal(false);
  protected readonly personas = signal<PersonaPlanilla[]>([]);
  protected readonly totalPersonas = signal(0);
  protected readonly qPersona = signal('');
  protected readonly buscando = signal(false);
  protected readonly fechaCr = fechaCr;
  protected readonly conceptos = signal<Concepto[]>([]);
  protected readonly persona = signal('');
  protected readonly concepto = signal('');
  protected readonly fecha = signal('');
  protected readonly monto = signal('');
  protected readonly cantidad = signal('');
  protected readonly motivo = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly errorForm = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Novedades']);
    void this.cargar();
  }

  protected puedeCalcular(): boolean { return this.auth.tienePermiso('planilla.calcular'); }
  protected puedeRevisar(): boolean { return this.auth.tienePermiso('planilla.revisar'); }
  protected err(k: string): string { return this.errores()[k] ?? ''; }
  protected estadoTexto(e: string): string { return TEXTO_ESTADO[e] ?? e; }
  protected propia(n: Novedad): boolean { return n.registradoPor !== null && esPropia(n.registradoPor, this.sesion.usuario()?.sub); }
  protected valor(n: Novedad): string { return n.monto ? '\u20a1' + n.monto : (n.cantidad ?? '\u2014'); }
  protected manual(n: Novedad): boolean { return n.origen === 'Manual'; }
  protected resoluble(n: Novedad): boolean { return this.manual(n) && n.estado === 'Propuesta'; }
  /** La propuesta la retira calcular; la aprobada (doble control) solo revisar. Lo propio lo bloquea la API (403). */
  protected anulable(n: Novedad): boolean {
    return this.manual(n) && ((n.estado === 'Propuesta' && this.puedeCalcular()) || (n.estado === 'Aprobada' && this.puedeRevisar()));
  }
  protected claseEstado(e: string): string {
    return e === 'Aprobada' || e === 'Recibida' ? 'b-ok' : e === 'Error' ? 'b-er' : e === 'Propuesta' ? 'b-av' : 'b-gris';
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.items.set(await this.api.novedades({ desde: this.fDesde(), hasta: this.fHasta(), estado: this.fEstado() }));
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las novedades'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async sincronizar(): Promise<void> {
    if (this.trabajando()) return;
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      const r = await this.api.sincronizarNovedades();
      this.exito.set(`Sincronizaci\u00f3n lista: ${r.nuevas} nuevas, ${r.versionadas} actualizadas, ${r.sinCambio} sin cambio, ${r.conError} con error.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'sincronizar novedades'));
    } finally {
      this.trabajando.set(false);
    }
  }

  protected async abrirForm(): Promise<void> {
    this.abierto.set(true);
    this.persona.set('');
    this.concepto.set('');
    this.fecha.set('');
    this.monto.set('');
    this.cantidad.set('');
    this.motivo.set('');
    this.errores.set({});
    this.errorForm.set('');
    this.exito.set('');
    try {
      this.qPersona.set('');
      const [personas, conceptos] = await Promise.all([this.api.personas('', 1), this.api.conceptos()]);
      this.personas.set(personas.personas);
      this.totalPersonas.set(personas.total);
      this.conceptos.set(conceptos.filter((c) => c.naturaleza === 'Pago'));
    } catch (e) {
      this.errorForm.set(mensajePlanillas(e, 'ver las personas y los conceptos'));
    }
  }

  /** Busca por nombre o identificacion en toda la institucion; conserva la persona ya elegida. */
  protected async buscarPersona(): Promise<void> {
    this.buscando.set(true);
    this.errorForm.set('');
    try {
      const r = await this.api.personas(this.qPersona().trim(), 1);
      const elegida = this.personas().find((p) => String(p.id) === this.persona());
      this.personas.set(elegida && !r.personas.some((p) => p.id === elegida.id) ? [elegida, ...r.personas] : r.personas);
      this.totalPersonas.set(r.total);
    } catch (e) {
      this.errorForm.set(mensajePlanillas(e, 'buscar personas'));
    } finally {
      this.buscando.set(false);
    }
  }

  protected cancelar(): void { this.abierto.set(false); }

  protected async registrar(): Promise<void> {
    if (this.trabajando()) return;
    const e: Record<string, string> = {};
    if (!this.persona()) e['persona'] = 'Elija la persona.';
    if (!this.concepto()) e['concepto'] = 'Elija el concepto de pago.';
    if (!this.fecha()) e['fecha'] = 'Indique desde cu\u00e1ndo rige.';
    const monto = this.monto().trim();
    const cantidad = this.cantidad().trim();
    if (!monto && !cantidad) e['monto'] = 'Indique el monto o la cantidad, uno de los dos.';
    else if (monto && cantidad) e['monto'] = 'Indique solo el monto o solo la cantidad, no ambos.';
    else if (!montoValido(monto || cantidad)) e['monto'] = 'Use un n\u00famero con punto decimal y hasta dos decimales.';
    if (!this.motivo().trim()) e['motivo'] = 'Indique el motivo de la novedad.';
    this.errores.set(e);
    this.errorForm.set('');
    if (Object.keys(e).length > 0) return;
    this.trabajando.set(true);
    try {
      await this.api.registrarNovedad({
        personaId: Number(this.persona()), conceptoId: Number(this.concepto()), fechaRige: this.fecha(),
        ...(monto ? { monto } : { cantidad }), motivo: this.motivo().trim(),
      });
      this.abierto.set(false);
      this.exito.set('Novedad registrada: queda propuesta hasta que otra persona la apruebe.');
      await this.cargar();
    } catch (ex) {
      this.errorForm.set(mensajePlanillas(ex, 'registrar novedades'));
    } finally {
      this.trabajando.set(false);
    }
  }

  private async accion(n: Novedad, f: (id: number) => Promise<unknown>, ok: string, permiso: string): Promise<void> {
    if (this.trabajando()) return;
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      await f(n.id);
      this.exito.set(ok);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajePlanillas(e, permiso));
    } finally {
      this.trabajando.set(false);
    }
  }

  protected aprobar(n: Novedad): Promise<void> { return this.accion(n, (id) => this.api.aprobarNovedad(id), `Novedad de ${n.persona} aprobada.`, 'aprobar novedades'); }
  protected rechazar(n: Novedad): Promise<void> { return this.accion(n, (id) => this.api.rechazarNovedad(id), `Novedad de ${n.persona} rechazada.`, 'rechazar novedades'); }
  protected anular(n: Novedad): Promise<void> { return this.accion(n, (id) => this.api.anularNovedad(id), `Novedad de ${n.persona} anulada.`, 'anular novedades'); }
}
