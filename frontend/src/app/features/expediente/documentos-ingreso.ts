import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { ChecklistItem, DocumentoIngresoMeta, ExpedienteAcciones, ExpedienteApi } from '@core/api/expediente.api';
import { TIPOS_DOCUMENTO_INGRESO, textoCatalogo } from '@core/api/personas.api';
import { EXTENSIONES_PERMITIDAS, TAMANO_MAXIMO_BYTES } from './documento-carga';

const ESTADOS_CHECKLIST: Record<string, { texto: string; clase: string }> = {
  vigente: { texto: 'Vigente', clase: 'b-ok' },
  vencido: { texto: 'Vencido', clase: 'b-er' },
  pendiente: { texto: 'Pendiente', clase: 'b-av' },
};

/**
 * Documentos de ingreso (requisitos de contratacion): checklist de los 5 requisitos, historial de registros y
 * alta/anulacion. Registrar y anular solo con expediente.editar (la API es la autoridad).
 */
@Component({
  selector: 'g360-documentos-ingreso',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './documentos-ingreso.html',
})
export class DocumentosIngresoComponent {
  private readonly api = inject(ExpedienteApi);
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly auth = inject(Autorizacion);

  readonly personaId = input.required<number>();
  readonly cambiado = output<void>();

  protected readonly puedeEditar = computed(() => this.auth.tienePermiso('expediente.editar'));
  protected readonly tipos = TIPOS_DOCUMENTO_INGRESO;
  protected readonly accept = EXTENSIONES_PERMITIDAS.map(e => '.' + e).join(',');
  protected readonly tipoTexto = (v?: string | null) => textoCatalogo(TIPOS_DOCUMENTO_INGRESO, v);
  protected readonly estadoCheck = (c: ChecklistItem) => ESTADOS_CHECKLIST[c.estado] ?? { texto: c.estado, clase: 'b-gris' };

  protected readonly checklist = signal<ChecklistItem[]>([]);
  protected readonly items = signal<DocumentoIngresoMeta[]>([]);
  protected readonly cargando = signal(false);
  protected readonly errorCarga = signal('');

  protected readonly tipo = signal('');
  protected readonly emision = signal('');
  protected readonly vencimiento = signal('');
  protected readonly observacion = signal('');
  protected readonly archivo = signal<File | null>(null);
  protected readonly enviando = signal(false);
  protected readonly errorAlta = signal('');
  protected readonly claveArchivo = signal(0);

  protected readonly anulando = signal<number | null>(null);
  protected readonly motivo = signal('');
  protected readonly errorAnular = signal('');
  protected readonly errorDescarga = signal('');

  constructor() {
    effect(() => { const id = this.personaId(); void this.cargar(id); });
  }

  private async cargar(id: number): Promise<void> {
    this.cargando.set(true);
    this.errorCarga.set('');
    try {
      const r = await this.api.documentosIngreso(id);
      if (id === this.personaId()) { this.checklist.set(r.checklist); this.items.set(r.items); }
    } catch {
      if (id === this.personaId()) this.errorCarga.set('No se pudieron cargar los documentos de ingreso.');
    } finally {
      if (id === this.personaId()) this.cargando.set(false);
    }
  }

  protected fecha(iso?: string | null): string { return iso ? iso.slice(0, 10).split('-').reverse().join('/') : '\u2014'; }

  protected elegirArchivo(ev: Event): void {
    this.archivo.set((ev.target as HTMLInputElement).files?.item(0) ?? null);
  }

  private validar(): string {
    if (!this.tipo()) return 'El tipo de documento es obligatorio.';
    if (!this.emision()) return 'La fecha de emisi\u00f3n es obligatoria.';
    if (this.vencimiento() && this.vencimiento() < this.emision()) return 'El vencimiento no puede ser anterior a la emisi\u00f3n.';
    const a = this.archivo();
    if (a) {
      const ext = a.name.includes('.') ? a.name.split('.').pop()!.toLowerCase() : '';
      if (!EXTENSIONES_PERMITIDAS.includes(ext)) return `Tipo de archivo no permitido. Formatos aceptados: ${EXTENSIONES_PERMITIDAS.join(', ')}.`;
      if (a.size === 0) return 'El archivo est\u00e1 vac\u00edo.';
      if (a.size > TAMANO_MAXIMO_BYTES) return 'El archivo supera el tama\u00f1o m\u00e1ximo de 10 MB.';
    }
    return '';
  }

  protected async registrar(): Promise<void> {
    if (this.enviando() || !this.puedeEditar()) return;
    const falta = this.validar();
    this.errorAlta.set(falta);
    if (falta) return;
    const id = this.personaId();
    const datos = new FormData();
    datos.append('tipo', this.tipo());
    datos.append('fechaEmision', this.emision());
    if (this.vencimiento()) datos.append('fechaVencimiento', this.vencimiento());
    if (this.observacion().trim()) datos.append('observacion', this.observacion().trim());
    if (this.archivo()) datos.append('archivo', this.archivo()!);
    this.enviando.set(true);
    try {
      await this.acciones.registrarDocumentoIngreso(id, datos);
      this.tipo.set(''); this.emision.set(''); this.vencimiento.set(''); this.observacion.set('');
      this.archivo.set(null);
      this.claveArchivo.update(n => n + 1);
      void this.cargar(id);
      this.cambiado.emit();
    } catch (e) {
      this.errorAlta.set(mensajeAccion(e, 'registrar documentos de ingreso'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirAnular(did: number): void {
    this.anulando.set(did); this.motivo.set(''); this.errorAnular.set('');
  }

  protected async confirmarAnular(): Promise<void> {
    const did = this.anulando();
    const m = this.motivo().trim();
    if (did === null || this.enviando()) return;
    if (!m) { this.errorAnular.set('El motivo de la anulaci\u00f3n es obligatorio.'); return; }
    const id = this.personaId();
    this.enviando.set(true);
    this.errorAnular.set('');
    try {
      await this.acciones.anularDocumentoIngreso(id, did, m);
      this.anulando.set(null);
      void this.cargar(id);
      this.cambiado.emit();
    } catch (e) {
      this.errorAnular.set(mensajeAccion(e, 'anular documentos de ingreso'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async descargar(d: DocumentoIngresoMeta): Promise<void> {
    this.errorDescarga.set('');
    try { await this.acciones.descargarDocumentoIngreso(this.personaId(), d.id, `${d.tipo}-${d.id}`); }
    catch (e) { this.errorDescarga.set(mensajeAccion(e, 'descargar documentos de ingreso')); }
  }
}
