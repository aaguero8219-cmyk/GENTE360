import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { AltaCadenaHE, CadenaHE, HorasExtraApi, ParametrosHE } from '@core/api/horas-extra.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

interface FormParametros { divisor: string; factorOrdinaria: string; factorFeriado: string; tope: string; cadenaId: string }
interface FormCadena { id: number | null; nombre: string; codigo: string; activo: boolean }

/** Configuración de horas extra: parámetros de cálculo y cadena de aprobación ordenada. Exige horas-extra.configurar. */
@Component({
  selector: 'g360-config-horas-extra',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './config.html',
})
export class ConfigHorasExtraComponent implements OnInit {
  private readonly api = inject(HorasExtraApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly cadenas = signal<CadenaHE[]>([]);
  protected readonly personas = signal<Persona[]>([]);
  protected readonly parametros = signal<FormParametros>({ divisor: '', factorOrdinaria: '', factorFeriado: '', tope: '', cadenaId: '' });
  protected readonly form = signal<FormCadena | null>(null);
  protected readonly editando = signal<CadenaHE | null>(null);
  /** Cadena en edicion: un arreglo de personaIds por nivel (indice + 1 = orden). */
  protected readonly niveles = signal<number[][]>([]);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  protected puedeEditar(): boolean { return this.auth.tienePermiso('horas-extra.configurar'); }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Horas extra', 'Configuraci\u00f3n']);
    void this.cargarTodo();
  }

  private async cargarTodo(): Promise<void> {
    try {
      const [p, c, ps] = await Promise.all([this.api.parametros(), this.api.cadenas(), this.personasApi.listar({ tamano: 200 })]);
      this.aForm(p);
      this.cadenas.set(c);
      this.personas.set(ps.items);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar la configuraci\u00f3n de horas extra'));
    }
  }

  private aForm(p: ParametrosHE): void {
    this.parametros.set({
      divisor: String(p.divisorHoras), factorOrdinaria: String(p.factorOrdinaria), factorFeriado: String(p.factorFeriadoDescanso),
      tope: String(p.topeHorasDia), cadenaId: p.tipoAprobacionId == null ? '' : String(p.tipoAprobacionId),
    });
  }

  protected nombrePersona(id: number): string {
    const p = this.personas().find(x => x.id === id);
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : `Persona ${id}`;
  }

  // ---- Parámetros ----
  protected cambiarParam<K extends keyof FormParametros>(campo: K, valor: FormParametros[K]): void {
    this.parametros.update(f => ({ ...f, [campo]: valor }));
  }

  protected async guardarParametros(): Promise<void> {
    if (!this.puedeEditar() || this.enviando()) return;
    const f = this.parametros();
    const divisor = Number(f.divisor), fo = Number(f.factorOrdinaria), ff = Number(f.factorFeriado), tope = Number(f.tope);
    if (!Number.isInteger(divisor) || divisor < 1 || divisor > 1000) { this.error.set('El divisor debe ser un entero entre 1 y 1000.'); return; }
    if (!(fo > 0 && fo <= 10) || !(ff > 0 && ff <= 10)) { this.error.set('Los factores deben ser mayores que 0 y no superar 10.'); return; }
    if (!Number.isInteger(tope) || tope < 1 || tope > 24) { this.error.set('El tope de horas por d\u00eda debe ser un entero entre 1 y 24.'); return; }
    this.limpiar();
    this.enviando.set(true);
    try {
      const r = await this.api.guardarParametros({
        divisorHoras: divisor, factorOrdinaria: fo, factorFeriadoDescanso: ff, topeHorasDia: tope,
        tipoAprobacionId: f.cadenaId ? Number(f.cadenaId) : null,
      });
      this.aForm(r);
      this.exito.set('Par\u00e1metros guardados.');
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar los par\u00e1metros de horas extra'));
    } finally {
      this.enviando.set(false);
    }
  }

