import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi, TipoDocumental } from '@core/api/catalogos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ExpedienteAcciones } from '@core/api/expediente.api';

/** Mismo limite y tipos que el backend (Documentos:TamanoMaximoBytes por defecto, 10 MB). */
export const TAMANO_MAXIMO_BYTES = 10 * 1024 * 1024;
export const EXTENSIONES_PERMITIDAS = ['pdf', 'png', 'jpg', 'jpeg', 'doc', 'docx', 'xls', 'xlsx', 'txt'];

/** Carga multipart de un documento al expediente, con validacion previa de tamano y tipo. */
@Component({
  selector: 'g360-documento-carga',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './documento-carga.html',
})
export class DocumentoCargaComponent implements OnInit {
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly catalogos = inject(CatalogosApi);

  readonly personaId = input.required<number>();
  /** Amarre opcional a una fila de atestado (ambos o ninguno): p. ej. 'capacitaciones' + id. */
  readonly entidadTipo = input<string | undefined>(undefined);
  readonly entidadId = input<number | undefined>(undefined);
  readonly subido = output<void>();
  readonly cancelado = output<void>();

  protected readonly extensiones = EXTENSIONES_PERMITIDAS.join(', ');
  protected readonly accept = EXTENSIONES_PERMITIDAS.map(e => '.' + e).join(',');
  protected readonly tipos = signal<TipoDocumental[]>([]);
  protected readonly tipoId = signal('');
  protected readonly nombre = signal('');
  protected readonly confidencialidad = signal('normal');
  protected readonly archivo = signal<File | null>(null);
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly errorCatalogo = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  ngOnInit(): void {
    this.catalogos.tiposDocumentales()
      .then(t => this.tipos.set(t.filter(x => x.activo)))
      .catch(() => this.errorCatalogo.set('No se pudieron cargar los tipos documentales. Recargue la p\u00e1gina.'));
  }

  protected elegirArchivo(ev: Event): void {
    this.archivo.set((ev.target as HTMLInputElement).files?.item(0) ?? null);
  }

  private validar(): string[] {
    const msgs: string[] = [];
    const a = this.archivo();
    if (!a) msgs.push('Seleccione el archivo que desea subir.');
    else {
      const ext = a.name.includes('.') ? a.name.split('.').pop()!.toLowerCase() : '';
      if (!EXTENSIONES_PERMITIDAS.includes(ext)) msgs.push(`Tipo de archivo no permitido. Formatos aceptados: ${this.extensiones}.`);
      if (a.size === 0) msgs.push('El archivo est\u00e1 vac\u00edo.');
      else if (a.size > TAMANO_MAXIMO_BYTES) msgs.push('El archivo supera el tama\u00f1o m\u00e1ximo de 10 MB.');
    }
    if (!this.tipoId()) msgs.push('El tipo documental es obligatorio.');
    if (this.nombre().trim().length > 300) msgs.push('El nombre admite 300 caracteres como m\u00e1ximo.');
    return msgs;
  }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const falta = this.validar();
    this.faltantes.set(falta);
    if (falta.length) return;

    const datos = new FormData();
    datos.append('archivo', this.archivo()!);
    datos.append('tipoDocumentalId', this.tipoId());
    datos.append('confidencialidad', this.confidencialidad());
    if (this.nombre().trim()) datos.append('nombre', this.nombre().trim());
    const et = this.entidadTipo();
    const ei = this.entidadId();
    if (et && ei !== undefined && ei !== null) {
      datos.append('entidadTipo', et);
      datos.append('entidadId', String(ei));
    }
    this.enviando.set(true);
    try {
      await this.acciones.subirDocumento(this.personaId(), datos);
      this.exito.set('Documento cargado.');
      this.subido.emit();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cargar documentos'));
    } finally {
      this.enviando.set(false);
    }
  }
}
