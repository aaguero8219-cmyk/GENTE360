import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, Estudio, FilaBandeja, ItemEstudio, Juicio, RequisitoMano } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';
import { ResolucionCarreraComponent } from './resolucion-carrera.component';

interface Captura { afin: boolean | null; fundamento: string }

/** Bandeja y estudio de solicitudes de carrera (carrera.gestionar): semaforo por requisito, fundamento de afinidad, calculo, devolucion y resolucion. */
@Component({
  selector: 'g360-estudio-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ResolucionCarreraComponent],
  templateUrl: './estudio-carrera.component.html',
  styleUrl: './estudio-carrera.component.scss',
})
export class EstudioCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);
  private readonly auth = inject(Autorizacion);

  protected readonly filas = signal<FilaBandeja[]>([]);
  protected readonly estudio = signal<Estudio | null>(null);
  protected readonly capturas = signal<Record<string, Captura>>({});
  protected readonly cargando = signal(true);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly motivoDevolucion = signal('');
  protected readonly plazoDias = signal<number | null>(null);
  protected readonly mensaje = signal('');
  // Cadena de aprobacion
  protected readonly rechazando = signal(false);
  protected readonly motivoPaso = signal('');
  protected readonly estadoPaso: Record<string, string> = { Pendiente: 'Pendiente', Aprobado: 'Aprobado', Rechazado: 'Rechazado', Omitido: 'No aplica (es quien solicita)' };
  /** Quien solo resuelve ve el caso, pero no lo calcula ni lo devuelve (la API tambien lo impide). */
  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('carrera.gestionar'));

  // Al devolver: atestados que la persona debe corregir (se reabren para que pueda editarlos o adjuntar respaldos).
  protected readonly puedeReabrir = computed(() => this.auth.tienePermiso('atestados.verificar'));
  protected readonly reabrir = signal<ReadonlySet<string>>(new Set());
  protected readonly atestados = computed(() => (this.estudio()?.items ?? []).filter((i) => i.codigo === 'TituloRequisito' && i.atestadoTipo && i.atestadoId != null)
    .map((i) => ({ clave: this.clave(i), tipo: i.atestadoTipo!, id: i.atestadoId!, nombre: this.nombreAtestado(i) })));

  // Requisito del puesto indicado a mano (solo si la clase no tiene un manual vigente).
  protected readonly grados = ['Bachillerato', 'Licenciatura', 'Especialidad', 'Maestr\u00eda', 'Doctorado'];
  protected readonly reqGrado = signal('');
  protected readonly reqCapacitaciones = signal('');
  protected readonly reqFuente = signal('');
  protected readonly pideRequisito = computed(() => ['SinDefinir', 'IndicadoAMano'].includes(this.estudio()?.origenRequisitos ?? ''));
  /** null = nada digitado: el servidor conserva lo guardado antes. */
  protected readonly requisito = computed<RequisitoMano | null>(() => {
    const capacitaciones = this.reqCapacitaciones().split('\n').map((c) => c.trim()).filter(Boolean);
    const fuente = this.reqFuente().trim();
    return this.pideRequisito() && (this.reqGrado() || capacitaciones.length || fuente) ? { gradoRequerido: this.reqGrado() || null, capacitaciones, fuente: fuente || null } : null;
  });
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  /** Juicios de afinidad capturados (solo los que el analista toco). */
  protected readonly juicios = computed<Juicio[]>(() => Object.entries(this.capturas())
    .filter(([, c]) => c.afin !== null || c.fundamento.trim() !== '')
    .map(([k, c]) => { const [tipo, id] = k.split('-'); return { tipo, id: Number(id), afin: c.afin, fundamento: c.fundamento.trim() || null }; }));

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Solicitudes de carrera']);
    void this.cargarBandeja();
  }

  /** El detalle de los renglones cita el nombre del atestado entre comillas simples. */
  private nombreAtestado(i: ItemEstudio): string {
    return /'(.+)'/.exec(i.detalle)?.[1] ?? `${i.atestadoTipo === 'GradoAcademico' ? 'T\u00edtulo' : 'Curso'} ${i.atestadoId}`;
  }
  protected marcarReabrir(clave: string, si: boolean): void {
    this.reabrir.update((r) => { const n = new Set(r); if (si) n.add(clave); else n.delete(clave); return n; });
  }

  protected clave(i: ItemEstudio): string { return `${i.atestadoTipo}-${i.atestadoId}`; }
  /** El juicio se captura una sola vez por atestado, en su renglon de afinidad. */
  protected valorable(i: ItemEstudio): boolean { return i.codigo === 'Afinidad' && !!i.atestadoTipo && i.atestadoId != null && this.puedeGestionar(); }
  protected captura(i: ItemEstudio): Captura { return this.capturas()[this.clave(i)] ?? { afin: null, fundamento: '' }; }
  protected cambiar(i: ItemEstudio, parcial: Partial<Captura>): void {
    this.capturas.update((c) => ({ ...c, [this.clave(i)]: { ...this.captura(i), ...parcial } }));
  }

  private async cargarBandeja(): Promise<void> {
    this.cargando.set(true);
    try { this.filas.set(await this.api.bandeja()); } catch (e) { this.error.set(mensajeAccion(e, 'consultar las solicitudes')); } finally { this.cargando.set(false); }
  }

  protected async estudiar(id: number): Promise<void> {
    await this.correr(async () => { this.capturas.set({}); this.reqGrado.set(''); this.reqCapacitaciones.set(''); this.reqFuente.set(''); this.reabrir.set(new Set()); this.motivoDevolucion.set('');
      this.abrirCaso(await this.api.estudio(id)); }, 'consultar el estudio');
  }

  protected textoPaso(e: Estudio): string {
    return 'Le corresponde aprobar este paso' + (e.calculo ? `: ${numeroCR(e.calculo.puntosNuevos)} puntos, ${colonesCR(e.calculo.montoReferencia)} al mes.` : '.');
  }
  /** La tarjeta de resolucion solo dice algo a quien resuelve o cuando ya hay resolucion que descargar. */
  protected muestraResolucion(e: Estudio): boolean { return this.auth.tienePermiso('carrera.resolver') || e.estado === 'Resuelta'; }

  private abrirCaso(e: Estudio): void {
    this.estudio.set(e);
    this.plazoDias.set(e.plazoDevolucionDias ?? null); // propone el plazo de la institucion; se puede ajustar por caso
    this.rechazando.set(false);
    this.motivoPaso.set('');
  }

  protected async aprobarPaso(): Promise<void> {
    const e = this.estudio();
    if (!e) return;
    await this.correr(async () => {
      const r = await this.api.aprobarPaso(e.solicitudId, e.calculo?.puntosNuevos ?? null);
      this.mensaje.set(`Paso aprobado. ${r.listaParaResolver ? 'La solicitud qued\u00f3 lista para la resoluci\u00f3n.' : 'Contin\u00faa la siguiente persona de la cadena.'}`);
      await this.trasPaso(e);
    }, 'aprobar el paso');
  }

  protected async rechazarPaso(): Promise<void> {
    const e = this.estudio();
    const m = this.motivoPaso().trim();
    if (!e || !m) return;
    await this.correr(async () => {
      await this.api.rechazarPaso(e.solicitudId, m);
      this.mensaje.set('Paso rechazado. La persona analista revisar\u00e1 el estudio.');
      await this.trasPaso(e);
    }, 'rechazar el paso');
  }

  private async trasPaso(e: Estudio): Promise<void> {
    await this.cargarBandeja();
    this.abrirCaso(await this.api.estudio(e.solicitudId));
  }

  protected async calcular(): Promise<void> {
    const e = this.estudio();
    if (!e) return;
    const req = this.requisito();
    if (req && (!req.gradoRequerido || !req.fuente)) { this.error.set('Para el requisito del puesto indique el grado que exige y la fuente (norma o documento).'); return; }
    await this.correr(async () => this.estudio.set(await this.api.calcular(e.solicitudId, { juicios: this.juicios(), requisitoAMano: req })), 'calcular el estudio');
  }

  protected async devolver(): Promise<void> {
    const e = this.estudio();
    const m = this.motivoDevolucion().trim();
    if (!e || !m) return;
    await this.correr(async () => {
      const r = await this.api.devolver(e.solicitudId, m, this.plazoDias());
      const fallidos: string[] = [];
      for (const a of this.atestados().filter((x) => this.reabrir().has(x.clave)))
        try { await this.api.pedirCorreccion(e.personaId, a.tipo, a.id, m.slice(0, 1000)); } catch { fallidos.push(a.nombre); }
      this.mensaje.set(`Solicitud devuelta al solicitante. Plazo para subsanar: ${fechaCR(r.plazo)}.`
        + (fallidos.length ? ` No se pudo reabrir: ${fallidos.join(', ')}. P\u00eddale a quien verifica atestados que lo haga.` : ''));
      this.estudio.set(null);
      await this.cargarBandeja();
    }, 'devolver la solicitud');
  }

  protected async tras(): Promise<void> {
    const e = this.estudio();
    await this.cargarBandeja();
    if (e) await this.estudiar(e.solicitudId);
  }

  protected volver(): void { this.estudio.set(null); this.mensaje.set(''); }

  private async correr(f: () => Promise<void>, verbo: string): Promise<void> {
    this.error.set('');
    this.ocupado.set(true);
    try { await f(); } catch (e) { this.error.set(mensajeAccion(e, verbo)); } finally { this.ocupado.set(false); }
  }
}
