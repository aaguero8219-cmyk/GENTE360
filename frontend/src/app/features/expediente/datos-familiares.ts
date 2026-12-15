import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
import { CondicionDiscapacidad, Dependiente, ExpedienteApi, ExpedienteAcciones } from '@core/api/expediente.api';
import { PARENTESCOS, TIPOS_DISCAPACIDAD, textoCatalogo } from '@core/api/personas.api';

/**
 * Dependientes (lectura) y condicion de discapacidad. La discapacidad es CONFIDENCIAL: la seccion solo existe con
 * discapacidad.ver y solo se edita con discapacidad.gestionar (la API es la autoridad).
 */
@Component({
  selector: 'g360-datos-familiares',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './datos-familiares.html',
})
export class DatosFamiliaresComponent {
  private readonly api = inject(ExpedienteApi);
  private readonly acciones = inject(ExpedienteAcciones);
  private readonly auth = inject(Autorizacion);

  readonly personaId = input.required<number>();

  protected readonly puedeVer = computed(() => this.auth.tienePermiso('discapacidad.ver'));
  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('discapacidad.gestionar'));
  protected readonly tipos = TIPOS_DISCAPACIDAD;
  protected readonly parentesco = (v: string) => PARENTESCOS[v] ?? v;
  protected readonly tipoTexto = (v?: string | null) => textoCatalogo(TIPOS_DISCAPACIDAD, v);

  protected readonly dependientes = signal<Dependiente[]>([]);
  protected readonly errorDep = signal('');
  protected readonly condicion = signal<CondicionDiscapacidad | null>(null);
  protected readonly errorDis = signal('');
  protected readonly editando = signal(false);
  protected readonly tiene = signal(false);
  protected readonly tipo = signal('');
  protected readonly descripcion = signal('');
  protected readonly ajustes = signal('');
  protected readonly guardando = signal(false);
  protected readonly errorGuardar = signal('');

  constructor() {
    effect(() => { const id = this.personaId(); void this.cargar(id); });
  }

  private async cargar(id: number): Promise<void> {
    this.errorDep.set(''); this.errorDis.set(''); this.editando.set(false);
    this.dependientes.set([]); this.condicion.set(null);
    try { const d = await this.api.dependientes(id); if (id === this.personaId()) this.dependientes.set(d); }
    catch { if (id === this.personaId()) this.errorDep.set('No se pudieron cargar los dependientes.'); }
    if (!this.puedeVer()) return;
    try { const c = await this.api.discapacidad(id); if (id === this.personaId()) this.condicion.set(c); }
    catch { if (id === this.personaId()) this.errorDis.set('No se pudo cargar la condici\u00f3n de discapacidad.'); }
  }

  protected fecha(iso?: string | null): string { return iso ? iso.slice(0, 10).split('-').reverse().join('/') : '\u2014'; }

  protected editar(): void {
    const c = this.condicion();
    this.tiene.set(c?.tieneDiscapacidad ?? false);
    this.tipo.set(c?.tipo ?? '');
    this.descripcion.set(c?.descripcion ?? '');
    this.ajustes.set(c?.ajustesRazonables ?? '');
    this.errorGuardar.set('');
    this.editando.set(true);
  }

  protected async guardar(): Promise<void> {
    if (this.guardando()) return;
    if (this.tiene() && !this.tipo()) { this.errorGuardar.set('El tipo de discapacidad es obligatorio.'); return; }
    this.guardando.set(true);
    this.errorGuardar.set('');
    try {
      const c = await this.acciones.guardarDiscapacidad(this.personaId(), {
        tieneDiscapacidad: this.tiene(),
        tipo: this.tiene() ? this.tipo() : undefined,
        descripcion: this.descripcion().trim() || undefined,
        ajustesRazonables: this.ajustes().trim() || undefined,
      });
      this.condicion.set(c);
      this.editando.set(false);
    } catch (e) {
      this.errorGuardar.set(mensajeAccion(e, 'registrar la condici\u00f3n de discapacidad'));
    } finally {
      this.guardando.set(false);
    }
  }
}
