import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AltaTipoPermiso, PermisosApi, TipoPermiso, UnidadMedida } from '@core/api/permisos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormTipo extends AltaTipoPermiso { id: number | null }

const NUEVO = (): FormTipo => ({
  id: null, nombre: '', codigo: '', conGoce: true, unidadMedida: 'Dias', afectaAntiguedad: false,
  topeAnual: null, requiereJustificacion: false, activo: true,
});

/** AfectaAntiguedad solo aplica a permisos en dias SIN goce (invariante tambien validada por la API). */
const aplicaAntiguedad = (f: { unidadMedida: UnidadMedida; conGoce: boolean }): boolean => f.unidadMedida === 'Dias' && !f.conGoce;

/** Configuracion de tipos de permiso/licencia. Todo exige permisos.configurar. */
@Component({
  selector: 'g360-config-permisos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-permisos.html',
})
export class ConfiguracionPermisosComponent implements OnInit {
  private readonly api = inject(PermisosApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly tipos = signal<TipoPermiso[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormTipo | null>(null);
  protected readonly afectaHabilitado = computed(() => { const f = this.form(); return !!f && aplicaAntiguedad(f); });
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('permisos.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Configuraci\u00f3n de permisos']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      const r = await this.api.tipos();
      if (id === this.peticion) this.tipos.set(r);
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver los tipos de permiso'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set(NUEVO());
  }

  protected editar(t: TipoPermiso): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ ...t });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.form.update((f) => {
      if (!f) return f;
      const n = { ...f, [campo]: valor };
      if (!aplicaAntiguedad(n)) n.afectaAntiguedad = false;
      return n;
    });
  }

  protected cambiarTope(v: unknown): void {
    const s = String(v ?? '').trim();
    const n = Number(s);
    this.cambiar('topeAnual', s === '' || !Number.isFinite(n) ? null : n);
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const nombre = f.nombre.trim();
    const codigo = f.codigo.trim();
    if (!nombre || !codigo) { this.error.set('El nombre y el c\u00f3digo son obligatorios.'); return; }
    if (f.topeAnual !== null && f.topeAnual < 0) { this.error.set('El tope anual no puede ser negativo.'); return; }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const a: AltaTipoPermiso = {
        nombre, codigo, conGoce: f.conGoce, unidadMedida: f.unidadMedida,
        afectaAntiguedad: aplicaAntiguedad(f) && f.afectaAntiguedad, topeAnual: f.topeAnual,
        requiereJustificacion: f.requiereJustificacion, activo: f.activo,
      };
      await (f.id === null ? this.api.crearTipo(a) : this.api.actualizarTipo(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar tipo de permiso'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(t: TipoPermiso): Promise<void> {
    if (!this.puedeEditar() || this.enviando() || !confirm(`\u00bfDesactivar \u00ab${t.nombre}\u00bb?`)) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const { id, ...resto } = t;
      await this.api.actualizarTipo(id, { ...resto, activo: false });
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'desactivar tipo de permiso'));
    } finally {
      this.enviando.set(false);
    }
  }
}
