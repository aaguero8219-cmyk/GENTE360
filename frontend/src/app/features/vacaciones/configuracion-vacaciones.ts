import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi, Unidad } from '@core/api/catalogos.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { Aprobador, Feriado, Programa, Tramo, VacacionesConfigApi } from '@core/api/vacaciones.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

type Seccion = 'programas' | 'feriados' | 'aprobadores';
interface FormPrograma { id: number | null; nombre: string; activo: boolean; tramos: Tramo[] }
interface FormFeriado { fecha: string; nombre: string }

const NUEVO = (): FormPrograma => ({ id: null, nombre: '', activo: true, tramos: [{ desdeMeses: 0, diasHabilesPorAnio: 0 }] });

/** Configuracion de vacaciones: programas con tramos, feriados y aprobadores por unidad. Escritura con vacaciones.configurar. */
@Component({
  selector: 'g360-config-vacaciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion-vacaciones.html',
})
export class ConfiguracionVacacionesComponent implements OnInit {
  private readonly api = inject(VacacionesConfigApi);
  private readonly catalogos = inject(CatalogosApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly secciones: { id: Seccion; texto: string }[] = [
    { id: 'programas', texto: 'Programas' },
    { id: 'feriados', texto: 'Feriados' },
    { id: 'aprobadores', texto: 'Aprobadores por unidad' },
  ];
  protected readonly seccion = signal<Seccion>('programas');
  protected readonly programas = signal<Programa[]>([]);
  protected readonly feriados = signal<Feriado[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly personas = signal<Persona[]>([]);
  protected readonly aprobadores = signal<Aprobador[]>([]);
  /** Unidades y personas cargaron: sin ellas no se guarda (no pisar datos con listas incompletas). */
  protected readonly depsListas = signal(false);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<FormPrograma | null>(null);
  protected readonly anio = signal(new Date().getFullYear());
  protected readonly formFeriado = signal<FormFeriado>({ fecha: '', nombre: '' });
  protected readonly unidadSel = signal('');
  protected readonly personaSel = signal('');
  private peticion = 0;

  protected puedeEditar(): boolean { return this.auth.tienePermiso('vacaciones.configurar'); }
  protected readonly puedeGuardar = computed(() => this.depsListas() && !this.enviando());

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Configuraci\u00f3n de vacaciones']);
    void this.cargarDeps();
    void this.cargar();
  }

  private async cargarDeps(): Promise<void> {
    try {
      const [u, p] = await Promise.all([this.catalogos.unidades(), this.personasApi.listar({ tamano: 200 })]);
      this.unidades.set(u);
      this.personas.set(p.items);
      this.depsListas.set(true);
    } catch (e) {
      this.depsListas.set(false);
      this.error.set(mensajeAccion(e, 'cargar unidades y personas'));
    }
  }

  protected elegir(s: Seccion): void {
    this.seccion.set(s);
    this.form.set(null);
    this.error.set('');
    this.exito.set('');
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      if (this.seccion() === 'programas') {
        const r = await this.api.programas();
        if (id === this.peticion) this.programas.set(r);
      } else if (this.seccion() === 'feriados') {
        const r = await this.api.feriados(this.anio());
        if (id === this.peticion) this.feriados.set(r);
      } else if (this.unidadSel()) {
        const r = await this.api.aprobadores(Number(this.unidadSel()));
        if (id === this.peticion) this.aprobadores.set(r);
      }
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver la configuraci\u00f3n'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  // ---- Programas
  protected nuevo(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set(NUEVO());
  }

  protected editar(p: Programa): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ id: p.id, nombre: p.nombre, activo: p.activo, tramos: p.tramos.map((t) => ({ ...t })) });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormPrograma>(campo: K, valor: FormPrograma[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected agregarTramo(): void {
    this.form.update((f) => (f ? { ...f, tramos: [...f.tramos, { desdeMeses: 0, diasHabilesPorAnio: 0 }] } : f));
  }

  protected quitarTramo(i: number): void {
    this.form.update((f) => (f ? { ...f, tramos: f.tramos.filter((_, j) => j !== i) } : f));
  }

  protected cambiarTramo(i: number, campo: keyof Tramo, valor: unknown): void {
    const n = Number(valor);
    const v = Number.isFinite(n) ? n : 0;
    this.form.update((f) => (f ? { ...f, tramos: f.tramos.map((t, j) => (j === i ? { ...t, [campo]: v } : t)) } : f));
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || !this.puedeGuardar()) return;
    const nombre = f.nombre.trim();
    if (!nombre) { this.error.set('El nombre es obligatorio.'); return; }
    if (f.tramos.length === 0) { this.error.set('Debe indicar al menos un tramo.'); return; }
    if (new Set(f.tramos.map((t) => t.desdeMeses)).size !== f.tramos.length) {
      this.error.set('No puede repetir los meses de antig\u00fcedad entre tramos.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const a = { nombre, activo: f.activo, tramos: f.tramos };
      await (f.id === null ? this.api.crearPrograma(a) : this.api.actualizarPrograma(f.id, a));
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar programa'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivarPrograma(p: Programa): Promise<void> {
    if (!this.puedeEditar() || !confirm(`\u00bfDesactivar \u00ab${p.nombre}\u00bb?`)) return;
    await this.ejecutar(() => this.api.desactivarPrograma(p.id), 'desactivar programa');
  }

  // ---- Feriados
  protected cambiarAnio(v: unknown): void {
    const n = Number(v);
    if (Number.isInteger(n) && n > 1900 && n < 3000) {
      this.anio.set(n);
      void this.cargar();
    }
  }

  protected cambiarFeriado<K extends keyof FormFeriado>(campo: K, valor: string): void {
    this.formFeriado.update((f) => ({ ...f, [campo]: valor }));
  }

  protected async agregarFeriado(): Promise<void> {
    const f = this.formFeriado();
    if (!this.puedeEditar() || !this.puedeGuardar()) return;
    if (!f.fecha || !f.nombre.trim()) { this.error.set('La fecha y el nombre son obligatorios.'); return; }
    await this.ejecutar(async () => {
      await this.api.crearFeriado({ fecha: f.fecha, nombre: f.nombre.trim(), activo: true });
      this.formFeriado.set({ fecha: '', nombre: '' });
    }, 'guardar feriado');
  }

  protected async desactivarFeriado(x: Feriado): Promise<void> {
    if (!this.puedeEditar() || !confirm(`\u00bfDar de baja \u00ab${x.nombre}\u00bb?`)) return;
    await this.ejecutar(() => this.api.desactivarFeriado(x.id), 'desactivar feriado');
  }

  // ---- Aprobadores
  protected cambiarUnidad(v: string): void {
    this.unidadSel.set(v);
    this.aprobadores.set([]);
    if (v) void this.cargar();
  }

  protected async agregarAprobador(): Promise<void> {
    if (!this.puedeEditar() || !this.puedeGuardar() || !this.unidadSel() || !this.personaSel()) return;
    await this.ejecutar(async () => {
      await this.api.agregarAprobador(Number(this.unidadSel()), Number(this.personaSel()));
      this.personaSel.set('');
    }, 'agregar aprobador');
  }

  protected async quitarAprobador(a: Aprobador): Promise<void> {
    if (!this.puedeEditar() || !confirm(`\u00bfQuitar a \u00ab${a.personaNombre}\u00bb como aprobador?`)) return;
    await this.ejecutar(() => this.api.eliminarAprobador(a.id), 'quitar aprobador');
  }

  protected nombrePersona(p: Persona): string {
    return [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ');
  }

  private async ejecutar(fn: () => Promise<unknown>, accion: string): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await fn();
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, accion));
    } finally {
      this.enviando.set(false);
    }
  }
}
