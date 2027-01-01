import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { DocumentoMeta, ExpedienteApi } from '@core/api/expediente.api';
import { AnualidadAlta, PagoAnualidades, Periodos, PeriodosApi, RegistroAnualidad, fechaCorta } from '@core/api/periodos.api';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { VacacionesVigentesComponent } from './vacaciones-vigentes';

const SITUACIONES: Record<string, { texto: string; clase: string }> = {
  EnCurso: { texto: 'En curso', clase: 'b-in' },
  SinReconocer: { texto: 'Cumplido, sin reconocer', clase: 'b-gris' },
  PorAprobar: { texto: 'Por aprobar', clase: 'b-av' },
  Reconocida: { texto: 'Reconocida', clase: 'b-ok' },
};
const ESTADOS: Record<string, { texto: string; clase: string }> = {
  Registrado: { texto: 'Por aprobar', clase: 'b-av' },
  Aprobado: { texto: 'Reconocido', clase: 'b-ok' },
  Rechazado: { texto: 'Rechazado', clase: 'b-er' },
  Anulado: { texto: 'Anulado', clase: 'b-gris' },
};
/** Texto de cada situacion del pago; null = no hay nada que decir. */
const PAGOS: Record<string, { texto: string; clase: string } | null> = {
  ModuloInactivo: null,
  SinAnualidades: null,
  AlDia: { texto: 'El total de anualidades aprobadas ya se paga por planilla.', clase: 'n-ok' },
  PorRevisar: { texto: 'El total est\u00e1 en planillas, en \u00abPor revisar\u00bb. Se paga cuando otra persona lo apruebe all\u00ed.', clase: 'n-in' },
  PorEnviar: { texto: 'El total de anualidades aprobadas a\u00fan no se ha enviado a planillas.', clase: 'n-av' },
  PropuestaDistinta: { texto: 'Planillas tiene pendiente una propuesta con otro total. Debe resolverse antes de enviar el nuevo.', clase: 'n-av' },
  PorCerrar: { texto: 'La persona ya no tiene anualidades aprobadas y planillas las sigue pagando: debe cerrarse el plus en planillas.', clase: 'n-er' },
  SalarioGlobal: { texto: 'No se env\u00eda a planillas: la persona tiene salario global, que no admite anualidades.', clase: 'n-in' },
  SinPlus: { texto: 'No se puede pagar todav\u00eda: falta en planillas un plus de tipo A\u00f1os con su concepto de pago.', clase: 'n-av' },
  VariosPluses: { texto: 'No se env\u00eda a planillas: hay m\u00e1s de un plus de tipo A\u00f1os activo y debe quedar solo uno.', clase: 'n-av' },
};
const ALTA = { origen: 'OtraInstitucion', entidad: '', primerAnio: '', desde: '', hasta: '', cantidad: '', rige: '', resolucion: '', documentoId: '', observacion: '' };
type CampoAlta = keyof typeof ALTA;

/** Periodos de vacaciones vigentes, anualidades en la institucion y periodos reconocidos de otras. Persona null = lo propio, solo lectura. */
@Component({
  selector: 'g360-periodos-anualidades',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, VacacionesVigentesComponent, MotivoFormComponent],
  templateUrl: './periodos-anualidades.html',
})
export class PeriodosAnualidadesComponent {
  readonly persona = input<number | null>(null);
  /** Solo la tarjeta de vacaciones vigentes y los totales (resumen del expediente). */
  readonly compacto = input(false);

  private readonly api = inject(PeriodosApi);
  private readonly expediente = inject(ExpedienteApi);
  private readonly auth = inject(Autorizacion);

  protected readonly datos = signal<Periodos | null>(null);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly errorAccion = signal('');
  protected readonly enviando = signal(false);
  protected readonly vista = signal<'actuales' | 'reconocidos'>('actuales');
  protected readonly pago = signal<PagoAnualidades | null>(null);
  protected readonly textoPago = computed(() => { const p = this.pago(); return p ? PAGOS[p.situacion] ?? null : null; });
  protected readonly alta = signal<typeof ALTA | null>(null);
  protected readonly documentos = signal<DocumentoMeta[]>([]);
  protected readonly motivo = signal<{ id: number; accion: 'rechazar' | 'anular' } | null>(null);
  protected readonly clavesMotivo = computed(() => { const m = this.motivo(); return m ? [m.accion + m.id] : []; });

