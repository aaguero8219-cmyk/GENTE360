import { ChangeDetectionStrategy, Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ClasificacionApi, ResultadoImportacion } from '@core/api/clasificacion.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

type Seccion = 'clases' | 'especialidades' | 'categorias';
type Valor = string | boolean;
type Valores = Record<string, Valor>;
interface Opcion { v: string; t: string }
interface Campo { k: string; t: string; tipo: 'text' | 'number' | 'date' | 'check' | 'select'; req?: boolean; ops?: Opcion[]; fk?: 'clases' | 'categorias' }
interface Fila { id: number; activo: boolean; [k: string]: unknown }

const REGIMENES: Opcion[] = [
  { v: 'ServicioCivil', t: 'Servicio Civil' }, { v: 'Institucional', t: 'Institucional' }, { v: 'Otro', t: 'Otro' },
];
const TIPOS: Opcion[] = [{ v: 'BaseMasPluses', t: 'Base m\u00e1s pluses' }, { v: 'Global', t: 'Global' }];

const CAMPOS: Record<Seccion, Campo[]> = {
  clases: [
    { k: 'codigo', t: 'C\u00f3digo', tipo: 'text', req: true }, { k: 'nombre', t: 'Nombre', tipo: 'text', req: true },
    { k: 'estrato', t: 'Estrato', tipo: 'text', req: true }, { k: 'nivelNumerico', t: 'Nivel num\u00e9rico', tipo: 'number' },
    { k: 'subnivel', t: 'Subnivel', tipo: 'text' }, { k: 'regimen', t: 'R\u00e9gimen', tipo: 'select', ops: REGIMENES },
    { k: 'esClaseAncha', t: 'Clase ancha', tipo: 'check' }, { k: 'claseAnchaPadreId', t: 'Clase ancha padre', tipo: 'select', fk: 'clases' },
    { k: 'categoriaSalarialId', t: 'Categor\u00eda salarial', tipo: 'select', fk: 'categorias' },
    { k: 'fuenteNormativa', t: 'Fuente normativa', tipo: 'text' },
    { k: 'vigenteDesde', t: 'Vigente desde', tipo: 'date', req: true }, { k: 'vigenteHasta', t: 'Vigente hasta', tipo: 'date' },
    { k: 'activo', t: 'Activo', tipo: 'check' },
  ],
  especialidades: [
    { k: 'codigo', t: 'C\u00f3digo', tipo: 'text', req: true }, { k: 'nombre', t: 'Nombre', tipo: 'text', req: true },
    { k: 'claseDePuestoId', t: 'Clase de puesto', tipo: 'select', fk: 'clases', req: true },
    { k: 'requisitosAcademicos', t: 'Requisitos acad\u00e9micos', tipo: 'text' },
    { k: 'colegioProfesionalRequerido', t: 'Colegio profesional requerido', tipo: 'check' },
    { k: 'vigenteDesde', t: 'Vigente desde', tipo: 'date', req: true }, { k: 'vigenteHasta', t: 'Vigente hasta', tipo: 'date' },
    { k: 'activo', t: 'Activo', tipo: 'check' },
  ],
  categorias: [
    { k: 'codigoCategoria', t: 'C\u00f3digo de categor\u00eda', tipo: 'text', req: true }, { k: 'nivelSalarial', t: 'Nivel salarial', tipo: 'text' },
    { k: 'tipo', t: 'Tipo', tipo: 'select', ops: TIPOS }, { k: 'salarioBase', t: 'Salario base', tipo: 'number' },
    { k: 'montoGlobal', t: 'Monto global', tipo: 'number' }, { k: 'profesional', t: 'Profesional', tipo: 'check' }, { k: 'resolucionEscala', t: 'Resoluci\u00f3n de escala', tipo: 'text' },
    { k: 'vigenteDesde', t: 'Vigente desde', tipo: 'date', req: true }, { k: 'vigenteHasta', t: 'Vigente hasta', tipo: 'date' },
    { k: 'activo', t: 'Activo', tipo: 'check' },
  ],
};

const DEFECTOS: Record<Seccion, Valores> = {
  clases: { regimen: 'ServicioCivil', esClaseAncha: false, activo: true },
  especialidades: { colegioProfesionalRequerido: false, activo: true },
  categorias: { tipo: 'BaseMasPluses', profesional: false, activo: true },
};

