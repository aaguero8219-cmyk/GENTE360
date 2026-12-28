import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ColumnaEstructura, Plus, PlanillasApi, TipoDatoColumna, TipoPlus } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { mensajePlanillas } from './cifras';

const CODIGO = /^[A-Z][A-Z0-9_]{1,59}$/;

/** Columna en edicion: el tipo de dato vacio significa "sin elegir". */
interface ColumnaEdit { nombre: string; tipoDato: string }

/**
 * Pluses salariales (RQ 08-17 / 08-18): alta y edicion con el Tipo junto a la Descripcion, y editor en memoria de la
 * Tabla de Estructura de Plus (columnas con nombre y tipo de dato) que se guarda completa con una sola llamada.
 */
@Component({
  selector: 'g360-planillas-pluses',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './pluses.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class PlusesComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly tipos: { v: TipoPlus; t: string }[] = [
    { v: 'Anios', t: 'A\u00f1os' }, { v: 'Cantidad', t: 'Cantidad' }, { v: 'Puntos', t: 'Puntos' },
  ];
  protected readonly tiposDato: { v: TipoDatoColumna; t: string }[] = [
    { v: 'Numerico', t: 'Campo num\u00e9rico' }, { v: 'Monetario', t: 'Campo monetario' }, { v: 'Texto', t: 'Campo de texto' },
    { v: 'MontoOPorcentaje', t: 'Monto o porcentaje' }, { v: 'CantidadDeMontoOPorcentaje', t: 'Cantidad de monto o porcentaje' },
  ];

  protected readonly items = signal<Plus[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  // Formulario de alta (editando = null) o edicion (editando = id).
  protected readonly formAbierto = signal(false);
  protected readonly editando = signal<number | null>(null);
  protected readonly codigo = signal('');
  protected readonly descripcion = signal('');
  protected readonly tipo = signal('');
  protected readonly activo = signal(true);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  // Editor de la estructura del plus elegido.
  protected readonly estructuraId = signal<number | null>(null);
  protected readonly columnas = signal<ColumnaEdit[]>([]);
  protected readonly pendientes = signal<string[]>([]);
  protected readonly errorEstructura = signal('');
  protected readonly guardando = signal(false);
  protected readonly plusEstructura = computed(() => this.items().find((p) => p.id === this.estructuraId()) ?? null);

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Pluses salariales']);
    void this.cargar();
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }
  protected err(k: string): string { return this.errores()[k] ?? ''; }
  protected textoTipo(t: string): string { return this.tipos.find((x) => x.v === t)?.t ?? t; }

  private async cargar(): Promise<void> {
    this.error.set('');
    try {
      this.items.set(await this.api.pluses());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver los pluses salariales'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected nuevo(): void {
    this.abrirForm(null);
  }

  protected editar(p: Plus): void {
    this.abrirForm(p.id);
    this.descripcion.set(p.descripcion);
    this.tipo.set(p.tipo);
    this.activo.set(p.activo);
    // El codigo no se edita, pero el titulo del formulario lo muestra.
    this.codigo.set(p.codigo);
  }

  private abrirForm(id: number | null): void {
    this.formAbierto.set(true);
    this.editando.set(id);
    this.codigo.set('');
    this.descripcion.set('');
    this.tipo.set('');
    this.activo.set(true);
    this.errores.set({});
    this.errorForm.set('');
    this.exito.set('');
  }

  protected cancelar(): void { this.formAbierto.set(false); }

  protected async guardar(): Promise<void> {
    if (!this.formAbierto() || !this.puedeConfigurar()) return;
    this.errorForm.set('');
    this.exito.set('');
    const id = this.editando();
    const e: Record<string, string> = {};
    if (id === null && !CODIGO.test(this.codigo().trim())) {
      e['codigo'] = 'Use may\u00fasculas, d\u00edgitos y gui\u00f3n bajo (2 a 60), iniciando con letra.';
    }
    if (!this.descripcion().trim()) e['descripcion'] = 'Indique la descripci\u00f3n.';
    if (!this.tipo()) e['tipo'] = 'Seleccione el tipo del plus.';
    this.errores.set(e);
    if (Object.keys(e).length > 0) {
      this.errorForm.set('Revise los campos marcados.');
      return;
    }
    this.enviando.set(true);
    try {
      const tipo = this.tipo() as TipoPlus;
      if (id === null) {
        await this.api.crearPlus({ codigo: this.codigo().trim(), descripcion: this.descripcion().trim(), tipo });
        this.exito.set('Plus creado.');
      } else {
        await this.api.editarPlus(id, { descripcion: this.descripcion().trim(), tipo, activo: this.activo() });
        this.exito.set('Plus actualizado.');
      }
      this.formAbierto.set(false);
      await this.cargar();
    } catch (err) {
      // Se conserva lo escrito: solo se informa el motivo (409 = codigo duplicado, 400 = validacion).
      this.errorForm.set(mensajePlanillas(err, 'guardar pluses salariales'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirEstructura(p: Plus): void {
    this.estructuraId.set(p.id);
    this.columnas.set(p.columnas.map((c) => ({ nombre: c.nombre, tipoDato: c.tipoDato })));
    this.pendientes.set([]);
    this.errorEstructura.set('');
    this.exito.set('');
  }

  protected cerrarEstructura(): void { this.estructuraId.set(null); }

  protected agregarColumna(): void {
    this.columnas.update((c) => [...c, { nombre: '', tipoDato: '' }]);
    this.pendientes.set([]);
  }

  protected quitarColumna(i: number): void {
    this.columnas.update((c) => c.filter((_, j) => j !== i));
    this.pendientes.set([]);
  }

  protected mover(i: number, delta: number): void {
    const j = i + delta;
    this.columnas.update((c) => {
      if (j < 0 || j >= c.length) return c;
      const r = [...c];
      [r[i], r[j]] = [r[j], r[i]];
      return r;
    });
    this.pendientes.set([]);
  }

  protected cambiarColumna(i: number, campo: keyof ColumnaEdit, valor: string): void {
    this.columnas.update((c) => c.map((x, j) => (j === i ? { ...x, [campo]: valor } : x)));
    this.pendientes.set([]);
  }

  /** Enumera TODO lo pendiente (no solo el primer faltante). */
  private revisar(): string[] {
    const r: string[] = [];
    this.columnas().forEach((c, i) => {
      const falta: string[] = [];
      if (!c.nombre.trim()) falta.push('el nombre');
      if (!c.tipoDato) falta.push('el tipo de dato');
      if (falta.length) r.push(`Columna ${i + 1}: falta ${falta.join(' y ')}.`);
    });
    return r;
  }

  protected async guardarEstructura(): Promise<void> {
    const id = this.estructuraId();
    if (id === null || !this.puedeConfigurar()) return;
    this.errorEstructura.set('');
    this.exito.set('');
    const faltan = this.revisar();
    this.pendientes.set(faltan);
    if (faltan.length > 0) return;
    this.guardando.set(true);
    try {
      const cuerpo: ColumnaEstructura[] = this.columnas().map((c) => ({ nombre: c.nombre.trim(), tipoDato: c.tipoDato as TipoDatoColumna }));
      await this.api.guardarEstructura(id, cuerpo);
      this.exito.set('Estructura del plus guardada.');
      this.estructuraId.set(null);
      await this.cargar();
    } catch (err) {
      this.errorEstructura.set(mensajePlanillas(err, 'guardar la estructura del plus'));
    } finally {
      this.guardando.set(false);
    }
  }
}
