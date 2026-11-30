import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion, textoDelApi } from '@core/api/errores-api';
import { RolLista, RolesApi } from '@core/api/roles.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { UsuarioLista, UsuariosApi } from '@core/api/usuarios.api';
import { ShellService } from '@shared/layout/shell.service';

/** Usuarios de la institucion: lista y enlace usuario-persona (busqueda con espera). */
@Component({
  selector: 'g360-usuarios',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './usuarios.html',
})
export class UsuariosComponent implements OnInit, OnDestroy {
  private readonly api = inject(UsuariosApi);
  private readonly personas = inject(PersonasApi);
  private readonly rolesApi = inject(RolesApi);
  private readonly shell = inject(ShellService);
  protected readonly auth = inject(Autorizacion);
  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private busqueda = 0;

  protected readonly items = signal<UsuarioLista[]>([]);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly sinPermiso = signal(false);

  protected readonly editando = signal<number | null>(null);
  protected readonly texto = signal('');
  protected readonly resultados = signal<Persona[]>([]);
  protected readonly elegida = signal<Persona | null>(null);
  protected readonly guardando = signal(false);
  protected readonly errorAccion = signal('');

  protected readonly modo = signal<'persona' | 'datos' | 'roles'>('persona');
  protected readonly roles = signal<RolLista[]>([]);
  protected readonly nuevo = signal(false);
  protected readonly fCorreo = signal('');
  protected readonly fNombre = signal('');
  protected readonly fActivo = signal(true);
  protected readonly fRoles = signal<Set<number>>(new Set());
  protected readonly errorForm = signal('');
  /** Los roles activos se cargaron bien: sin esto no se permite guardar (evita borrar roles). */
  protected readonly rolesListos = signal(false);
  protected readonly errorRoles = signal('');
  protected readonly rolesInactivos = signal<string[]>([]);
  /** Clave temporal recien generada: se muestra una sola vez. */
  protected readonly claveTemporal = signal<{ correo: string; clave: string } | null>(null);

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Usuarios']);
    void this.cargar();
  }

  ngOnDestroy(): void { clearTimeout(this.temporizador); }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.items.set(await this.api.listar());
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set('No se pudo cargar la lista de usuarios. Intente de nuevo.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected editar(u: UsuarioLista): void {
    this.nuevo.set(false);
    this.modo.set('persona');
    clearTimeout(this.temporizador);
    this.editando.set(u.id);
    this.texto.set('');
    this.resultados.set([]);
    this.elegida.set(null);
    this.errorAccion.set('');
  }

  protected cancelar(): void { clearTimeout(this.temporizador); this.editando.set(null); }

  protected alEscribir(v: string): void {
    this.texto.set(v);
    this.elegida.set(null);
    clearTimeout(this.temporizador);
    const q = v.trim();
    if (!q) { this.resultados.set([]); return; }
    this.temporizador = setTimeout(() => void this.buscar(q), 300);
  }

  private async buscar(q: string): Promise<void> {
    const id = ++this.busqueda;
    try {
      const r = await this.personas.listar({ q, tamano: 8 });
      if (id === this.busqueda) this.resultados.set(r.items);
    } catch {
      if (id === this.busqueda) this.resultados.set([]);
    }
  }

  protected elegir(p: Persona): void { this.elegida.set(p); this.resultados.set([]); }

  protected nombreCompleto(p: Persona): string {
    return [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ');
  }

  protected guardar(u: UsuarioLista): void {
    const p = this.elegida();
    if (p) void this.asignar(u, p.id);
  }

  protected desligar(u: UsuarioLista): void { void this.asignar(u, null); }

  private async asignar(u: UsuarioLista, personaId: number | null): Promise<void> {
    this.guardando.set(true);
    this.errorAccion.set('');
    try {
      await this.api.asignarPersona(u.id, personaId);
      this.editando.set(null);
      await this.cargar();
    } catch (e) {
      this.errorAccion.set(e instanceof HttpErrorResponse && e.status === 409
        ? 'Esa persona ya est\u00e1 ligada a otro usuario activo.'
        : mensajeAccion(e, 'asignar la persona'));
    } finally {
      this.guardando.set(false);
    }
  }

  private async cargarRoles(): Promise<boolean> {
    this.rolesListos.set(false);
    this.errorRoles.set('');
    try {
      this.roles.set((await this.rolesApi.listar()).filter(r => r.activo));
      this.rolesListos.set(true);
      return true;
    } catch (e) {
      this.roles.set([]);
      const msg = e instanceof HttpErrorResponse && e.status === 403
        ? 'No tiene permiso para consultar los roles (se requiere el permiso roles.ver).'
        : 'No se pudo cargar la lista de roles. Intente de nuevo.';
      this.errorRoles.set(msg);
      this.errorForm.set(msg);
      return false;
    }
  }

  protected alternarRol(id: number, marcado: boolean): void {
    const s = new Set(this.fRoles());
    if (marcado) s.add(id); else s.delete(id);
    this.fRoles.set(s);
  }

  protected abrirNuevo(): void {
    this.editando.set(null);
    this.fCorreo.set('');
    this.fNombre.set('');
    this.fRoles.set(new Set());
    this.errorForm.set('');
    this.nuevo.set(true);
    void this.cargarRoles();
  }

  protected cancelarNuevo(): void { this.nuevo.set(false); }

  protected async crear(): Promise<void> {
    const correo = this.fCorreo().trim();
    const nombre = this.fNombre().trim();
    if (!correo || !nombre) { this.errorForm.set('Indique el correo y el nombre.'); return; }
    this.guardando.set(true);
    this.errorForm.set('');
    try {
      const r = await this.api.crear({ correo, nombre, rolIds: [...this.fRoles()] });
      this.claveTemporal.set({ correo, clave: r.claveTemporal });
      this.nuevo.set(false);
      await this.cargar();
    } catch (e) {
      this.errorForm.set(e instanceof HttpErrorResponse && e.status === 409
        ? (textoDelApi(e) || 'Ya existe un usuario con ese correo.')
        : mensajeAccion(e, 'crear el usuario'));
    } finally {
      this.guardando.set(false);
    }
  }

  protected abrirDatos(u: UsuarioLista): void {
    this.nuevo.set(false);
    this.editando.set(u.id);
    this.modo.set('datos');
    this.fNombre.set(u.nombre);
    this.fActivo.set(u.activo);
    this.errorAccion.set('');
  }

  protected async guardarDatos(u: UsuarioLista): Promise<void> {
    const nombre = this.fNombre().trim();
    if (!nombre) { this.errorAccion.set('Indique el nombre.'); return; }
    await this.ejecutar(async () => { await this.api.editar(u.id, { nombre, activo: this.fActivo() }); }, 'guardar el usuario');
  }

  protected async alternarActivo(u: UsuarioLista): Promise<void> {
    this.editando.set(null);
    await this.ejecutar(async () => { await this.api.editar(u.id, { nombre: u.nombre, activo: !u.activo }); },
      u.activo ? 'desactivar el usuario' : 'activar el usuario');
  }

  protected async abrirRoles(u: UsuarioLista): Promise<void> {
    this.nuevo.set(false);
    this.editando.set(u.id);
    this.modo.set('roles');
    this.errorAccion.set('');
    this.fRoles.set(new Set());
    this.rolesInactivos.set([]);
    if (!await this.cargarRoles()) return;
    const activos = this.roles().map(r => r.nombre);
    this.rolesInactivos.set(u.roles.filter(n => !activos.includes(n)));
    this.fRoles.set(new Set(this.roles().filter(r => u.roles.includes(r.nombre)).map(r => r.id)));
  }

  protected async guardarRoles(u: UsuarioLista): Promise<void> {
    if (!this.rolesListos()) return;
    await this.ejecutar(async () => { await this.api.asignarRoles(u.id, [...this.fRoles()]); }, 'asignar los roles');
  }

  protected async resetear(u: UsuarioLista): Promise<void> {
    this.editando.set(null);
    this.errorAccion.set('');
    this.guardando.set(true);
    try {
      const r = await this.api.resetClave(u.id);
      this.claveTemporal.set({ correo: u.correo, clave: r.claveTemporal });
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'restablecer la clave'));
    } finally {
      this.guardando.set(false);
    }
  }

  /** Ejecuta una escritura; en error deja el mensaje (en el panel abierto o sobre la tabla). */
  private async ejecutar(accion: () => Promise<void>, verbo: string): Promise<void> {
    this.guardando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
      this.editando.set(null);
      await this.cargar();
    } catch (e) {
      this.errorAccion.set(e instanceof HttpErrorResponse && e.status === 409
        ? (textoDelApi(e) || 'La operaci\u00f3n deja a la instituci\u00f3n sin un administrador activo.')
        : mensajeAccion(e, verbo));
    } finally {
      this.guardando.set(false);
    }
  }
}
