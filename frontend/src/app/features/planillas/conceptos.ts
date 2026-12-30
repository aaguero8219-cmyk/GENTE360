import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ClaseRebajo, Concepto, NaturalezaConcepto, OrigenConcepto, PlanillasApi, PropuestaVersion, TipoCalculo, VersionConcepto,
} from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, esPropia, mensajePlanillas, textoEstado } from './cifras';

type Efecto = 'cotiza' | 'gravaRenta' | 'sumaAguinaldo' | 'sumaSalarioEscolar' | 'permiteSalarioGlobal';

const CODIGO = /^[A-Z][A-Z0-9_]{1,59}$/;
const ENTERO = /^\d{1,6}$/;

/** Formulario abierto: un concepto nuevo, o una version nueva del concepto indicado. */
type Modo = { tipo: 'concepto' } | { tipo: 'version'; concepto: Concepto };

/**
 * Conceptos de planilla versionados: lista, versiones, comparacion de la propuesta con la vigente, propuesta de concepto
 * o de version (planilla.configurar) y resolucion (planilla.revisar, nunca la propia). Los efectos no tienen valor por
 * defecto: hay que elegir Si o No en cada uno (la API responde 400 si falta alguno).
 */
@Component({
  selector: 'g360-planillas-conceptos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './conceptos.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}.ef{border:1px solid var(--color-borde);border-radius:12px;padding:8px 12px;margin:0}.ef legend{font-weight:600;font-size:12.5px;padding:0 4px}.ef label{display:inline-flex;gap:6px;margin-right:16px;font-weight:400}`],
})
export class ConceptosComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);

  protected readonly efectos: { k: Efecto; t: string }[] = [
    { k: 'cotiza', t: 'Cotiza a la CCSS' }, { k: 'gravaRenta', t: 'Grava renta' }, { k: 'sumaAguinaldo', t: 'Suma al aguinaldo' },
    { k: 'sumaSalarioEscolar', t: 'Suma al salario escolar' }, { k: 'permiteSalarioGlobal', t: 'Permite salario global' },
  ];
  protected readonly naturalezas: { v: NaturalezaConcepto; t: string }[] = [
    { v: 'Pago', t: 'Pago' }, { v: 'Rebajo', t: 'Rebajo' }, { v: 'CargaPatronal', t: 'Carga patronal' },
  ];
  protected readonly origenes: { v: OrigenConcepto; t: string }[] = [
    { v: 'General', t: 'General' }, { v: 'SalarioBase', t: 'Salario base (esquema compuesto)' },
    { v: 'SalarioGlobal', t: 'Salario global' }, { v: 'CarreraProfesional', t: 'Puntos de carrera profesional' },
  ];
  protected readonly tiposCalculo: { v: TipoCalculo; t: string }[] = [
    { v: 'MontoMensual', t: 'Monto mensual' }, { v: 'Porcentaje', t: 'Porcentaje' }, { v: 'CantidadPorValor', t: 'Cantidad por valor' },
  ];

  protected readonly items = signal<Concepto[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly abiertoId = signal<number | null>(null);
  protected readonly resolviendo = signal<number | null>(null);

  protected readonly abierto = computed(() => this.items().find((c) => c.id === this.abiertoId()) ?? null);

  // Formulario
  protected readonly modo = signal<Modo | null>(null);
  protected readonly codigo = signal('');
  protected readonly nombre = signal('');
  protected readonly naturaleza = signal('');
  protected readonly clases: { v: ClaseRebajo; t: string }[] = [
    { v: 'PensionAlimentaria', t: 'Pensi\u00f3n alimentaria' }, { v: 'Embargo', t: 'Embargo' }, { v: 'Voluntario', t: 'Voluntario' },
  ];
  protected readonly claseRebajo = signal('');
  protected readonly origen = signal<OrigenConcepto>('General');
  /** Los origenes reservados son unicos: si ya existe el concepto, no se ofrece crear otro. */
  protected readonly origenesLibres = computed(() => this.origenes.filter((o) => o.v === 'General' || !this.items().some((c) => c.origen === o.v)));
  protected readonly valores = signal<Record<Efecto, boolean | null>>(this.sinEfectos());
  protected readonly tipoCalculo = signal('');
  protected readonly parametro = signal('');
  protected readonly orden = signal('');
  protected readonly norma = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Conceptos']);
    void this.cargar();
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }
  protected puedeRevisar(): boolean { return this.auth.tienePermiso('planilla.revisar'); }
  protected propia(v: VersionConcepto): boolean { return esPropia(v.propuestoPor, this.sesion.usuario()?.sub); }
  protected err(k: string): string { return this.errores()[k] ?? ''; }
  protected siNo(b: boolean): string { return b ? 'S\u00ed' : 'No'; }
  protected textoNaturaleza(n: string): string { return this.naturalezas.find((x) => x.v === n)?.t ?? n; }
  protected textoClase(c: string | null | undefined): string { return this.clases.find((x) => x.v === c)?.t ?? ''; }
  protected textoOrigen(o: string): string {
    return o === 'CarreraProfesional' ? 'los puntos de carrera profesional' : o === 'SalarioBase' ? 'el salario base' : 'el salario global';
  }
  protected textoTipo(t: string): string { return this.tiposCalculo.find((x) => x.v === t)?.t ?? t; }

  private sinEfectos(): Record<Efecto, boolean | null> {
    return { cotiza: null, gravaRenta: null, sumaAguinaldo: null, sumaSalarioEscolar: null, permiteSalarioGlobal: null };
  }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.conceptos());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver los conceptos de planilla'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected alternar(c: Concepto): void {
    this.abiertoId.set(this.abiertoId() === c.id ? null : c.id);
  }

  /** Version propuesta pendiente del concepto (como mucho una). */
  protected propuesta(c: Concepto): VersionConcepto | null {
    return c.versiones.find((v) => v.estado === 'Propuesto') ?? null;
  }

  /** Diferencias de la propuesta respecto de la vigente (o de la ultima aprobada), en texto. */
  protected comparacion(c: Concepto): string[] {
    const nueva = this.propuesta(c);
    const base = c.vigente ?? [...c.versiones].reverse().find((v) => v.estado === 'Aprobado') ?? null;
    if (!nueva || !base) return [];
    const r: string[] = [];
    for (const e of this.efectos) if (base[e.k] !== nueva[e.k]) r.push(`${e.t}: ${this.siNo(base[e.k])} \u2192 ${this.siNo(nueva[e.k])}`);
    if (base.tipoCalculo !== nueva.tipoCalculo) r.push(`Tipo de c\u00e1lculo: ${this.textoTipo(base.tipoCalculo)} \u2192 ${this.textoTipo(nueva.tipoCalculo)}`);
    if ((base.parametroCodigo ?? '') !== (nueva.parametroCodigo ?? '')) {
      r.push(`Par\u00e1metro: ${base.parametroCodigo ?? 'ninguno'} \u2192 ${nueva.parametroCodigo ?? 'ninguno'}`);
    }
    if (base.orden !== nueva.orden) r.push(`Orden: ${base.orden} \u2192 ${nueva.orden}`);
    if (base.norma !== nueva.norma) r.push(`Norma: ${base.norma} \u2192 ${nueva.norma}`);
    r.push(`Vigencia: desde ${base.vigenteDesde} \u2192 desde ${nueva.vigenteDesde}`);
    return r;
  }

  protected nuevoConcepto(): void { this.abrirForm({ tipo: 'concepto' }); }

  protected nuevaVersion(c: Concepto): void {
    this.abrirForm({ tipo: 'version', concepto: c });
    // Se precargan los datos no sensibles de la ultima version; los efectos se eligen otra vez, a proposito.
    const ultima = c.versiones[c.versiones.length - 1];
    if (ultima) {
      this.tipoCalculo.set(ultima.tipoCalculo);
      this.parametro.set(ultima.parametroCodigo ?? '');
      this.orden.set(String(ultima.orden));
    }
  }

  private abrirForm(m: Modo): void {
    this.modo.set(m);
    this.codigo.set('');
    this.nombre.set('');
    this.naturaleza.set('');
    this.origen.set('General');
    this.valores.set(this.sinEfectos());
    this.tipoCalculo.set('');
    this.parametro.set('');
    this.orden.set('');
    this.norma.set('');
    this.desde.set('');
    this.hasta.set('');
    this.errores.set({});
    this.errorForm.set('');
    this.exito.set('');
  }

  protected cancelar(): void { this.modo.set(null); }

  protected elegirEfecto(k: Efecto, v: boolean): void {
    this.valores.update((x) => ({ ...x, [k]: v }));
    this.errores.update((e) => {
      const { [k]: _, ...resto } = e;
      return resto;
    });
  }

  /** Valida (la API vuelve a validar) y arma los datos de la version. null si falta algo. */
  private armarVersion(e: Record<string, string>): PropuestaVersion | null {
    const v = this.valores();
    for (const ef of this.efectos) if (v[ef.k] === null) e[ef.k] = 'Elija S\u00ed o No.';
    if (!this.tipoCalculo()) e['tipoCalculo'] = 'Elija el tipo de c\u00e1lculo.';
    const parametro = this.parametro().trim().toUpperCase();
    if (parametro && !CODIGO.test(parametro)) e['parametro'] = 'C\u00f3digo de par\u00e1metro no v\u00e1lido.';
    if (!ENTERO.test(this.orden().trim())) e['orden'] = 'Indique el orden: un entero de 0 en adelante.';
    if (!this.norma().trim()) e['norma'] = 'Indique la norma que respalda la versi\u00f3n.';
    if (!this.desde()) e['desde'] = 'Indique el inicio de la vigencia.';
    if (this.hasta() && this.desde() && this.hasta() <= this.desde()) e['hasta'] = 'El fin debe ser posterior al inicio.';
    if (Object.keys(e).length > 0) return null;
    return {
      cotiza: v.cotiza!, gravaRenta: v.gravaRenta!, sumaAguinaldo: v.sumaAguinaldo!, sumaSalarioEscolar: v.sumaSalarioEscolar!,
      permiteSalarioGlobal: v.permiteSalarioGlobal!, tipoCalculo: this.tipoCalculo() as TipoCalculo,
      parametroCodigo: parametro || null, orden: Number(this.orden().trim()), norma: this.norma().trim(),
      vigenteDesde: this.desde(), vigenteHasta: this.hasta() || null,
    };
  }

  protected async proponer(): Promise<void> {
    const m = this.modo();
    if (!m || !this.puedeConfigurar()) return;
    this.errorForm.set('');
    this.exito.set('');
    const e: Record<string, string> = {};
    if (m.tipo === 'concepto') {
      if (!CODIGO.test(this.codigo().trim())) e['codigo'] = 'Use may\u00fasculas, d\u00edgitos y gui\u00f3n bajo (2 a 60), iniciando con letra.';
      if (!this.nombre().trim()) e['nombre'] = 'Indique el nombre.';
      if (!this.naturaleza()) e['naturaleza'] = 'Elija la naturaleza.';
      else if (this.naturaleza() === 'Rebajo' && !this.claseRebajo()) e['claseRebajo'] = 'Elija la clase de rebajo: pensi\u00f3n alimentaria, embargo o voluntario.';
      if (this.naturaleza() && this.origen() !== 'General' && this.naturaleza() !== 'Pago') e['naturaleza'] = 'El salario y los puntos de carrera se pagan con naturaleza Pago.';
    }
    const version = this.armarVersion(e);
    this.errores.set(e);
    if (!version) {
      const faltaEfecto = this.efectos.some((x) => e[x.k]);
      this.errorForm.set(faltaEfecto
        ? 'Elija S\u00ed o No en cada efecto: ninguno se asume. Revise tambi\u00e9n los dem\u00e1s campos marcados.'
        : 'Revise los campos marcados.');
      return;
    }
    this.enviando.set(true);
    try {
      if (m.tipo === 'concepto') {
        await this.api.crearConcepto({
          codigo: this.codigo().trim(), nombre: this.nombre().trim(), naturaleza: this.naturaleza() as NaturalezaConcepto,
          origen: this.origen(), ...(this.naturaleza() === 'Rebajo' ? { claseRebajo: this.claseRebajo() as ClaseRebajo } : {}), ...version,
        });
        this.exito.set('Concepto propuesto. Otra persona debe aprobar su primera versi\u00f3n.');
      } else {
        await this.api.proponerVersion(m.concepto.id, version);
        this.exito.set('Versi\u00f3n propuesta. Otra persona debe aprobarla.');
        this.abiertoId.set(m.concepto.id);
      }
      this.modo.set(null);
      await this.cargar();
    } catch (err) {
      // Se conserva todo lo escrito: solo se informa el motivo.
      this.errorForm.set(mensajePlanillas(err, 'proponer conceptos'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async resolver(c: Concepto, v: VersionConcepto, aprobar: boolean): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.resolviendo.set(v.id);
    try {
      await (aprobar ? this.api.aprobarVersion(v.id) : this.api.rechazarVersion(v.id));
      this.exito.set(`${c.codigo}: versi\u00f3n ${v.version} ${aprobar ? 'aprobada' : 'rechazada'}.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajePlanillas(e, aprobar ? 'aprobar conceptos' : 'rechazar conceptos'));
    } finally {
      this.resolviendo.set(null);
    }
  }
}
