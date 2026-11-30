import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PermisoCatalogo, RolLista, RolesApi } from '@core/api/roles.api';
import { mensajeAccion, textoDelApi } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface Formulario { id: number | null; nombre: string; esAdmin: boolean; activo: boolean; permisos: Set<string> }
interface GrupoPermisos { recurso: string; items: PermisoCatalogo[] }

const VACIO = (): Formulario => ({ id: null, nombre: '', esAdmin: false, activo: true, permisos: new Set<string>() });

/** Roles de la institucion y sus permisos. Lectura con roles.ver; escritura solo con roles.editar. */
@Component({
  selector: 'g360-roles',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './roles.html',
})
export class RolesComponent implements OnInit {
  private readonly api = inject(RolesApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly roles = signal<RolLista[]>([]);
  protected readonly catalogo = signal<PermisoCatalogo[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<Formulario | null>(null);

  protected puedeEditar(): boolean { return this.auth.tienePermiso('roles.editar'); }

  /** Catalogo de permisos agrupado por recurso, en orden alfabetico. */
  protected readonly grupos = computed<GrupoPermisos[]>(() => {
    const mapa = new Map<string, PermisoCatalogo[]>();
    for (const p of this.catalogo()) mapa.set(p.recurso, [...(mapa.get(p.recurso) ?? []), p]);
    return [...mapa.entries()]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([recurso, items]) => ({ recurso, items }));
  });

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Roles']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const [roles, catalogo] = await Promise.all([this.api.listar(), this.api.permisos()]);
      this.roles.set(roles);
      this.catalogo.set(catalogo);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver los roles'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected nueva(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set(VACIO());
  }

  protected editar(r: RolLista): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ id: r.id, nombre: r.nombre, esAdmin: r.esAdmin, activo: r.activo, permisos: new Set(r.permisos) });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof Formulario>(campo: K, valor: Formulario[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected togglePermiso(clave: string, marcado: boolean): void {
    this.form.update((f) => {
      if (!f) return f;
      const permisos = new Set(f.permisos);
      if (marcado) permisos.add(clave); else permisos.delete(clave);
      return { ...f, permisos };
    });
  }

  private mensaje(e: unknown): string {
    if (e instanceof HttpErrorResponse && e.status === 409) {
      return textoDelApi(e) || 'La instituci\u00f3n no puede quedar sin un rol administrador activo, o el nombre ya existe.';
    }
    return mensajeAccion(e, 'guardar el rol');
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar()) return;
    const nombre = f.nombre.trim();
    if (!nombre) {
      this.error.set('El nombre es obligatorio.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const permisos = [...f.permisos];
      if (f.id === null) await this.api.crear({ nombre, esAdmin: f.esAdmin, permisos });
      else await this.api.actualizar(f.id, { nombre, esAdmin: f.esAdmin, activo: f.activo, permisos });
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(this.mensaje(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(r: RolLista): Promise<void> {
    if (!this.puedeEditar()) return;
    if (!confirm(`\u00bfDesactivar el rol \u00ab${r.nombre}\u00bb?`)) return;
    this.error.set('');
    this.exito.set('');
    try {
      await this.api.desactivar(r.id);
      this.exito.set(`Se desactiv\u00f3 \u00ab${r.nombre}\u00bb.`);
      await this.cargar();
    } catch (e) {
      this.error.set(this.mensaje(e));
    }
  }
}
