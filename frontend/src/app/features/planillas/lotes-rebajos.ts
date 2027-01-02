import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { LoteRebajos, PlanillasApi, RebajoLote } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, esPropia, fechaCr, mensajePlanillas, textoEstado, valorRebajo } from './cifras';

/** Texto de cada codigo de error de fila que devuelve la carga (sin montos). */
const CLASES: Record<string, string> = { PensionAlimentaria: 'Pensi\u00f3n alimentaria', Embargo: 'Embargo', Voluntario: 'Voluntario' };

const ERRORES_FILA: Record<string, string> = {
  persona_no_encontrada: 'No hay una persona con esa identificaci\u00f3n.',
  concepto_no_rebajo: 'El c\u00f3digo no es de un concepto de naturaleza Rebajo.',
  concepto_sin_version_aprobada: 'El concepto no tiene una versi\u00f3n aprobada vigente en esa fecha.',
  forma_invalida: 'La forma debe ser MontoFijo o Porcentaje (ParteEmbargable solo en embargos).',
  monto_invalido: 'El monto, la tasa o el saldo no corresponden a la forma elegida o no son v\u00e1lidos.',
  fecha_invalida: 'Fecha obligatoria o inv\u00e1lida (use AAAA-MM-DD); el fin debe ser posterior al inicio.',
  referencia_requerida: 'Las pensiones y los embargos exigen el expediente u oficio.',
  beneficiario_requerido: 'Falta el nombre o la identificaci\u00f3n del beneficiario.',
  fila_duplicada: 'La fila repite otra id\u00e9ntica del mismo archivo.',
};

/** Mensaje de una falla de la carga: los errores de archivo traen su propio texto en `mensaje`, tambien el 413 y el 415. */
function mensajeCarga(e: unknown): string {
  if (e instanceof HttpErrorResponse && e.error && typeof e.error === 'object') {
    const m = (e.error as { mensaje?: unknown }).mensaje;
    if (typeof m === 'string' && m) return m;
  }
  return mensajePlanillas(e, 'cargar el lote');
}

/**
 * Carga de rebajas por archivo (CSV o XLSX). Cargar es planilla.calcular; aprobar o rechazar el lote completo es planilla.revisar y
 * lo hace OTRA persona (por eso las acciones se ocultan a quien cargo el lote). Los errores se listan por fila, sin montos; las rebajas
 * validas del lote se listan completas (persona, monto o tasa, beneficiario, referencia, vigencia) para que quien revisa sepa que aprueba.
 */
@Component({
  selector: 'g360-planillas-lotes-rebajos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './lotes-rebajos.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class LotesRebajosComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly lote = signal<LoteRebajos | null>(null);
  protected readonly rebajas = signal<RebajoLote[]>([]);
  protected readonly archivo = signal<File | null>(null);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal(false);
  protected readonly motivo = signal('');
  protected readonly errorMotivo = signal('');
  protected readonly numero = signal('');

  protected readonly fecha = fechaCr;
  protected readonly valor = valorRebajo;
  protected readonly estado = textoEstado;
  protected readonly claseBadge = claseEstado;
  protected textoClase(k: string | null): string { return k ? (CLASES[k] ?? k) : ''; }

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Rebajas por archivo']);
    const id = Number(this.ruta.snapshot.queryParamMap.get('lote'));
    if (id) void this.consultar(id);
  }

  protected puedeCargar(): boolean { return this.auth.tienePermiso('planilla.calcular'); }

  /** Aprobar o rechazar: con permiso de revisar, lote pendiente y sin haberlo cargado esta persona. */
  protected puedeResolver(l: LoteRebajos): boolean {
    return this.auth.tienePermiso('planilla.revisar') && l.estado === 'Cargado' && !esPropia(l.cargadoPor, this.sesion.usuario()?.sub);
  }

  protected textoError(codigo: string): string { return ERRORES_FILA[codigo] ?? codigo; }

  protected elegirArchivo(ev: Event): void {
    const i = ev.target as HTMLInputElement;
    this.archivo.set(i.files?.item(0) ?? null);
    this.error.set('');
  }

  protected async plantilla(): Promise<void> {
    this.error.set('');
    try { await this.api.plantillaRebajos(); } catch (e) { this.error.set(mensajePlanillas(e, 'descargar la plantilla')); }
  }

  protected async cargar(): Promise<void> {
    const f = this.archivo();
    if (!f) { this.error.set('Elija un archivo CSV o XLSX.'); return; }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const l = await this.api.cargarLote(f);
      this.lote.set(l);
      this.rebajas.set([]);
      this.exito.set(l.filasError > 0
        ? 'Lote cargado. Las filas con error no se incorporan; si se aprueba el lote, solo se incorporan las filas v\u00e1lidas. Para incluir las dem\u00e1s, corrija el archivo y c\u00e1rguelo de nuevo.'
        : 'Lote cargado. Otra persona debe aprobarlo desde Por revisar.');
      await this.cargarRebajas(l.id);
    } catch (e) {
      this.error.set(mensajeCarga(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async buscar(): Promise<void> {
    const id = Number(this.numero().trim());
    if (!Number.isInteger(id) || id <= 0) { this.error.set('Indique el n\u00famero del lote.'); return; }
    await this.consultar(id);
  }

  private async consultar(id: number): Promise<void> {
    this.error.set('');
    this.rebajas.set([]);
    try { this.lote.set(await this.api.lote(id)); } catch (e) { this.lote.set(null); this.error.set(mensajePlanillas(e, 'ver el lote')); return; }
    await this.cargarRebajas(id);
  }

  private async cargarRebajas(id: number): Promise<void> {
    try { this.rebajas.set(await this.api.rebajosLote(id)); } catch (e) { this.error.set(mensajePlanillas(e, 'ver las rebajas del lote')); }
  }

  protected async aprobar(l: LoteRebajos): Promise<void> {
    await this.resolver(l, () => this.api.aprobarLote(l.id), 'aprobado');
  }

  protected async rechazar(l: LoteRebajos): Promise<void> {
    if (!this.motivo().trim()) { this.errorMotivo.set('Indique el motivo del rechazo.'); return; }
    await this.resolver(l, () => this.api.rechazarLote(l.id, this.motivo().trim()), 'rechazado');
  }

  private async resolver(l: LoteRebajos, accion: () => Promise<void>, resultado: string): Promise<void> {
    this.error.set('');
    this.errorMotivo.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await accion();
      this.exito.set(`Lote ${resultado} completo.`);
      this.rechazando.set(false);
      this.motivo.set('');
      this.lote.set(await this.api.lote(l.id));
      await this.cargarRebajas(l.id);
    } catch (e) {
      (this.rechazando() ? this.errorMotivo : this.error).set(mensajePlanillas(e, 'resolver el lote'));
    } finally {
      this.enviando.set(false);
    }
  }
}
