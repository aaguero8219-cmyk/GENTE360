import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { StepUpCancelado } from '@core/api/errores-api';
import { ArmadoEscala, EscalaDetalle, LineaEscala, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { esPropia, fechaCr, mensajePlanillas } from './cifras';
import { EscalaAccionesComponent } from './escala-acciones';
import { EscalaFormComponent } from './escala-form';
import { claseEscala, textoEscala } from './escalas';

/** Colones con 2 decimales y separador de miles; vacio como raya. */
export function colones(n: number | null | undefined): string {
  if (n === null || n === undefined) return '\u2014';
  const [ent, dec] = n.toFixed(2).split('.');
  return `\u20a1${ent.replace(/\B(?=(\d{3})+(?!\d))/g, ' ')},${dec}`;
}

/** Montos escritos en una fila de borrador. */
interface Edicion { base: string; global: string }

/**
 * Detalle de una escala: dos tablas (categorias profesionales y no profesionales). En borrador las lineas se corrigen a mano
 * (planilla.configurar); Enviar y Anular son de configurar; Aprobar y Rechazar de planilla.revisar, nunca de quien armo o envio.
 */
@Component({
  selector: 'g360-escala-detalle',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, EscalaFormComponent, EscalaAccionesComponent],
  templateUrl: './escala-detalle.html',
})
export class EscalaDetalleComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly escala = signal<EscalaDetalle | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly ocupado = signal(false);
  protected readonly editando = signal(false);
  protected readonly rechazando = signal(false);
  protected readonly motivo = signal('');
  protected readonly errorMotivo = signal('');
  protected readonly ediciones = signal<Record<number, Edicion>>({});
  /** Pestana visible; "Acciones de personal" solo existe con la escala Aprobada (Inc 38). */
  protected readonly pestana = signal<'categorias' | 'acciones'>('categorias');

  protected readonly profesionales = computed(() => (this.escala()?.lineas ?? []).filter((l) => l.profesional));
  /** Referencia estable derivada del detalle (un objeto nuevo por cada deteccion de cambios daria NG0100). */
  protected readonly valorForm = computed<ArmadoEscala | null>(() => {
    const e = this.escala();
    return e && {
      fechaAplicacion: e.fechaAplicacion, aplicaSalarioGlobal: e.aplicaSalarioGlobal,
      tipoProfesional: e.tipoAumentoProfesional, valorProfesional: e.valorAumentoProfesional,
      tipoNoProfesional: e.tipoAumentoNoProfesional, valorNoProfesional: e.valorAumentoNoProfesional,
      resolucion: e.resolucion, observacion: e.observacion,
    };
  });
  protected readonly noProfesionales = computed(() => (this.escala()?.lineas ?? []).filter((l) => !l.profesional));
  protected readonly estado = textoEscala;
  protected readonly clase = claseEscala;
  protected readonly colones = colones;
  protected readonly fecha = fechaCr;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Escala salarial']);
    this.ruta.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((p) => void this.cargar(Number(p.get('id'))));
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }
  protected puedeRevisar(): boolean { return this.auth.tienePermiso('planilla.revisar'); }
  protected enBorrador(): boolean { return this.escala()?.estado === 'Borrador'; }
  protected puedeEditarLineas(): boolean { return this.puedeConfigurar() && this.enBorrador(); }
  protected puedeAnular(): boolean {
    const e = this.escala()?.estado;
    return this.puedeConfigurar() && (e === 'Borrador' || e === 'PorAprobar');
  }
  /** Quien armo o envio la escala no la resuelve (la API responde 403 misma_persona). */
  protected puedeResolver(): boolean {
    const e = this.escala();
    if (!e || e.estado !== 'PorAprobar' || !this.puedeRevisar()) return false;
    const sub = this.sesion.usuario()?.sub;
    return !esPropia(e.creadaPor, sub) && !(e.enviadaPor !== null && esPropia(e.enviadaPor, sub));
  }
  protected propiaEnRevision(): boolean {
    const e = this.escala();
    return !!e && e.estado === 'PorAprobar' && this.puedeRevisar() && !this.puedeResolver();
  }

  private async cargar(id: number): Promise<void> {
    this.cargando.set(true);
    try {
      this.poner(await this.api.escala(id));
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver la escala salarial'));
    } finally {
      this.cargando.set(false);
    }
  }

  private poner(e: EscalaDetalle): void {
    this.escala.set(e);
    this.ediciones.set({});
  }

  protected edicion(l: LineaEscala): Edicion {
    return this.ediciones()[l.id] ?? {
      base: l.montoBase === null ? '' : String(l.montoBase), global: l.montoGlobal === null ? '' : String(l.montoGlobal),
    };
  }

  protected escribir(l: LineaEscala, campo: keyof Edicion, valor: string): void {
    this.ediciones.update((x) => ({ ...x, [l.id]: { ...this.edicion(l), [campo]: valor } }));
  }

  protected modificada(l: LineaEscala): boolean { return !!this.ediciones()[l.id]; }

  private async ejecutar(accion: string, tarea: () => Promise<EscalaDetalle>, ok: string): Promise<boolean> {
    this.error.set('');
    this.exito.set('');
    this.ocupado.set(true);
    try {
      this.poner(await tarea());
      this.exito.set(ok);
      return true;
    } catch (e) {
      if (!(e instanceof StepUpCancelado)) this.error.set(mensajePlanillas(e, accion));
      return false;
    } finally {
      this.ocupado.set(false);
    }
  }

  protected guardarLinea(l: LineaEscala): Promise<boolean> {
    const e = this.escala();
    if (!e || !this.puedeEditarLineas()) return Promise.resolve(false);
    const x = this.edicion(l);
    const num = (s: string) => (s.trim() === '' ? null : Number(s.trim().replace(',', '.')));
    return this.ejecutar('corregir la escala salarial',
      () => this.api.ajustarLinea(e.id, l.id, { montoBase: num(x.base), montoGlobal: num(x.global) }),
      `Categor\u00eda ${l.codigo} ajustada.`);
  }

  protected async guardarEncabezado(d: ArmadoEscala): Promise<void> {
    const e = this.escala();
    if (!e || !this.puedeConfigurar()) return;
    if (await this.ejecutar('editar la escala salarial', () => this.api.editarEscala(e.id, d), 'Escala actualizada.')) this.editando.set(false);
  }

  protected enviar(): void {
    const e = this.escala();
    if (e && this.puedeConfigurar()) void this.ejecutar('enviar la escala salarial', () => this.api.enviarEscala(e.id), 'Escala enviada a aprobaci\u00f3n.');
  }

  protected anular(): void {
    const e = this.escala();
    if (e && this.puedeAnular()) void this.ejecutar('anular la escala salarial', () => this.api.anularEscala(e.id), 'Escala anulada.');
  }

  protected aprobar(): void {
    const e = this.escala();
    if (e && this.puedeResolver()) void this.ejecutar('aprobar la escala salarial', () => this.api.aprobarEscala(e.id), 'Escala aprobada.');
  }

  protected async rechazar(): Promise<void> {
    const e = this.escala();
    if (!e || !this.puedeResolver()) return;
    const m = this.motivo().trim();
    if (!m) { this.errorMotivo.set('Indique el motivo del rechazo.'); return; }
    this.errorMotivo.set('');
    if (await this.ejecutar('rechazar la escala salarial', () => this.api.rechazarEscala(e.id, m), 'Escala rechazada.')) {
      this.rechazando.set(false);
      this.motivo.set('');
    }
  }
}
