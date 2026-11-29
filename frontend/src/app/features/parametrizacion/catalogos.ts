import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi, AltaUnidad, ClasePuesto, TipoDocumental, Unidad } from '@core/api/catalogos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

type Seccion = 'unidades' | 'clases' | 'tipos';
type Simple = ClasePuesto | TipoDocumental;

interface FilaUnidad { u: Unidad; nivel: number }
interface Formulario { id: number | null; codigo: string; nombre: string; padreId: string; activo: boolean }

const VACIO: Formulario = { id: null, codigo: '', nombre: '', padreId: '', activo: true };

/** Catalogos de la institucion. Lectura para todos; escritura solo con el permiso catalogos.editar. */
@Component({
  selector: 'g360-catalogos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './catalogos.html',
})
export class CatalogosComponent implements OnInit {
  private readonly api = inject(CatalogosApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly secciones: { id: Seccion; texto: string; nueva: string }[] = [
    { id: 'unidades', texto: 'Unidades', nueva: 'Nueva unidad' },
    { id: 'clases', texto: 'Clases de puesto', nueva: 'Nueva clase' },
    { id: 'tipos', texto: 'Tipos documentales', nueva: 'Nuevo tipo' },
  ];

  protected readonly seccion = signal<Seccion>('unidades');
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly simples = signal<Simple[]>([]);
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly form = signal<Formulario | null>(null);
  private peticion = 0;

  /** Ocultar/mostrar controles de escritura; la API vuelve a validar el permiso. */
  protected puedeEditar(): boolean { return this.auth.tienePermiso('catalogos.editar'); }

  protected readonly textoNueva = computed(() => this.secciones.find((s) => s.id === this.seccion())!.nueva);

  /** Arbol de unidades aplanado en orden de profundidad, con el nivel para la sangria. */
  protected readonly filasUnidades = computed<FilaUnidad[]>(() => {
    const todas = this.unidades();
    const ids = new Set(todas.map((u) => u.id));
    const hijos = new Map<number | null, Unidad[]>();
    for (const u of todas) {
      const clave = u.padreId !== null && ids.has(u.padreId) ? u.padreId : null; // huerfanas cuelgan de la raiz
      hijos.set(clave, [...(hijos.get(clave) ?? []), u]);
    }
    const filas: FilaUnidad[] = [];
    const visitadas = new Set<number>();
    const recorrer = (padre: number | null, nivel: number): void => {
      for (const u of (hijos.get(padre) ?? []).sort((a, b) => a.codigo.localeCompare(b.codigo))) {
        if (visitadas.has(u.id)) continue;
        visitadas.add(u.id);
        filas.push({ u, nivel });
        recorrer(u.id, nivel + 1);
      }
    };
    recorrer(null, 0);
    return filas;
  });

  /** Posibles padres: toda unidad menos la que se edita (la API rechaza ciclos). */
  protected readonly padresPosibles = computed(() => {
    const f = this.form();
    return this.filasUnidades().filter((x) => x.u.id !== f?.id);
  });

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Cat\u00e1logos']);
    void this.cargar();
  }

  protected elegir(s: Seccion): void {
    this.seccion.set(s);
    this.simples.set([]);
    this.form.set(null);
    this.error.set('');
    this.exito.set('');
    void this.cargar();
  }

  protected nombreUnidad(id: number | null): string {
    return id === null ? '\u2014' : (this.unidades().find((u) => u.id === id)?.nombre ?? '\u2014');
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      switch (this.seccion()) {
        case 'unidades': { const r = await this.api.unidades(); if (id === this.peticion) this.unidades.set(r); break; }
        case 'clases': { const r = await this.api.clasesPuesto(); if (id === this.peticion) this.simples.set(r); break; }
        case 'tipos': { const r = await this.api.tiposDocumentales(); if (id === this.peticion) this.simples.set(r); break; }
      }
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver el cat\u00e1logo'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  protected nueva(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({ ...VACIO });
  }

  protected editar(x: Unidad | Simple): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.form.set({
      id: x.id, codigo: x.codigo, nombre: x.nombre, activo: x.activo,
      padreId: 'padreId' in x && x.padreId !== null ? String(x.padreId) : '',
    });
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar<K extends keyof Formulario>(campo: K, valor: Formulario[K]): void {
    this.form.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar()) return;
    const codigo = f.codigo.trim();
    const nombre = f.nombre.trim();
    if (!codigo || !nombre) {
      this.error.set('El c\u00f3digo y el nombre son obligatorios.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const base = { codigo, nombre, activo: f.activo };
      switch (this.seccion()) {
        case 'unidades': {
          const a: AltaUnidad = { ...base, padreId: f.padreId ? Number(f.padreId) : null };
          await (f.id === null ? this.api.crearUnidad(a) : this.api.actualizarUnidad(f.id, a));
          break;
        }
        case 'clases':
          await (f.id === null ? this.api.crearClasePuesto(base) : this.api.actualizarClasePuesto(f.id, base));
          break;
        case 'tipos':
          await (f.id === null ? this.api.crearTipoDocumental(base) : this.api.actualizarTipoDocumental(f.id, base));
          break;
      }
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'modificar el cat\u00e1logo'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivar(x: { id: number; nombre: string }): Promise<void> {
    if (!this.puedeEditar()) return;
    if (!confirm(`\u00bfDesactivar \u00ab${x.nombre}\u00bb?`)) return;
    this.error.set('');
    this.exito.set('');
    try {
      switch (this.seccion()) {
        case 'unidades': await this.api.desactivarUnidad(x.id); break;
        case 'clases': await this.api.desactivarClasePuesto(x.id); break;
        case 'tipos': await this.api.desactivarTipoDocumental(x.id); break;
      }
      this.exito.set(`Se desactiv\u00f3 \u00ab${x.nombre}\u00bb.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'modificar el cat\u00e1logo'));
    }
  }
}
