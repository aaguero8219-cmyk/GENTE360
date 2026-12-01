import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  AccionesPersonalApi, AltaTipoAccion, CLASES_MOVIMIENTO, ClaseMovimiento, TipoAccion, TipoAprobacion,
} from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormTipo { id: number | null; nombre: string; codigo: string; clase: ClaseMovimiento; tipoAprobacionId: number | null; activo: boolean }

const NUEVO = (): FormTipo => ({ id: null, nombre: '', codigo: '', clase: 'Traslado', tipoAprobacionId: null, activo: true });

/** Tipos de accion de personal: clase de movimiento y cadena de aprobacion. Exige acciones-personal.configurar. */
@Component({
  selector: 'g360-config-tipos-accion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-tipos-accion.html',
})
export class ConfiguracionTiposAccionComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly clases = CLASES_MOVIMIENTO;
  protected readonly tipos = signal<TipoAccion[]>([]);
  protected readonly aprobaciones = signal<TipoAprobacion[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormTipo | null>(null);
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('acciones-personal.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Tipos de acci\u00f3n de personal']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      const [t, a] = await Promise.all([this.api.tiposAccion(), this.api.tiposAprobacion()]);
      if (id === this.peticion) { this.tipos.set(t); this.aprobaciones.set(a); }
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver los tipos de acci\u00f3n'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  protected nombreAprobacion(id: number): string {
    return this.aprobaciones().find((a) => a.id === id)?.nombre ?? `#${id}`;
  }

  protected nombreClase(c: string): string {
    return this.clases.find((x) => x.valor === c)?.texto ?? c;
  }

  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set(NUEVO());
  }

  protected editar(t: TipoAccion): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ ...t });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected cambiarAprobacion(v: unknown): void {
    const n = Number(v);
    this.cambiar('tipoAprobacionId', v === '' || v === null || !Number.isFinite(n) ? null : n);
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const nombre = f.nombre.trim();
    const codigo = f.codigo.trim();
    if (!nombre || !codigo) { this.error.set('El nombre y el c\u00f3digo son obligatorios.'); return; }
    if (f.tipoAprobacionId === null) { this.error.set('Seleccione el tipo de aprobaci\u00f3n.'); return; }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const a: AltaTipoAccion = { nombre, codigo, clase: f.clase, tipoAprobacionId: f.tipoAprobacionId, activo: f.activo };
      await (f.id === null ? this.api.crearTipoAccion(a) : this.api.actualizarTipoAccion(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar tipo de acci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(t: TipoAccion): Promise<void> {
    if (!this.puedeEditar() || this.enviando() || !confirm(`\u00bfDesactivar \u00ab${t.nombre}\u00bb?`)) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const { id, ...resto } = t;
      await this.api.actualizarTipoAccion(id, { ...resto, activo: false });
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'desactivar tipo de acci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }
}
