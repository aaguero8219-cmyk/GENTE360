import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { ClasificacionPlaza, CondicionPlaza, PlazaDetalle, PlazasApi, clasificacionParaEnviar } from '@core/api/plazas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { ShellService } from '@shared/layout/shell.service';
import { ClasificacionCamposComponent } from './clasificacion-campos';
import { ClasificacionResumenComponent } from './clasificacion-resumen';

export type Movimiento = 'trasladar' | 'reclasificar' | 'presupuesto' | 'congelar' | 'reactivar' | 'eliminar';

const ETIQUETA_TIPO: Record<string, string> = {
  Creacion: 'Creaci\u00f3n', Traslado: 'Traslado', Reclasificacion: 'Reclasificaci\u00f3n', CambioPresupuesto: 'Cambio de presupuesto',
  Congelamiento: 'Congelamiento', Reactivacion: 'Reactivaci\u00f3n', Eliminacion: 'Eliminaci\u00f3n',
};

/** Detalle de una plaza: datos, ocupante vigente, historial y (con plazas.gestionar) los movimientos. */
@Component({
  selector: 'g360-plaza-detalle',
  imports: [FormsModule, RouterLink, MotivoFormComponent, ClasificacionCamposComponent, ClasificacionResumenComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plaza-detalle.html',
})
export class PlazaDetalleComponent implements OnInit {
  private readonly api = inject(PlazasApi);
  private readonly ruta = inject(ActivatedRoute);
  private readonly shell = inject(ShellService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly puedeGestionar = inject(Autorizacion).tienePermiso('plazas.gestionar');

  protected readonly detalle = signal<PlazaDetalle | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly movimiento = signal<Movimiento | null>(null);
  protected readonly enviando = signal(false);
  protected readonly errorMov = signal('');
  protected readonly faltantes = signal<string[]>([]);

  // Campos de los movimientos con datos propios.
  protected readonly unidad = signal('');
  protected readonly clase = signal('');
  protected readonly jornada = signal('');
  protected readonly condicion = signal<CondicionPlaza>('Propiedad');
  protected readonly categoria = signal('');
  protected readonly monto = signal('');
  protected readonly partida = signal('');
  protected readonly clasif = signal<ClasificacionPlaza>({});
  protected readonly justificacion = signal('');

  private id = 0;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Plazas', 'Detalle']);
    this.ruta.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((p) => {
      this.id = Number(p.get('id'));
      void this.cargar();
    });
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.detalle.set(await this.api.detalle(this.id));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver la plaza'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected etiquetaTipo(t: string): string { return ETIQUETA_TIPO[t] ?? t; }

  protected claseEstado(e: string): string {
    return e === 'Activa' ? 'b-ok' : e === 'Congelada' ? 'b-av' : 'b-gris';
  }

  protected abrir(m: Movimiento): void {
    const p = this.detalle()?.plaza;
    this.unidad.set(p?.unidadId ? String(p.unidadId) : '');
    this.clase.set(p?.clase ?? '');
    this.jornada.set(p?.jornada ?? '');
    this.condicion.set(p?.condicion ?? 'Propiedad');
    this.categoria.set(p?.categoriaSalarial ?? '');
    this.monto.set(p?.montoBase != null ? String(p.montoBase) : '');
    this.partida.set(p?.partida ?? '');
    this.clasif.set(p ? {
      claseDePuestoId: p.claseDePuestoId, especialidadId: p.especialidadId, categoriaSalarialId: p.categoriaSalarialId,
      programa: p.programa, subprograma: p.subprograma, actividad: p.actividad, subpartida: p.subpartida,
      fuenteFinanciamiento: p.fuenteFinanciamiento,
    } : {});
    this.justificacion.set('');
    this.faltantes.set([]);
    this.errorMov.set('');
    this.aviso.set('');
    this.movimiento.set(m);
  }

  protected cerrar(): void { this.movimiento.set(null); }

  /** Movimientos que solo piden justificacion (congelar, reactivar, eliminar). */
  protected async confirmarSimple(justificacion: string): Promise<void> {
    const m = this.movimiento();
    if (!m) return;
    const dto = { justificacion };
    await this.ejecutar(() =>
      m === 'congelar' ? this.api.congelar(this.id, dto)
        : m === 'reactivar' ? this.api.reactivar(this.id, dto)
          : this.api.eliminar(this.id, dto));
  }

  /** Movimientos con datos propios (trasladar, reclasificar, presupuesto). */
  protected async confirmarConDatos(): Promise<void> {
    const m = this.movimiento();
    if (!m || this.enviando()) return;
    const falta: string[] = [];
    const just = this.justificacion().trim();
    const u = this.unidad().trim();
    const monto = this.monto().trim();
    if (m === 'trasladar' && u && (!Number.isInteger(Number(u)) || Number(u) <= 0)) falta.push('La unidad debe ser un n\u00famero entero positivo.');
    if (m === 'reclasificar') {
      if (!this.clase().trim()) falta.push('La clase es obligatoria.');
      if (!this.jornada().trim()) falta.push('La jornada es obligatoria.');
    }
    if (m === 'presupuesto' && monto && (Number.isNaN(Number(monto)) || Number(monto) < 0)) falta.push('El monto base no puede ser negativo.');
    if (!just) falta.push('La justificaci\u00f3n es obligatoria.');
    this.faltantes.set(falta);
    if (falta.length) return;

    const id = this.id;
    await this.ejecutar(() =>
      m === 'trasladar' ? this.api.trasladar(id, { unidadId: u ? Number(u) : null, justificacion: just })
        : m === 'reclasificar'
          ? this.api.reclasificar(id, { clase: this.clase().trim(), jornada: this.jornada().trim(), condicion: this.condicion(), justificacion: just, ...clasificacionParaEnviar(this.clasif()) })
          : this.api.presupuesto(id, {
            categoriaSalarial: this.categoria().trim() || null, montoBase: monto ? Number(monto) : null,
            partida: this.partida().trim() || null, justificacion: just, ...clasificacionParaEnviar(this.clasif()),
          }));
  }

  private async ejecutar(accion: () => Promise<unknown>): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.errorMov.set('');
    try {
      await accion();
      this.movimiento.set(null);
      this.aviso.set('Movimiento registrado.');
      await this.cargar();
    } catch (e) {
      this.errorMov.set(mensajeAccion(e, 'gestionar plazas'));
    } finally {
      this.enviando.set(false);
    }
  }
}