  // ---- Cadenas ----
  protected nueva(): void {
    if (!this.puedeEditar()) return;
    this.limpiar();
    this.editando.set(null);
    this.form.set({ id: null, nombre: '', codigo: '', activo: true });
  }

  protected editar(c: CadenaHE): void {
    if (!this.puedeEditar()) return;
    this.limpiar();
    this.form.set({ id: c.id, nombre: c.nombre, codigo: c.codigo, activo: c.activo });
  }

  protected cancelarForm(): void { this.form.set(null); }

  protected cambiar<K extends keyof FormCadena>(campo: K, valor: FormCadena[K]): void {
    this.form.update(f => (f ? { ...f, [campo]: valor } : f));
  }

  protected async guardarCadena(): Promise<void> {
    const f = this.form();
    if (!f || !this.puedeEditar() || this.enviando()) return;
    const a: AltaCadenaHE = { nombre: f.nombre.trim(), codigo: f.codigo.trim(), activo: f.activo };
    if (!a.nombre || !a.codigo) { this.error.set('El nombre y el c\u00f3digo son obligatorios.'); return; }
    this.limpiar();
    this.enviando.set(true);
    try {
      await (f.id === null ? this.api.crearCadena(a) : this.api.actualizarCadena(f.id, a));
      this.form.set(null);
      this.exito.set('Cadena guardada.');
      this.cadenas.set(await this.api.cadenas());
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar la cadena de aprobaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  // ---- Editor de pasos ----
  protected seleccionar(c: CadenaHE): void {
    this.limpiar();
    this.form.set(null);
    this.editando.set(c);
    const porOrden = new Map<number, number[]>();
    for (const p of [...c.pasos].sort((a, b) => a.orden - b.orden)) {
      porOrden.set(p.orden, [...(porOrden.get(p.orden) ?? []), p.aprobadorPersonaId]);
    }
    this.niveles.set([...porOrden.keys()].sort((a, b) => a - b).map(k => porOrden.get(k)!));
  }

  protected cerrarEditor(): void { this.editando.set(null); }

  protected agregarNivel(personaId: number): void {
    if (!this.puedeEditar() || !personaId) return;
    this.niveles.update(n => [...n, [personaId]]);
  }

  protected agregarAlNivel(idx: number, personaId: number): void {
    if (!this.puedeEditar() || !personaId) return;
    this.niveles.update(n => n.map((nivel, i) => (i === idx && !nivel.includes(personaId) ? [...nivel, personaId] : nivel)));
  }

  protected quitar(idx: number, personaId: number): void {
    if (!this.puedeEditar()) return;
    this.niveles.update(n => n.map((nivel, i) => (i === idx ? nivel.filter(p => p !== personaId) : nivel)).filter(nivel => nivel.length > 0));
  }

  protected subir(idx: number): void { this.mover(idx, -1); }
  protected bajar(idx: number): void { this.mover(idx, 1); }

  private mover(idx: number, d: number): void {
    if (!this.puedeEditar()) return;
    const j = idx + d;
    this.niveles.update(n => {
      if (j < 0 || j >= n.length) return n;
      const c = [...n];
      [c[idx], c[j]] = [c[j], c[idx]];
      return c;
    });
  }

  /** Reenumera los niveles 1..n (contiguos) y reemplaza los pasos de la cadena. */
  protected async guardarPasos(): Promise<void> {
    const c = this.editando();
    if (!c || !this.puedeEditar() || this.enviando()) return;
    const pasos = this.niveles().flatMap((nivel, i) => nivel.map(p => ({ orden: i + 1, aprobadorPersonaId: p })));
    this.limpiar();
    this.enviando.set(true);
    try {
      await this.api.guardarPasos(c.id, pasos);
      this.exito.set('Cadena de aprobaci\u00f3n guardada.');
      this.editando.set(null);
      this.cadenas.set(await this.api.cadenas());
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