  protected readonly fecha = fechaCorta;
  protected readonly situacion = (s: string) => SITUACIONES[s] ?? { texto: s, clase: 'b-gris' };
  protected readonly estado = (s: string) => ESTADOS[s] ?? { texto: s, clase: 'b-gris' };
  protected readonly puedeGestionar = computed(() => this.persona() !== null && this.auth.tienePermiso('anualidades.gestionar'));
  protected readonly puedeAprobar = computed(() => this.persona() !== null && this.auth.tienePermiso('anualidades.aprobar'));
  protected readonly propios = computed(() => this.registros('Institucion'));
  protected readonly externos = computed(() => this.registros('OtraInstitucion'));

  constructor() {
    effect(() => {
      const id = this.persona();
      untracked(() => { this.datos.set(null); this.pago.set(null); this.alta.set(null); this.motivo.set(null); this.aviso.set(''); void this.cargar(id); });
    });
  }

  private registros(origen: string): RegistroAnualidad[] {
    return (this.datos()?.registros ?? []).filter(r => r.origen === origen).sort((a, b) => (a.primerAnio ?? 0) - (b.primerAnio ?? 0) || (a.desde ?? '').localeCompare(b.desde ?? ''));
  }

  protected async cargar(id = this.persona()): Promise<void> {
    this.error.set('');
    try {
      const d = await this.api.periodos(id);
      if (id === this.persona()) this.datos.set(d);
      if (id !== null && !this.compacto() && (this.puedeGestionar() || this.puedeAprobar())) {
        // Si planillas no responde, los periodos se ven igual.
        const p = await this.api.pago(id).catch(() => null);
        if (id === this.persona()) this.pago.set(p);
      }
    } catch (e) {
      if (id === this.persona()) this.error.set(mensajeAccion(e, 'consultar los per\u00edodos y anualidades'));
    }
  }

  protected async abrirAlta(origen: 'Institucion' | 'OtraInstitucion'): Promise<void> {
    this.errorAccion.set('');
    this.aviso.set('');
    const primero = this.datos()?.institucion.anios.find(a => a.situacion === 'SinReconocer')?.numero;
    this.alta.set({ ...ALTA, origen, primerAnio: origen === 'Institucion' && primero ? String(primero) : '', cantidad: origen === 'Institucion' ? '1' : '' });
    try { this.documentos.set(await this.expediente.documentos(this.persona()!)); } catch { this.documentos.set([]); }
  }

  protected poner(campo: CampoAlta, valor: string): void { this.alta.update(a => (a ? { ...a, [campo]: valor } : a)); }

  protected async guardar(): Promise<void> {
    const a = this.alta();
    if (!a || this.enviando()) return;
    const cuerpo: AnualidadAlta = {
      origen: a.origen as AnualidadAlta['origen'], cantidad: Number(a.cantidad), rige: a.rige, resolucion: a.resolucion.trim(),
      documentoId: a.documentoId ? Number(a.documentoId) : undefined, observacion: a.observacion.trim() || undefined,
      ...(a.origen === 'Institucion' ? { primerAnio: Number(a.primerAnio) } : { entidad: a.entidad.trim(), desde: a.desde, hasta: a.hasta }),
    };
    const externo = a.origen === 'OtraInstitucion';
    if (!cuerpo.rige || !cuerpo.resolucion || !(cuerpo.cantidad >= 1) || (externo ? !cuerpo.entidad || !cuerpo.desde || !cuerpo.hasta : !(cuerpo.primerAnio! >= 1))) {
      this.errorAccion.set('Complete los campos obligatorios.');
      return;
    }
    await this.accion(async () => { await this.api.registrar(this.persona()!, cuerpo); this.alta.set(null); }, 'Registrado. Falta que otra persona autorizada lo apruebe.', 'registrar anualidades');
  }

  protected aprobar(r: RegistroAnualidad): Promise<void> {
    return this.accion(() => this.api.resolver(this.persona()!, r.id, 'aprobar'), 'Anualidades reconocidas.', 'aprobar anualidades');
  }

  protected enviarPago(): Promise<void> {
    return this.accion(() => this.api.enviarPago(this.persona()!), 'Enviado a planillas para su revisi\u00f3n.', 'enviar anualidades a planillas');
  }

  protected confirmarMotivo(texto: string): Promise<void> {
    const m = this.motivo()!;
    return this.accion(async () => { await this.api.resolver(this.persona()!, m.id, m.accion, texto); this.motivo.set(null); },
      m.accion === 'anular' ? 'Registro anulado.' : 'Registro rechazado.', m.accion + ' anualidades');
  }

  private async accion(f: () => Promise<unknown>, aviso: string, que: string): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.errorAccion.set('');
    this.aviso.set('');
    try {
      await f();
      this.aviso.set(aviso);
      await this.cargar();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, que));
    } finally {
      this.enviando.set(false);
    }
  }
}
