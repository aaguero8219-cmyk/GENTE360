import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Autorizacion } from '@core/auth/autorizacion';
import { ColumnaValor, EstadoPlusPuesto, EstructuraSalarialClase, EstructuraSalarialPuesto, ManualPuestosApi, PlusMonto, PuestoSalarial } from './manual-puestos.service';
import { formatoColones, mensajeEstructura, numeroCanonico } from './mensaje-estructura';
import { ValoresPlusModalComponent } from './valores-plus-modal';

export const TEXTO_ESTADO_PLUS: Record<EstadoPlusPuesto, string> = {
  Calculado: 'Calculado', SinValores: 'Sin valores', SinEscala: 'Sin monto en la escala aprobada', SegunPersona: 'Seg\u00fan la persona',
  SegunCarrera: 'Seg\u00fan carrera profesional', NoAplicaSalarioGlobal: 'No aplica (salario global)', SoloInformativo: 'Solo informativo',
};

const TEXTO_BASE: Record<string, string> = { SinCategoria: 'Puesto sin categor\u00eda salarial', SinEscala: 'Sin monto en la escala aprobada' };

function textoColumna(c: ColumnaValor): string {
  const v = c.vigente!;
  const monto = (): string => (v.modo === 'Porcentaje' ? numeroCanonico(v.numero) + ' % del salario base' : formatoColones(v.numero));
  switch (c.tipoDato) {
    case 'Monetario': return formatoColones(v.numero);
    case 'MontoOPorcentaje': return monto();
    case 'CantidadDeMontoOPorcentaje': return monto() + ' por unidad';
    case 'Texto': return v.texto ?? '';
    default: return numeroCanonico(v.numero);
  }
}

/** Pestana "Estructura salarial legal": base, pluses con su monto y total fijo de cada puesto de la clase. */
@Component({
  selector: 'g360-estructura-salarial-legal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ValoresPlusModalComponent],
  templateUrl: './estructura-salarial-legal.html',
})
export class EstructuraSalarialLegalComponent {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);

  readonly claseId = input.required<number>();

  protected readonly datos = signal<EstructuraSalarialClase | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly abiertos = signal<number[]>([]);
  /** Detalle por puesto expandido (null = cargando o fallo: la fila sigue mostrando monto y estado). */
  protected readonly detalles = signal<Record<number, EstructuraSalarialPuesto | null>>({});
  protected readonly dialogo = signal<{ plazaId: number; plusId: number; puesto: string } | null>(null);
  protected readonly puedeConfigurar = computed(() => this.auth.tienePermiso('planilla.configurar'));

  constructor() {
    effect(() => {
      const id = this.claseId();
      untracked(() => { this.abiertos.set([]); this.detalles.set({}); void this.cargar(id); });
    });
  }

  private token = 0;

  private async cargar(id: number): Promise<void> {
    const t = ++this.token;
    this.cargando.set(true);
    this.error.set('');
    try {
      const d = await this.api.estructuraSalarial(id);
      if (t === this.token) this.datos.set(d);
    } catch (e) {
      if (t === this.token) { this.datos.set(null); this.error.set(mensajeEstructura(e, 'ver la estructura salarial legal')); }
    } finally {
      if (t === this.token) this.cargando.set(false);
    }
  }

  protected abierto(p: PuestoSalarial): boolean { return this.abiertos().includes(p.plazaId); }
  protected alternar(p: PuestoSalarial): void {
    const abre = !this.abierto(p);
    this.abiertos.update((a) => (abre ? [...a, p.plazaId] : a.filter((x) => x !== p.plazaId)));
    if (abre) void this.cargarDetalle(p.plazaId);
  }

  private readonly tokensDetalle = new Map<number, number>();

  private async cargarDetalle(plazaId: number): Promise<void> {
    if (!this.datos()?.veMontos) return;
    const t = (this.tokensDetalle.get(plazaId) ?? 0) + 1;
    this.tokensDetalle.set(plazaId, t);
    const clase = this.token;
    try {
      const d = await this.api.estructuraSalarialPuesto(plazaId);
      if (t === this.tokensDetalle.get(plazaId) && clase === this.token) this.detalles.update((m) => ({ ...m, [plazaId]: d }));
    } catch {
      if (t === this.tokensDetalle.get(plazaId) && clase === this.token) this.detalles.update((m) => ({ ...m, [plazaId]: null }));
    }
  }
  protected textoBase(p: PuestoSalarial): string { return TEXTO_BASE[p.estadoBase ?? ''] ?? ''; }
  protected textoEsquema(p: PuestoSalarial): string { return p.esquema === 'Global' ? 'Salario global' : 'Salario compuesto'; }
  protected estado(p: PlusMonto): string { return p.estado ? TEXTO_ESTADO_PLUS[p.estado] : ''; }
  protected puedeValores(p: PlusMonto): boolean { return !!this.datos()?.veMontos && this.puedeConfigurar() && p.estado !== 'SegunCarrera'; }
  protected abrir(f: PuestoSalarial, p: PlusMonto): void { this.dialogo.set({ plazaId: f.plazaId, plusId: p.plusId, puesto: f.puesto }); }
  protected cerrar(): void { this.dialogo.set(null); }
  protected guardado(): void {
    this.dialogo.set(null);
    void this.cargar(this.claseId());
    for (const id of this.abiertos()) void this.cargarDetalle(id);
  }
  protected fmt(s: string | null): string { return formatoColones(s); }

  /** Texto de "Valor en este puesto": lo vigente de cada columna del plus; raya si no hay valor, el plus es de carrera o el detalle no llego. */
  protected valorEnPuesto(f: PuestoSalarial, p: PlusMonto): string {
    const raya = '\u2014';
    const pl = this.detalles()[f.plazaId]?.pluses.find((x) => x.plusId === p.plusId);
    if (!pl || p.estado === 'SegunCarrera') return raya;
    const cols = (pl.columnas ?? []).filter((x) => x.vigente);
    if (cols.length === 0) return raya;
    const textos = cols.map((x) => textoColumna(x));
    return cols.length === 1 ? textos[0] : cols.map((x, i) => x.nombre + ': ' + textos[i]).join('; ');
  }
}
