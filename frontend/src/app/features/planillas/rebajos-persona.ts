import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Concepto, FormaRebajo, PlanillasApi, PropuestaRebajo, RebajoPersona } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, colones, decimalAPorcentaje, fechaCr, mensajePlanillas, montoValido, porcentajeADecimal, textoEstado } from './cifras';

const CLASES: Record<string, string> = { PensionAlimentaria: 'Pensi\u00f3n alimentaria', Embargo: 'Embargo', Voluntario: 'Voluntario' };
const FORMAS: Record<FormaRebajo, string> = { MontoFijo: 'Monto fijo', Porcentaje: 'Porcentaje', ParteEmbargable: 'Parte embargable' };

/**
 * Rebajas de una persona (pension, embargos y voluntarias). Se proponen aqui (planilla.calcular); las aprueba otra persona
 * desde Por revisar. La referencia del oficio es obligatoria en pensiones y embargos. Nada se borra: solo se cierra la vigencia.
 */
@Component({
  selector: 'g360-planillas-rebajos-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './rebajos-persona.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class RebajosPersonaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly personaId = Number(this.ruta.snapshot.paramMap.get('id'));
  protected readonly nombre = signal('');
  protected readonly items = signal<RebajoPersona[]>([]);
  protected readonly conceptos = signal<Concepto[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  protected readonly abierto = signal(false);
  protected readonly concepto = signal('');
  protected readonly forma = signal('');
  protected readonly monto = signal('');
  protected readonly tasa = signal('');
  protected readonly saldo = signal('');
  protected readonly benNombre = signal('');
  protected readonly benIdent = signal('');
  protected readonly referencia = signal('');
  protected readonly recibido = signal('');
  protected readonly respaldo = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  protected readonly cierreId = signal<number | null>(null);
  protected readonly cierreHasta = signal('');
  protected readonly errorCierre = signal('');

  protected readonly rebajos = computed(() => this.conceptos().filter((c) => c.naturaleza === 'Rebajo' && c.claseRebajo));
  protected readonly claseElegida = computed(() => this.rebajos().find((c) => String(c.id) === this.concepto())?.claseRebajo ?? null);
  protected readonly exigeReferencia = computed(() => this.claseElegida() === 'PensionAlimentaria' || this.claseElegida() === 'Embargo');
  protected readonly formas = computed<{ v: FormaRebajo; t: string }[]>(() => {
    const lista: FormaRebajo[] = ['MontoFijo', 'Porcentaje'];
    if (this.claseElegida() === 'Embargo') lista.push('ParteEmbargable');
    return lista.map((v) => ({ v, t: FORMAS[v] }));
  });

  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;
  protected readonly fecha = fechaCr;
  protected readonly c = colones;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Personas de planilla', 'Rebajas']);
    void this.cargar();
  }

  protected puedeProponer(): boolean { return this.auth.tienePermiso('planilla.calcular'); }
  protected err(k: string): string { return this.errores()[k] ?? ''; }
  protected textoClase(k: string | null): string { return k ? (CLASES[k] ?? k) : ''; }
  protected textoForma(f: string): string { return FORMAS[f as FormaRebajo] ?? f; }

  /** Lo que se descuenta, en una frase: el monto, el porcentaje o el saldo de la parte embargable. */
  protected valor(x: RebajoPersona): string {
    if (x.forma === 'MontoFijo') return colones(x.monto);
    if (x.forma === 'Porcentaje') return x.tasa ? `${decimalAPorcentaje(x.tasa)} %` : '';
    return `Parte embargable, saldo ${colones(x.saldoInicial)}`;
  }

  private async cargar(): Promise<void> {
    try {
      const [p, lista] = await Promise.all([this.api.persona(this.personaId), this.api.rebajos(this.personaId)]);
      this.nombre.set(p.nombre);
      this.items.set(lista);
      this.shell.migas.set(['Planillas', 'Personas de planilla', p.nombre, 'Rebajas']);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las rebajas'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async abrirForm(): Promise<void> {
    this.abierto.set(true);
    this.exito.set('');
    this.errorForm.set('');
    this.errores.set({});
    for (const s of [this.concepto, this.forma, this.monto, this.tasa, this.saldo, this.benNombre, this.benIdent, this.referencia, this.recibido, this.respaldo, this.desde, this.hasta]) s.set('');
    if (this.conceptos().length === 0) {
      try { this.conceptos.set(await this.api.conceptos()); } catch (e) { this.errorForm.set(mensajePlanillas(e, 'ver los conceptos')); }
    }
  }

  protected cancelar(): void { this.abierto.set(false); }

  protected cambiarConcepto(v: string): void {
    this.concepto.set(v);
    // La parte embargable solo existe en embargos: si cambia la clase se vuelve a elegir la forma.
    if (this.forma() === 'ParteEmbargable' && this.claseElegida() !== 'Embargo') this.forma.set('');
  }

  protected async proponer(): Promise<void> {
    if (!this.puedeProponer()) return;
    this.errorForm.set('');
    const e: Record<string, string> = {};
    const forma = this.forma() as FormaRebajo | '';
    if (!this.concepto()) e['concepto'] = 'Elija el concepto de rebajo.';
    if (!forma) e['forma'] = 'Elija la forma de la rebaja.';
    let monto: string | null = null;
    let tasa: string | null = null;
    let saldo: string | null = null;
    if (forma === 'MontoFijo') {
      if (!montoValido(this.monto()) || Number(this.monto()) <= 0) e['monto'] = 'Indique un monto mayor que cero, con punto decimal y hasta dos decimales.';
      else monto = this.monto().trim();
    }
    if (forma === 'Porcentaje') {
      const t = porcentajeADecimal(this.tasa());
      if (t === null || t === '0') e['tasa'] = 'Indique un porcentaje mayor que cero y hasta 100, con punto decimal.';
      else tasa = t;
    }
    if (forma === 'ParteEmbargable' || this.saldo().trim()) {
      if (!montoValido(this.saldo()) || Number(this.saldo()) <= 0) e['saldo'] = forma === 'ParteEmbargable' ? 'Indique el saldo inicial del embargo.' : 'El saldo debe ser un monto mayor que cero.';
      else saldo = this.saldo().trim();
    }
    if (!this.benNombre().trim()) e['benNombre'] = 'Indique el nombre del beneficiario.';
    if (!this.benIdent().trim()) e['benIdent'] = 'Indique la identificaci\u00f3n del beneficiario.';
    if (this.exigeReferencia() && !this.referencia().trim()) e['referencia'] = 'Indique el n\u00famero de expediente u oficio: es obligatorio en pensiones y embargos.';
    if (!this.recibido()) e['recibido'] = 'Indique la fecha en que se recibi\u00f3 el oficio o la solicitud.';
    if (!this.desde()) e['desde'] = 'Indique desde cu\u00e1ndo rige.';
    if (this.hasta() && this.desde() && this.hasta() <= this.desde()) e['hasta'] = 'El fin debe ser posterior al inicio.';
    if (!this.respaldo().trim()) e['respaldo'] = 'Indique el documento que respalda la rebaja.';
    this.errores.set(e);
    if (Object.keys(e).length > 0) { this.errorForm.set('Revise los campos marcados.'); return; }

    const cuerpo: PropuestaRebajo = {
      conceptoId: Number(this.concepto()), forma: forma as FormaRebajo, monto, tasa, saldoInicial: saldo,
      beneficiarioNombre: this.benNombre().trim(), beneficiarioIdentificacion: this.benIdent().trim(), referencia: this.referencia().trim() || null,
      recibidoEn: this.recibido(), respaldo: this.respaldo().trim(), vigenteDesde: this.desde(), vigenteHasta: this.hasta() || null,
    };
    this.enviando.set(true);
    try {
      await this.api.proponerRebajo(this.personaId, cuerpo);
      this.exito.set('Rebaja propuesta. Otra persona debe aprobarla antes de que se descuente.');
      this.abierto.set(false);
      this.items.set(await this.api.rebajos(this.personaId));
    } catch (err) {
      // Se conserva todo lo escrito: solo se informa el motivo.
      this.errorForm.set(mensajePlanillas(err, 'proponer rebajas'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirCierre(x: RebajoPersona): void {
    this.cierreId.set(x.id);
    this.cierreHasta.set('');
    this.errorCierre.set('');
    this.exito.set('');
  }

  protected async cerrar(x: RebajoPersona): Promise<void> {
    this.errorCierre.set('');
    if (!this.cierreHasta()) { this.errorCierre.set('Indique el primer d\u00eda sin la rebaja.'); return; }
    if (this.cierreHasta() <= x.vigenteDesde) { this.errorCierre.set('El cierre debe ser posterior al inicio de la vigencia.'); return; }
    this.enviando.set(true);
    try {
      await this.api.cerrarRebajo(x.id, this.cierreHasta());
      this.exito.set(`Rebaja ${x.codigoConcepto}: vigencia cerrada.`);
      this.cierreId.set(null);
      this.items.set(await this.api.rebajos(this.personaId));
    } catch (e) {
      this.errorCierre.set(mensajePlanillas(e, 'cerrar rebajas'));
    } finally {
      this.enviando.set(false);
    }
  }
}