const COLUMNAS: Record<Seccion, { k: string; t: string }[]> = {
  clases: [{ k: 'codigo', t: 'C\u00f3digo' }, { k: 'nombre', t: 'Nombre' }, { k: 'estrato', t: 'Estrato' }, { k: 'regimen', t: 'R\u00e9gimen' }],
  especialidades: [{ k: 'codigo', t: 'C\u00f3digo' }, { k: 'nombre', t: 'Nombre' }, { k: 'claseDePuestoId', t: 'Clase' }],
  categorias: [{ k: 'codigoCategoria', t: 'C\u00f3digo' }, { k: 'nivelSalarial', t: 'Nivel' }, { k: 'tipo', t: 'Tipo' }, { k: 'salarioBase', t: 'Salario base' }, { k: 'profesional', t: 'Profesional' }],
};

/** Clasificacion de puestos: clases, especialidades y categorias salariales + importador CSV. Escritura con catalogos.editar. */
@Component({
  selector: 'g360-clasificacion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './clasificacion.html',
  styles: [`.ver-err{margin:6px 0 0;padding-left:18px}.imp{display:flex;gap:10px;align-items:center;flex-wrap:wrap}`],
})
export class ClasificacionComponent implements OnInit {
  private readonly api = inject(ClasificacionApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly secciones: { id: Seccion; texto: string; nueva: string }[] = [
    { id: 'clases', texto: 'Clases de puesto', nueva: 'Nueva clase' },
    { id: 'especialidades', texto: 'Especialidades', nueva: 'Nueva especialidad' },
    { id: 'categorias', texto: 'Categor\u00edas salariales', nueva: 'Nueva categor\u00eda' },
  ];

  protected readonly seccion = signal<Seccion>('clases');
  private readonly datos = signal<Record<Seccion, Fila[]>>({ clases: [], especialidades: [], categorias: [] });
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly editandoId = signal<number | null>(null);
  protected readonly form = signal<Valores | null>(null);
  /** La API respondio 409 monto_por_escala: la institucion tiene escala aprobada y los montos solo los cambia la escala. */
  protected readonly montosPorEscala = signal(false);
  private filaEditada: Fila | null = null;
  protected readonly archivo = signal<File | null>(null);
  protected readonly importando = signal(false);
  private readonly entrada = viewChild<ElementRef<HTMLInputElement>>('csv');
  protected readonly resultado = signal<ResultadoImportacion | null>(null);

  protected puedeEditar(): boolean { return this.auth.tienePermiso('catalogos.editar'); }

  protected readonly filas = computed(() => this.datos()[this.seccion()]);
  protected readonly campos = computed(() => CAMPOS[this.seccion()]);
  protected readonly columnas = computed(() => COLUMNAS[this.seccion()]);
  protected readonly textoNueva = computed(() => this.secciones.find((s) => s.id === this.seccion())!.nueva);

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Clasificaci\u00f3n de puestos']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const [clases, especialidades, categorias] = await Promise.all([this.api.clases(), this.api.especialidades(), this.api.categorias()]);
      this.datos.set({ clases: clases as unknown as Fila[], especialidades: especialidades as unknown as Fila[], categorias: categorias as unknown as Fila[] });
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la clasificaci\u00f3n'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected elegir(s: Seccion): void {
    this.seccion.set(s);
    this.form.set(null);
    this.error.set('');
    this.exito.set('');
  }

  /** Opciones de un campo select (catalogos relacionados o valores fijos). */
  protected opciones(c: Campo): Opcion[] {
    if (c.ops) return c.ops;
    if (c.fk === 'clases') return this.datos().clases.map((x) => ({ v: String(x.id), t: `${x['codigo']} \u00b7 ${x['nombre']}` }));
    if (c.fk === 'categorias') return this.datos().categorias.map((x) => ({ v: String(x.id), t: String(x['codigoCategoria']) }));
    return [];
  }

  /** Texto de una celda (resuelve ids y enums a etiquetas). */
  protected celda(f: Fila, k: string): string {
    const v = f[k];
    if (k === 'profesional') return v ? 'S\u00ed' : 'No';
    if (v === null || v === undefined || v === '') return '\u2014';
    if (k === 'claseDePuestoId') return this.datos().clases.find((c) => c.id === v)?.['codigo'] as string ?? String(v);
    if (k === 'regimen') return REGIMENES.find((o) => o.v === v)?.t ?? String(v);
    if (k === 'tipo') return TIPOS.find((o) => o.v === v)?.t ?? String(v);
    return String(v);
  }

