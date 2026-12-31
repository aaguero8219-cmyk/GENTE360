import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  AccionesPersonalApi, CLASES_SALARIALES, DetalleAccion, EstadoSolicitudAccion, SolicitudAccion,
  textoEstadoAccion, textoNoEnviada, textoResultadoSalario,
} from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { colonesTexto, fechaCr } from '@features/planillas/cifras';

/** Resultado del ultimo envio a firmar: cuantas salieron y el mensaje de cada una que no (sin codigos crudos). */
/** Tope de ids por POST /acciones-personal/enviar (lo impone la API). */
export const TOPE_ENVIO = 200;

interface ResumenEnvio { enviadas: number; noEnviadas: { id: number; texto: string }[] }

/**
 * Seguimiento de las acciones propuestas por el usuario: estado, nivel y cadena; cancelar mientras esten en aprobacion.
 * Inc 38: con planilla.calcular, filtro de las acciones de escala pendientes de enviar, envio a firmar en lote y cancelacion
 * de las salariales que no se pueden aplicar. El bloque de salario del detalle solo aparece si la API lo manda.
 */
@Component({
  selector: 'g360-seguimiento-acciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, MotivoFormComponent],
  templateUrl: './seguimiento.html',
})
export class SeguimientoAccionesComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<SolicitudAccion[]>([]);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly detalle = signal<DetalleAccion | null>(null);
  protected readonly rechazando = signal(false);
  /** Cancelacion con motivo de una accion salarial firmada que no se pudo aplicar (Inc 38). */
  protected readonly cancelandoPendiente = signal(false);
  /** Se llena si el navegador bloque\u00f3 la ventana de R\u00daBRICA: se ofrece la URL como enlace. */
  protected readonly enlaceFirma = signal('');
  protected readonly filtro = signal<'' | EstadoSolicitudAccion>('');
  protected readonly seleccion = signal<ReadonlySet<number>>(new Set());
  protected readonly resumenEnvio = signal<ResumenEnvio | null>(null);
  protected readonly haySeleccion = computed(() => this.seleccion().size > 0);
  private peticion = 0;
  protected readonly tope = TOPE_ENVIO;
  protected readonly seleccionables = computed(() => this.items().filter((s) => this.seleccionable(s)));
  protected readonly todasMarcadas = computed(() => {
    const l = this.seleccionables();
    return l.length > 0 && l.every((s) => this.seleccion().has(s.id));
  });
  /** Aviso cuando se envia en mas de un lote por superar el tope de la API. */
  protected readonly avisoLotes = computed(() => this.seleccion().size > TOPE_ENVIO);

  protected readonly estado = textoEstadoAccion;
  protected readonly resultado = textoResultadoSalario;
  protected readonly colones = colonesTexto;
  protected readonly fecha = fechaCr;
  protected readonly etiquetaSel = (sufijo: string | number) => 'Seleccionar la acci\u00f3n ' + sufijo;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Acciones de personal', 'Seguimiento']);
    void this.cargar();
  }

  /** Quien calcula planilla env\u00eda a firmar y cancela las acciones de escala (la API autoriza). */
  protected puedeCalcular(): boolean { return this.auth.tienePermiso('planilla.calcular'); }
  protected salarial(s: SolicitudAccion): boolean { return !!s.claseMovimiento && CLASES_SALARIALES.includes(s.claseMovimiento); }
  protected seleccionable(s: SolicitudAccion): boolean { return this.puedeCalcular() && s.estado === 'PendienteEnviar'; }
  protected cancelable(s: SolicitudAccion): boolean {
    return s.estado === 'EnAprobacion' || (s.estado === 'PendienteEnviar' && this.puedeCalcular());
  }
  protected cancelablePendiente(s: SolicitudAccion): boolean {
    return s.estado === 'FirmadaPendienteAplicar' && this.salarial(s) && this.puedeCalcular();
  }

  protected cambiarFiltro(v: string): void {
    this.filtro.set(v === 'PendienteEnviar' ? 'PendienteEnviar' : '');
    this.resumenEnvio.set(null);
    void this.cargar();
  }

  protected alternar(id: number, marcada: boolean): void {
    this.seleccion.update((s) => {
      const n = new Set(s);
      if (marcada) n.add(id); else n.delete(id);
      return n;
    });
  }

  protected alternarTodas(marcada: boolean): void {
    this.seleccion.set(marcada ? new Set(this.seleccionables().map((s) => s.id)) : new Set());
  }

  protected async enviarAFirmar(): Promise<void> {
    const ids = [...this.seleccion()].sort((a, b) => a - b);
    if (!ids.length || this.enviando() || !this.puedeCalcular()) return;
    this.enviando.set(true);
    this.error.set('');
    this.resumenEnvio.set(null);
    // La API admite hasta TOPE_ENVIO ids por llamada: se envia en tramos consecutivos y se juntan los resultados.
    const resumen: ResumenEnvio = { enviadas: 0, noEnviadas: [] };
    let fallo = false;
    try {
      for (let i = 0; i < ids.length; i += TOPE_ENVIO) {
        const r = await this.api.enviar(ids.slice(i, i + TOPE_ENVIO));
        resumen.enviadas += r.enviadas.length;
        resumen.noEnviadas.push(...r.noEnviadas.map((x) => ({ id: x.id, texto: textoNoEnviada(x.codigo, x.mensaje) })));
      }
    } catch (e) {
      fallo = true;
      this.error.set(mensajeAccion(e, 'enviar acciones a firmar'));
    }
    if (!fallo || resumen.enviadas || resumen.noEnviadas.length) this.resumenEnvio.set(resumen);
    this.enviando.set(false);
    await this.cargar();
  }

  protected textoEnviadas(n: number): string {
    return n === 1 ? 'Se envi\u00f3 1 acci\u00f3n a firmar.' : `Se enviaron ${n} acciones a firmar.`;
  }

  protected async ver(s: SolicitudAccion): Promise<void> {
    this.error.set('');
    this.cancelandoPendiente.set(false);
    try { this.detalle.set(await this.api.detalle(s.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar la acci\u00f3n')); }
  }

  protected cerrarDetalle(): void {
    this.detalle.set(null); this.rechazando.set(false); this.cancelandoPendiente.set(false); this.enlaceFirma.set('');
  }

  /** Avance de la cadena bajo demanda: vuelve a consultar el detalle (el backend consulta a R\u00daBRICA). */
  protected async actualizar(): Promise<void> {
    const d = this.detalle();
    if (!d || this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try { this.detalle.set(await this.api.detalle(d.solicitud.id)); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar el avance de la firma')); }
    finally { this.enviando.set(false); }
  }

  protected firmar(): void {
    const url = this.detalle()?.firma?.urlFirma;
    if (!url) return;
    // window.open con 'noopener' devuelve null aunque abra bien: se abre sin el feature y se corta el opener a mano.
    const w = window.open(url, '_blank');
    if (w) { w.opener = null; this.enlaceFirma.set(''); } else { this.enlaceFirma.set(url); }
  }

  protected abrirRechazo(): void { this.error.set(''); this.cancelandoPendiente.set(false); this.rechazando.set(true); }
  protected abrirCancelacionPendiente(): void { this.error.set(''); this.rechazando.set(false); this.cancelandoPendiente.set(true); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    if (await this.resolver(() => this.api.rechazar(d.solicitud.id, motivo), 'rechazar la acci\u00f3n')) this.rechazando.set(false);
  }

  protected async confirmarCancelacionPendiente(motivo: string): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    if (await this.resolver(() => this.api.cancelar(d.solicitud.id, motivo), 'cancelar la acci\u00f3n')) this.cancelandoPendiente.set(false);
  }

  /** RH re-aplica el nombramiento tras resolver el conflicto afuera; si vuelve a chocar, el 409 trae el nuevo motivo. */
  protected async aplicar(): Promise<void> {
    const d = this.detalle();
    if (d) await this.resolver(() => this.api.aplicar(d.solicitud.id), 'aplicar la acci\u00f3n');
  }

  private async resolver(accion: () => Promise<unknown>, verbo: string): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.error.set('');
    try { await accion(); }
    catch (e) { this.error.set(mensajeAccion(e, verbo)); this.enviando.set(false); return false; }
    this.enviando.set(false);
    this.detalle.set(null);
    this.enlaceFirma.set('');
    await this.cargar();
    return true;
  }

  protected async cancelar(s: SolicitudAccion): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      await this.api.cancelar(s.id);
      this.detalle.set(null);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cancelar la acci\u00f3n'));
      this.enviando.set(false);
      return;
    }
    this.enviando.set(false);
    await this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.seleccion.set(new Set());
    try {
      const f = this.filtro();
      const lista = await (f ? this.api.listar(f) : this.api.listar());
      if (id !== this.peticion) return;
      this.items.set(lista);
    } catch (e) {
      if (id !== this.peticion) return;
      this.items.set([]);
      this.error.set(mensajeAccion(e, 'consultar las acciones'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
