import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PlanillasApi, ValorPuestoEntrada } from '@core/api/planillas.api';
import { ColumnaValor, ManualPuestosApi, PlusDetalle, ValorPuesto } from './manual-puestos.service';
import { diaAnteriorIso, diaSiguienteIso, hoyIso, mensajeEstructura } from './mensaje-estructura';
import { ModalFocoDirective } from './modal-foco.directive';

interface Campo { modo: 'Monto' | 'Porcentaje'; numero: string; texto: string }

/** Forma canonica para comparar numeros que llegan con la escala de la base ("65.0000" == "65"). Solo se compara; nunca se envia. */
function canon(s: string | null | undefined): string {
  const t = (s ?? '').trim();
  const m = /^(\d+)(?:\.(\d*))?$/.exec(t);
  if (!m) return t;
  const e = m[1].replace(/^0+(?=\d)/, '');
  const f = (m[2] ?? '').replace(/0+$/, '');
  return f ? `${e}.${f}` : e;
}

const CON_MODO = ['MontoOPorcentaje', 'CantidadDeMontoOPorcentaje'];

/** Valores de un plus en un puesto (Inc 34): captura por columna con vigencia, cierre/anulacion e historial. */
@Component({
  selector: 'g360-valores-plus-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ModalFocoDirective],
  template: `
    <div class="mp-fondo" g360ModalFoco (keydown.escape)="cerrar.emit()">
      <div class="mp-caja" role="dialog" aria-modal="true" aria-labelledby="vp-titulo">
        <h3 id="vp-titulo">Valores de {{ plus()?.nombre ?? 'plus' }} &middot; {{ puesto() }}</h3>
        @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:12px">{{ error() }}</div> }
        @if (cargando()) { <div class="muted" role="status">Cargando&hellip;</div> }
        @else if (plus(); as p) {
          @if (columnas().length === 0) {
            <div class="nota n-in" style="margin-bottom:12px">El plus no tiene columnas en su estructura.</div>
          } @else {
            <div class="campo">
              <label for="vp-desde">Rige desde</label>
              <input class="inp" id="vp-desde" type="date" [ngModel]="desde()" (ngModelChange)="desde.set($event)" name="vp-desde">
            </div>
            @for (c of columnas(); track c.columnaId) {
              <div class="campo">
                @if (c.tipoDato === 'Texto') {
                  <label [for]="'vp-txt-' + c.columnaId">{{ c.nombre }}</label>
                  <input class="inp" [id]="'vp-txt-' + c.columnaId" maxlength="500" [ngModel]="campo(c).texto" (ngModelChange)="poner(c, 'texto', $event)" [name]="'txt' + c.columnaId">
                } @else {
                  <label [for]="'vp-num-' + c.columnaId">{{ c.nombre }}</label>
                  <div class="acc">
                    @if (conModo(c)) {
                      <select class="inp" [id]="'vp-modo-' + c.columnaId" [attr.aria-label]="'Tipo de ' + c.nombre" [ngModel]="campo(c).modo" (ngModelChange)="poner(c, 'modo', $event)" [name]="'modo' + c.columnaId">
                        <option value="Monto">Monto</option>
                        <option value="Porcentaje">Porcentaje</option>
                      </select>
                    }
                    <input class="inp" [id]="'vp-num-' + c.columnaId" inputmode="decimal" [ngModel]="campo(c).numero" (ngModelChange)="poner(c, 'numero', $event)" [name]="'num' + c.columnaId">
                  </div>
                }
              </div>
            }
          }

          <h4>Historial</h4>
          @if (historial().length === 0) { <div class="muted">Este plus no tiene valores registrados en el puesto.</div> }
          @else {
            <table class="tbl">
              <thead><tr><th>Columna</th><th>Valor</th><th>Rige desde</th><th>Rigi&oacute; hasta</th><th>Acci&oacute;n</th></tr></thead>
              <tbody>
                @for (v of historial(); track v.id) {
                  <tr>
                    <td>{{ v.columna }} @if (v.columnaRetirada) { <span class="chip">Columna retirada</span> }</td>
                    <td>{{ textoValor(v) }}</td>
                    <td>{{ v.vigenteDesde }}</td>
                    <td>
                      @if (v.vigenteHasta === null) { <span class="muted">Sin fin</span> }
                      @else if (v.vigenteHasta === v.vigenteDesde) { <span class="chip">Anulado</span> }
                      @else { {{ ultimoDia(v) }} }
                    </td>
                    <td>
                      @if (v.vigenteHasta === null) {
                        @if (cerrando() === v.id) {
                          <div class="acc">
                            <label [for]="'vp-hasta-' + v.id">&Uacute;ltimo d&iacute;a que rige</label>
                            <input class="inp" type="date" [id]="'vp-hasta-' + v.id" [ngModel]="hasta()" (ngModelChange)="hasta.set($event)" [name]="'hasta' + v.id">
                            <button type="button" class="btn" [disabled]="enviando()" (click)="confirmarCierre(v)"><span>Confirmar</span></button>
                            <button type="button" class="btn btn-sec" (click)="cerrando.set(null)"><span>Cancelar</span></button>
                          </div>
                        } @else if (v.vigenteDesde > hoy) {
                          <button type="button" class="btn btn-sec" [disabled]="enviando()" [attr.aria-label]="'Anular ' + v.columna" (click)="anular(v)"><span>Anular</span></button>
                        } @else {
                          <button type="button" class="btn btn-sec" [attr.aria-label]="'Cerrar ' + v.columna" (click)="abrirCierre(v)"><span>Cerrar</span></button>
                        }
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          }
        }
        <div class="mp-acc">
          <button type="button" class="btn btn-sec" (click)="cerrar.emit()"><span>Salir</span></button>
          @if (!cargando() && columnas().length > 0) {
            <button type="button" class="btn" [disabled]="enviando()" (click)="guardar()"><span>Guardar</span></button>
          }
        </div>
      </div>
    </div>
  `,
})
export class ValoresPlusModalComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  private readonly planillas = inject(PlanillasApi);

  readonly plazaId = input.required<number>();
  readonly plusId = input.required<number>();
  readonly puesto = input.required<string>();
  readonly cerrar = output<void>();
  readonly guardado = output<void>();

  protected readonly hoy = hoyIso();
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly plus = signal<PlusDetalle | null>(null);
  protected readonly desde = signal(hoyIso());
  protected readonly campos = signal<Record<number, Campo>>({});
  protected readonly cerrando = signal<number | null>(null);
  protected readonly hasta = signal('');

  protected readonly columnas = computed<ColumnaValor[]>(() => this.plus()?.columnas ?? []);
  protected readonly historial = computed<ValorPuesto[]>(() => this.plus()?.historial ?? []);

  ngOnInit(): void {
    this.api.estructuraSalarialPuesto(this.plazaId()).then(
      (r) => {
        const p = r.pluses.find((x) => x.plusId === this.plusId()) ?? null;
        this.plus.set(p);
        const campos: Record<number, Campo> = {};
        for (const c of p?.columnas ?? []) {
          campos[c.columnaId] = { modo: c.vigente?.modo ?? 'Monto', numero: canon(c.vigente?.numero), texto: c.vigente?.texto ?? '' };
        }
        this.campos.set(campos);
        this.cargando.set(false);
      },
      (e) => { this.error.set(mensajeEstructura(e, 'ver los valores del plus')); this.cargando.set(false); },
    );
  }

  protected conModo(c: ColumnaValor): boolean { return CON_MODO.includes(c.tipoDato); }
  protected campo(c: ColumnaValor): Campo { return this.campos()[c.columnaId] ?? { modo: 'Monto', numero: '', texto: '' }; }
  protected poner(c: ColumnaValor, k: keyof Campo, v: string): void {
    this.campos.update((m) => ({ ...m, [c.columnaId]: { ...this.campo(c), [k]: v } }));
  }

  protected textoValor(v: ValorPuesto): string {
    if (v.texto) return v.texto;
    if (v.numero === null) return '';
    return v.modo === 'Porcentaje' ? `${v.numero} %` : v.numero;
  }
  protected ultimoDia(v: ValorPuesto): string { return diaAnteriorIso(v.vigenteHasta!); }

  /** Entrada a enviar para una columna, o null si no cambio respecto del vigente. */
  private entrada(c: ColumnaValor): ValorPuestoEntrada | null {
    const k = this.campo(c);
    const v = c.vigente;
    if (c.tipoDato === 'Texto') {
      const t = k.texto.trim();
      return t && t !== (v?.texto ?? '') ? { columnaId: c.columnaId, texto: t } : null;
    }
    const n = k.numero.trim();
    if (!n) return null;
    const cambioNum = canon(n) !== canon(v?.numero);
    if (this.conModo(c)) {
      const cambioModo = k.modo !== (v?.modo ?? 'Monto') || !v;
      return cambioNum || cambioModo ? { columnaId: c.columnaId, modo: k.modo, numero: n } : null;
    }
    return cambioNum ? { columnaId: c.columnaId, numero: n } : null;
  }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    const valores = this.columnas().map((c) => this.entrada(c)).filter((x): x is ValorPuestoEntrada => x !== null);
    if (valores.length === 0) { this.error.set('No hay cambios que guardar.'); return; }
    if (!this.desde()) { this.error.set('Indique desde cu\u00e1ndo rige.'); return; }
    this.enviando.set(true);
    try {
      await this.planillas.guardarValoresPuesto(this.plazaId(), this.plusId(), { vigenteDesde: this.desde(), valores });
      this.guardado.emit();
    } catch (e) {
      this.error.set(mensajeEstructura(e, 'guardar los valores del plus'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirCierre(v: ValorPuesto): void { this.error.set(''); this.hasta.set(''); this.cerrando.set(v.id); }

  protected async confirmarCierre(v: ValorPuesto): Promise<void> {
    if (!this.hasta()) { this.error.set('Indique el \u00faltimo d\u00eda que rige.'); return; }
    if (this.hasta() < v.vigenteDesde) { this.error.set('El \u00faltimo d\u00eda no puede ser anterior al inicio del valor.'); return; }
    await this.cerrarValor(v, diaSiguienteIso(this.hasta()));
  }

  /** Un valor que aun no rige se anula: hasta igual a su propio inicio (rango vacio). */
  protected anular(v: ValorPuesto): Promise<void> { return this.cerrarValor(v, v.vigenteDesde); }

  private async cerrarValor(v: ValorPuesto, hasta: string): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.enviando.set(true);
    try {
      await this.planillas.cerrarValorPuesto(this.plazaId(), this.plusId(), v.id, hasta);
      this.guardado.emit();
    } catch (e) {
      this.error.set(mensajeEstructura(e, 'cerrar el valor'));
    } finally {
      this.enviando.set(false);
    }
  }
}
