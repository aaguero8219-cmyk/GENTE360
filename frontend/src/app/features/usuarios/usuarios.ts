import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Autorizacion } from '@core/auth/autorizacion';
import { mensajeAccion } from '@core/api/errores-api';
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
}