  protected nueva(): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.editandoId.set(null);
    this.filaEditada = null;
    this.form.set({ ...DEFECTOS[this.seccion()], vigenteDesde: new Date().toISOString().slice(0, 10) });
  }

  protected editar(f: Fila): void {
    if (!this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.editandoId.set(f.id);
    this.filaEditada = f;
    const v: Valores = {};
    for (const c of this.campos()) {
      const x = f[c.k];
      v[c.k] = c.tipo === 'check' ? !!x : x === null || x === undefined ? '' : String(x);
    }
    this.form.set(v);
  }

  protected cancelar(): void { this.form.set(null); }

  protected cambiar(k: string, valor: Valor): void {
    this.form.update((f) => (f ? { ...f, [k]: valor } : f));
  }

  protected texto(k: string): string { return String(this.form()?.[k] ?? ''); }

  /** Cuerpo de la API: vacios a null, numeros a number. */
  private cuerpo(v: Valores): Record<string, unknown> {
    const o: Record<string, unknown> = {};
    for (const c of this.campos()) {
      const x = v[c.k];
      if (c.tipo === 'check') o[c.k] = !!x;
      else {
        const s = String(x ?? '').trim();
        o[c.k] = s === '' ? null : c.tipo === 'number' || c.fk ? Number(s) : s;
      }
    }
    return o;
  }

  protected async guardar(): Promise<void> {
    const v = this.form();
    if (!v || !this.puedeEditar()) return;
    if (this.campos().some((c) => c.req && String(v[c.k] ?? '').trim() === '')) {
      this.error.set('Complete los campos obligatorios.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    const id = this.editandoId();
    const b = this.cuerpo(v) as never;
    try {
      switch (this.seccion()) {
        case 'clases': await (id === null ? this.api.crearClase(b) : this.api.editarClase(id, b)); break;
        case 'especialidades': await (id === null ? this.api.crearEspecialidad(b) : this.api.editarEspecialidad(id, b)); break;
        case 'categorias': await (id === null ? this.api.crearCategoria(b) : this.api.editarCategoria(id, b)); break;
      }
      this.form.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409 && e.error?.codigo === 'monto_por_escala') this.bloquearMontos();
      else this.error.set(mensajeAccion(e, 'modificar la clasificaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  /** Los montos pasan a solo lectura y vuelven a su valor guardado, para poder guardar el resto de los cambios. */
  private bloquearMontos(): void {
    this.montosPorEscala.set(true);
    const f = this.filaEditada;
    for (const k of ['salarioBase', 'montoGlobal']) this.cambiar(k, f?.[k] === null || f?.[k] === undefined ? '' : String(f[k]));
  }

  protected soloLectura(k: string): boolean { return this.montosPorEscala() && (k === 'salarioBase' || k === 'montoGlobal'); }

  protected async baja(f: Fila): Promise<void> {
    if (!this.puedeEditar()) return;
    if (!confirm('\u00bfDar de baja este registro?')) return;
    this.error.set('');
    this.exito.set('');
    try {
      switch (this.seccion()) {
        case 'clases': await this.api.bajaClase(f.id); break;
        case 'especialidades': await this.api.bajaEspecialidad(f.id); break;
        case 'categorias': await this.api.bajaCategoria(f.id); break;
      }
      this.exito.set('Registro dado de baja.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'modificar la clasificaci\u00f3n'));
    }
  }

  protected elegirArchivo(ev: Event): void {
    this.archivo.set((ev.target as HTMLInputElement).files?.[0] ?? null);
    this.resultado.set(null);
  }

  protected async importar(): Promise<void> {
    const a = this.archivo();
    if (!a || !this.puedeEditar()) return;
    this.error.set('');
    this.exito.set('');
    this.importando.set(true);
    try {
      const datos = new FormData();
      datos.append('archivo', a);
      this.resultado.set(await this.api.importar(datos));
      this.archivo.set(null);
      const inp = this.entrada();
      if (inp) inp.nativeElement.value = '';
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'importar la relaci\u00f3n de puestos'));
    } finally {
      this.importando.set(false);
    }
  }
}
