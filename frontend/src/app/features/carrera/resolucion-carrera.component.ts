import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { CarreraService, Denegada, Estudio, Juicio, RequisitoMano, Resuelta } from './carrera.service';
import { fechaCR } from './formato';

/**
 * Resolucion de una solicitud de carrera (carrera.resolver): aprobar con clave (step-up) o firma digital RUBRICA, denegar con motivo y bajar el PDF.
 * Misma UX que la aprobacion del Manual de Puestos: el backend no expone si RUBRICA esta habilitada, asi que se ofrece y se oculta ante el 400.
 */
@Component({
  selector: 'g360-resolucion-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './resolucion-carrera.component.html',
})
export class ResolucionCarreraComponent {
  private readonly api = inject(CarreraService);
  private readonly auth = inject(Autorizacion);

  readonly estudio = input.required<Estudio>();
  readonly juicios = input<Juicio[]>([]);
  readonly requisitoMano = input<RequisitoMano | null>(null);
  readonly resuelta = output<void>();

  /** Con cadena de aprobacion, la resolucion es de las personas del ultimo paso (la API tambien lo exige). */
  protected readonly puedeResolver = computed(() => this.auth.tienePermiso('carrera.resolver') && this.estudio().cadena?.puedoResolver !== false);
  protected readonly faltanPasos = computed(() => this.estudio().cadena?.listaParaResolver === false);
  protected readonly abierta = computed(() => ['Recibida', 'EnEstudio'].includes(this.estudio().estado));
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly firmaDisponible = signal(true);
  protected readonly denegando = signal(false);
  protected readonly motivo = signal('');
  protected readonly resultado = signal<Resuelta | null>(null);
  protected readonly denegada = signal<Denegada | null>(null);
  protected readonly urlFirma = signal<string | null>(null);
  protected readonly fecha = fechaCR;

  private datos() { return { juicios: this.juicios(), requisitoAMano: this.requisitoMano() }; }

  protected async aprobarPorClave(): Promise<void> {
    await this.ejecutar(async () => { this.resultado.set(await this.api.resolverPorClave(this.estudio().solicitudId, this.datos())); this.resuelta.emit(); }, 'aprobar la solicitud');
  }

  protected async aprobarPorFirma(): Promise<void> {
    await this.ejecutar(async () => {
      const r = await this.api.resolverPorFirma(this.estudio().solicitudId, this.datos());
      this.resultado.set(r);
      this.abrirUrl(r.urlFirma);
      this.resuelta.emit();
    }, 'enviar la solicitud a firma', (e) => {
      if (e instanceof HttpErrorResponse && e.status === 409 && typeof e.error?.urlFirma === 'string') { this.urlFirma.set(e.error.urlFirma); this.abrirUrl(e.error.urlFirma); return ''; }
      if (e instanceof HttpErrorResponse && e.status === 400 && JSON.stringify(e.error ?? '').includes('no est\u00e1 habilitada')) {
        this.firmaDisponible.set(false);
        return 'La firma digital no est\u00e1 habilitada para esta instituci\u00f3n; use la confirmaci\u00f3n con clave.';
      }
      return null;
    });
  }

  protected async denegar(): Promise<void> {
    const m = this.motivo().trim();
    if (!m) return;
    await this.ejecutar(async () => { this.denegada.set(await this.api.denegar(this.estudio().solicitudId, m)); this.denegando.set(false); this.resuelta.emit(); }, 'denegar la solicitud');
  }

  protected async descargarPdf(): Promise<void> {
    const e = this.estudio();
    await this.ejecutar(async () => {
      // El backend archiva el PDF como resolucion-carrera-<Numero>.pdf (CarreraResolucionEndpoints.ArchivarResolucionAsync; Numero = SC-######, igual a estudio.numero).
      // Follow-up: exponer documentoResolucionId en el estudio para evitar depender del nombre.
      const nombre = `resolucion-carrera-${e.numero}.pdf`;
      const doc = (await this.api.documentosPersona(e.personaId)).find((d) => d.nombre === nombre);
      if (!doc) { this.error.set('No se encontr\u00f3 el PDF de la resoluci\u00f3n entre los documentos visibles del expediente (puede no haberse generado a\u00fan o no tener acceso a ese documento).'); return; }
      await this.api.descargarDocumento(e.personaId, doc.id, nombre);
    }, 'descargar el PDF de la resoluci\u00f3n');
  }

  protected abrirUrl(url: string | null | undefined): void {
    if (!url) return;
    const w = window.open(url, '_blank');
    if (w) w.opener = null; else window.location.assign(url);
  }

  private async ejecutar(accion: () => Promise<void>, verbo: string, manejar?: (e: unknown) => string | null): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    try { await accion(); }
    catch (e) { const m = manejar?.(e); this.error.set(m ?? mensajeAccion(e, verbo)); }
    finally { this.enviando.set(false); }
  }
}
