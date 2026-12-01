import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccionesPersonalApi, TipoAprobacion } from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormTipo { id: number | null; nombre: string; activo: boolean }

/** Cadenas de aprobacion: cada nivel (orden) admite varias personas; basta una por nivel. Exige acciones-personal.configurar. */
@Component({
  selector: 'g360-config-tipos-aprobacion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-tipos-aprobacion.html',
})
export class ConfiguracionTiposAprobacionComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly tipos = signal<TipoAprobacion[]>([]);
  protected readonly personas = signal<Persona[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormTipo | null>(null);
  /** Tipo cuyos pasos se editan y su cadena en edicion: un arreglo de personaIds por nivel (indice + 1 = orden). */
  protected readonly editando = signal<TipoAprobacion | null>(null);
  protected readonly niveles = signal<number[][]>([]);
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('acciones-personal.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Cadenas de aprobaci\u00f3n']);
    void this.cargar();
    void this.cargarPersonas();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      const r = await this.api.tiposAprobacion();
      if (id === this.peticion) this.tipos.set(r);
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver los tipos de aprobaci\u00f3n'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  private async cargarPersonas(): Promise<void> {
    try {
      this.personas.set((await this.personasApi.listar({ tamano: 200 })).items);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cargar las personas'));
    }
  }

  protected nombrePersona(id: number): string {
    const p = this.personas().find((x) => x.id === id);
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : `Persona ${id}`;
  }

  // ---- Tipo (nombre / activo) ----
  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.limpiar();
    this.editando.set(null);
    this.form.set({ id: null, nombre: '', activo: true });
  }

  protected editar(t: TipoAprobacion): void {
    if (!this.puedeEditar()) return;
    this.limpiar();
    this.form.set({ id: t.id, nombre: t.nombre, activo: t.activo });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const nombre = f.nombre.trim();
    if (!nombre) { this.error.set('El nombre es obligatorio.'); return; }
    this.limpiar();
    this.enviando.set(true);
    try {
      const a = { nombre, activo: f.activo };
      await (f.id === null ? this.api.crearTipoAprobacion(a) : this.api.actualizarTipoAprobacion(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar tipo de aprobaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  // ---- Editor de pasos ----
  protected seleccionar(t: TipoAprobacion): void {
    this.limpiar();
    this.form.set(null);
    this.editando.set(t);
    const porOrden = new Map<number, number[]>();
    for (const p of [...t.pasos].sort((a, b) => a.orden - b.orden)) {
      porOrden.set(p.orden, [...(porOrden.get(p.orden) ?? []), p.aprobadorPersonaId]);
    }
    this.niveles.set([...porOrden.keys()].sort((a, b) => a - b).map((k) => porOrden.get(k)!));
  }

  protected cerrarEditor(): void { this.editando.set(null); }

  protected agregarNivel(personaId: number): void {
    if (!this.puedeEditar() || !personaId) return;
    this.niveles.update((n) => [...n, [personaId]]);
  }

  /** Suma una persona al nivel (varias por orden); la misma persona no se repite dentro del nivel. */
  protected agregarAlNivel(idx: number, personaId: number): void {
    if (!this.puedeEditar() || !personaId) return;
    this.niveles.update((n) => n.map((nivel, i) => (i === idx && !nivel.includes(personaId) ? [...nivel, personaId] : nivel)));
  }

  /** Quita una persona; un nivel que queda vacio desaparece. */
  protected quitar(idx: number, personaId: number): void {
    if (!this.puedeEditar()) return;
    this.niveles.update((n) => n.map((nivel, i) => (i === idx ? nivel.filter((p) => p !== personaId) : nivel)).filter((nivel) => nivel.length > 0));
  }

  protected subir(idx: number): void { this.mover(idx, -1); }
  protected bajar(idx: number): void { this.mover(idx, 1); }

  private mover(idx: number, d: number): void {
    if (!this.puedeEditar()) return;
    const j = idx + d;
    this.niveles.update((n) => {
      if (j < 0 || j >= n.length) return n;
      const c = [...n];
      [c[idx], c[j]] = [c[j], c[idx]];
      return c;
    });
  }

  /** Reenumera los niveles 1..n (contiguos) y reemplaza los pasos del tipo. */
  protected async guardarPasos(): Promise<void> {
    const t = this.editando();
    if (!t || !this.puedeEditar() || this.enviando()) return;
    const pasos = this.niveles().flatMap((nivel, i) => nivel.map((p) => ({ orden: i + 1, aprobadorPersonaId: p })));
    this.limpiar();
    this.enviando.set(true);
    try {
      await this.api.guardarPasos(t.id, pasos);
      this.exito.set('Cadena de aprobaci\u00f3n guardada.');
      this.editando.set(null);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar la cadena de aprobaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  private limpiar(): void {
    this.error.set('');
    this.exito.set('');
  }
}
