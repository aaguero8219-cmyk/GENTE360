import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PropuestaParametro, TipoParametro, Tramo } from '@core/api/planillas.api';
import { mensajePlanillas, montoValido, porcentajeADecimal } from './cifras';

interface FilaTramo { desde: string; hasta: string; tasa: string }

const CODIGO = /^[A-Z][A-Z0-9_]{1,59}$/;

/**
 * Formulario de propuesta de un parametro (nacional o excepcion institucional): mismo cuerpo y mismas reglas en la API.
 * Las tasas se escriben en porcentaje y se envian como decimal en texto exacto; los montos, como texto. Si la API
 * rechaza (409, 422...), se muestra su motivo y se conserva lo escrito.
 */
@Component({
  selector: 'g360-propuesta-parametro',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './propuesta-parametro.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}.tr{display:grid;grid-template-columns:1fr 1fr 1fr auto;gap:8px;align-items:end}`],
})
export class PropuestaParametroComponent {
  /** Envia la propuesta; si lanza, el formulario muestra el motivo y conserva lo escrito. */
  readonly enviar = input.required<(p: PropuestaParametro) => Promise<void>>();
  /** Titulo de la seccion del formulario. */
  readonly titulo = input('Nueva propuesta');

  protected readonly tipos: { v: TipoParametro; t: string }[] = [
    { v: 'Tasa', t: 'Tasa (porcentaje)' }, { v: 'Monto', t: 'Monto (colones)' }, { v: 'Tramos', t: 'Tramos' },
  ];

  protected readonly codigo = signal('');
  protected readonly tipo = signal<TipoParametro>('Tasa');
  protected readonly tasa = signal('');
  protected readonly monto = signal('');
  protected readonly tramos = signal<FilaTramo[]>([{ desde: '0', hasta: '', tasa: '' }]);
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly norma = signal('');

  protected readonly errores = signal<Record<string, string>>({});
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected err(campo: string): string { return this.errores()[campo] ?? ''; }

  protected cambiarTramo(i: number, k: keyof FilaTramo, v: string): void {
    this.tramos.update((l) => l.map((t, j) => (j === i ? { ...t, [k]: v } : t)));
  }

  protected agregarTramo(): void {
    this.tramos.update((l) => [...l, { desde: l[l.length - 1]?.hasta ?? '', hasta: '', tasa: '' }]);
  }

  protected quitarTramo(i: number): void {
    this.tramos.update((l) => (l.length > 1 ? l.filter((_, j) => j !== i) : l));
  }

  /** Valida en el cliente (la API vuelve a validar) y arma el cuerpo con las cifras como texto. */
  private armar(): PropuestaParametro | null {
    const e: Record<string, string> = {};
    const codigo = this.codigo().trim();
    if (!CODIGO.test(codigo)) e['codigo'] = 'Use may\u00fasculas, d\u00edgitos y gui\u00f3n bajo (2 a 60), iniciando con letra.';
    const norma = this.norma().trim();
    if (!norma) e['norma'] = 'Indique la norma que respalda el valor.';
    if (!this.desde()) e['desde'] = 'Indique el inicio de la vigencia.';
    if (this.hasta() && this.desde() && this.hasta() <= this.desde()) e['hasta'] = 'El fin debe ser posterior al inicio.';

    let valor: PropuestaParametro['valor'] = {};
    const tipo = this.tipo();
    if (tipo === 'Tasa') {
      const t = porcentajeADecimal(this.tasa());
      if (t === null) e['tasa'] = 'Escriba un porcentaje entre 0 y 100 con punto decimal y hasta 4 decimales (p. ej. 4.33).';
      else valor = { tasa: t };
    } else if (tipo === 'Monto') {
      const m = this.monto().trim();
      if (!montoValido(m)) e['monto'] = 'Escriba un monto con punto decimal y hasta 2 decimales (p. ej. 1720.00).';
      else valor = { monto: m };
    } else {
      const lista: Tramo[] = [];
      this.tramos().forEach((t, i) => {
        const ultimo = i === this.tramos().length - 1;
        const tasa = porcentajeADecimal(t.tasa);
        const hasta = t.hasta.trim();
        if (!montoValido(t.desde) || (hasta !== '' && !montoValido(hasta)) || tasa === null || (!ultimo && hasta === '')) {
          e['tramos'] = `Revise el tramo ${i + 1}: montos con punto decimal, porcentaje entre 0 y 100; solo el \u00faltimo queda sin \u00abhasta\u00bb.`;
        } else lista.push({ desde: t.desde.trim(), hasta: hasta === '' ? null : hasta, tasa });
      });
      valor = { tramos: lista };
    }

    this.errores.set(e);
    if (Object.keys(e).length > 0) return null;
    return { codigo, tipo, valor, vigenteDesde: this.desde(), vigenteHasta: this.hasta() || null, norma };
  }

  protected async proponer(): Promise<void> {
    this.error.set('');
    this.exito.set('');
    const p = this.armar();
    if (!p) {
      this.error.set('Revise los campos marcados.');
      return;
    }
    this.enviando.set(true);
    try {
      await this.enviar()(p);
      this.exito.set(`Propuesta de ${p.codigo} registrada. Otra persona debe aprobarla.`);
      this.codigo.set('');
      this.tasa.set('');
      this.monto.set('');
      this.tramos.set([{ desde: '0', hasta: '', tasa: '' }]);
      this.hasta.set('');
      this.norma.set('');
    } catch (e) {
      // Se conserva todo lo escrito: solo se informa el motivo.
      this.error.set(mensajePlanillas(e, 'proponer par\u00e1metros'));
    } finally {
      this.enviando.set(false);
    }
  }
}
