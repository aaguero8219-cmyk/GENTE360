import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { AutoservicioApi, ClaseRespaldo, Respaldo } from '@core/api/autoservicio.api';
import { mensajeAccion } from '@core/api/errores-api';
import { EXTENSIONES_PERMITIDAS, TAMANO_MAXIMO_BYTES } from '@features/expediente/documento-carga';

/** Respaldos de un atestado propio: certificado o titulo y, si el curso lo pago la persona, el comprobante de pago. */
@Component({
  selector: 'g360-mis-respaldos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './mis-respaldos.html',
})
export class MisRespaldosComponent implements OnInit {
  private readonly api = inject(AutoservicioApi);

  readonly tipo = input.required<string>();
  readonly atestadoId = input.required<number>();
  /** Solo un atestado pendiente o en subsanacion admite archivos nuevos. */
  readonly editable = input(false);
  /** Capacitacion pagada por la persona: sin comprobante no otorga puntos de carrera. */
  readonly pideComprobante = input(false);

  protected readonly accept = EXTENSIONES_PERMITIDAS.map((e) => '.' + e).join(',');
  protected readonly formatos = EXTENSIONES_PERMITIDAS.join(', ');
  protected readonly docs = signal<Respaldo[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly clases = computed<{ clase: ClaseRespaldo; texto: string; falta: boolean }[]>(() => {
    const falta = (c: ClaseRespaldo) => !this.cargando() && !this.docs().some((d) => d.clase === c);
    const lista = [{ clase: 'certificado' as ClaseRespaldo, texto: 'Certificado o t\u00edtulo', falta: falta('certificado') }];
    if (this.pideComprobante()) lista.push({ clase: 'comprobante', texto: 'Comprobante de pago', falta: falta('comprobante') });
    return lista;
  });

  ngOnInit(): void { void this.cargar(); }

  private async cargar(): Promise<void> {
    try { this.docs.set(await this.api.respaldos(this.tipo(), this.atestadoId())); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar los respaldos')); } finally { this.cargando.set(false); }
  }

  protected async subir(clase: ClaseRespaldo, ev: Event): Promise<void> {
    const campo = ev.target as HTMLInputElement;
    const archivo = campo.files?.item(0);
    if (!archivo || this.enviando()) return;
    this.error.set('');
    this.aviso.set('');
    const ext = archivo.name.includes('.') ? archivo.name.split('.').pop()!.toLowerCase() : '';
    if (!EXTENSIONES_PERMITIDAS.includes(ext)) { this.error.set(`Tipo de archivo no permitido. Formatos aceptados: ${this.formatos}.`); return; }
    if (archivo.size === 0 || archivo.size > TAMANO_MAXIMO_BYTES) { this.error.set('El archivo debe tener contenido y pesar 10 MB como m\u00e1ximo.'); return; }
    this.enviando.set(true);
    try {
      await this.api.subirRespaldo(this.tipo(), this.atestadoId(), clase, archivo);
      campo.value = '';
      this.aviso.set(`Archivo adjuntado: ${archivo.name}.`);
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'adjuntar el respaldo')); } finally { this.enviando.set(false); }
  }

  protected async descargar(d: Respaldo): Promise<void> {
    this.error.set('');
    try { await this.api.descargarDocumento(d.id, d.nombre); } catch (e) { this.error.set(mensajeAccion(e, 'descargar el documento')); }
  }
}
