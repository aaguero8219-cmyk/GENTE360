import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, output, signal } from '@angular/core';
import { mensajeAccion } from '@core/api/errores-api';
import { ExpedienteAcciones, ExpedienteApi } from '@core/api/expediente.api';

const EXTENSIONES = ['png', 'jpg', 'jpeg'];
const TAMANO_MAXIMO = 5 * 1024 * 1024;

/** Foto de la persona (o sus iniciales). La imagen se pide autenticada como blob; subir exige personas.editar. */
@Component({
  selector: 'g360-foto-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div style="display:flex;flex-direction:column;align-items:center;gap:6px;flex:none">
      @if (url()) {
        <img [src]="url()" alt="Fotograf&iacute;a de la persona" style="width:84px;height:84px;border-radius:20px;object-fit:cover">
      } @else {
        <div class="a-azul" style="width:84px;height:84px;border-radius:20px;display:grid;place-items:center;color:#fff;font-weight:800;font-size:30px">{{ iniciales() }}</div>
      }
      @if (editable()) {
        <label class="btn btn-sec btn-mini" style="cursor:pointer">
          <span>{{ subiendo() ? 'Subiendo&hellip;' : 'Cambiar foto' }}</span>
          <input type="file" accept=".png,.jpg,.jpeg" style="display:none" [disabled]="subiendo()" (change)="elegir($event)">
        </label>
      }
      @if (error()) { <div class="muted" role="alert" style="font-size:12px;max-width:120px;color:var(--err,#b42318)">{{ error() }}</div> }
    </div>
  `,
})
export class FotoPersonaComponent {
  private readonly api = inject(ExpedienteApi);
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly destruido = inject(DestroyRef);

  readonly personaId = input.required<number>();
  readonly fotoUrl = input<string | null | undefined>(null);
  readonly iniciales = input('');
  readonly editable = input(false);
  readonly subida = output<void>();
  private readonly version = signal(0);

  protected readonly url = signal<string | null>(null);
  protected readonly subiendo = signal(false);
  protected readonly error = signal('');
  private objeto: string | null = null;

  constructor() {
    effect(() => { void this.cargar(this.fotoUrl(), this.version()); });
    this.destruido.onDestroy(() => this.liberar());
  }

  private liberar(): void {
    if (this.objeto) { URL.revokeObjectURL(this.objeto); this.objeto = null; }
  }

  private async cargar(ruta: string | null | undefined, actual: number): Promise<void> {
    this.liberar();
    this.url.set(null);
    if (!ruta) return;
    try {
      const blob = await this.api.foto(ruta);
      if (ruta !== this.fotoUrl() || actual !== this.version()) return;
      this.objeto = URL.createObjectURL(blob);
      this.url.set(this.objeto);
    } catch { /* sin foto visible: se muestran las iniciales */ }
  }

  protected async elegir(ev: Event): Promise<void> {
    const input = ev.target as HTMLInputElement;
    const a = input.files?.item(0);
    input.value = '';
    if (!a || this.subiendo()) return;
    this.error.set('');
    const ext = a.name.includes('.') ? a.name.split('.').pop()!.toLowerCase() : '';
    if (!EXTENSIONES.includes(ext)) { this.error.set('La foto debe ser png, jpg o jpeg.'); return; }
    if (a.size === 0 || a.size > TAMANO_MAXIMO) { this.error.set('La foto debe pesar entre 1 byte y 5 MB.'); return; }
    const datos = new FormData();
    datos.append('archivo', a);
    this.subiendo.set(true);
    try {
      await this.acciones.subirFoto(this.personaId(), datos);
      this.version.update(v => v + 1);
      this.subida.emit();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cambiar la foto'));
    } finally {
      this.subiendo.set(false);
    }
  }
}
