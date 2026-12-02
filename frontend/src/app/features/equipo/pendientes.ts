import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EquipoApi, PendienteConsolidado } from '@core/api/equipo.api';
import { VacacionesApi } from '@core/api/vacaciones.api';
import { PermisosSolicitudesApi } from '@core/api/permisos.api';
import { AccionesPersonalApi } from '@core/api/acciones-personal.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { MotivoFormComponent } from '@features/atestados/motivo-form';

const TAMANO = 20;
const ETIQUETAS: Record<string, string> = { vacaciones: 'Vacaciones', permiso: 'Permiso', accion: 'Acci\u00f3n de personal' };

/** Bandeja consolidada de jefatura: pendientes de vacaciones, permisos y acciones; cada decision va a la API de su tipo. */
@Component({
  selector: 'g360-pendientes-equipo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MotivoFormComponent, RouterLink],
  templateUrl: './pendientes.html',
})
export class PendientesEquipoComponent implements OnInit {
  private readonly equipo = inject(EquipoApi);
  private readonly vacaciones = inject(VacacionesApi);
  private readonly permisos = inject(PermisosSolicitudesApi);
  private readonly acciones = inject(AccionesPersonalApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  protected readonly pagina = signal(1);
  protected readonly items = signal<PendienteConsolidado[]>([]);
  protected readonly total = signal(0);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly errorAccion = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<PendienteConsolidado | null>(null);

  protected readonly claveMotivo = computed(() => { const r = this.rechazando(); return r ? [r.tipo + r.id] : []; });
  protected readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * TAMANO + 1));
  protected readonly hasta = computed(() => Math.min(this.pagina() * TAMANO, this.total()));
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => this.pagina() * TAMANO < this.total());

  ngOnInit(): void {
    this.shell.migas.set(['Trabajo', 'Mi equipo', 'Pendientes']);
    void this.cargar();
  }

  protected etiqueta(tipo: string): string { return ETIQUETAS[tipo] ?? tipo; }
  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  protected async aprobar(i: PendienteConsolidado): Promise<void> {
    await this.ejecutar(() => this.porTipo(i, 'aprobar'));
  }

  protected abrirRechazo(i: PendienteConsolidado): void { this.errorAccion.set(''); this.rechazando.set(i); }
  protected cerrarRechazo(): void { this.rechazando.set(null); this.errorAccion.set(''); }

  protected async confirmarRechazo(motivo: string): Promise<void> {
    const i = this.rechazando();
    if (!i) return;
    if (await this.ejecutar(() => this.porTipo(i, 'rechazar', motivo))) this.rechazando.set(null);
  }

  /** Despacha a la API propia del tipo (cada una valida el nivel de aprobacion y el estado). */
  private porTipo(i: PendienteConsolidado, op: 'aprobar' | 'rechazar', motivo = ''): Promise<unknown> {
    switch (i.tipo) {
      case 'vacaciones': return op === 'aprobar' ? this.vacaciones.aprobar(i.id) : this.vacaciones.rechazar(i.id, motivo);
      case 'permiso': return op === 'aprobar' ? this.permisos.aprobar(i.id) : this.permisos.rechazar(i.id, motivo);
      case 'accion': return op === 'aprobar' ? this.acciones.aprobar(i.id) : this.acciones.rechazar(i.id, motivo);
      default: return Promise.reject(new Error('Tipo de pendiente desconocido: ' + i.tipo));
    }
  }

  private async ejecutar(accion: () => Promise<unknown>): Promise<boolean> {
    if (this.enviando()) return false;
    this.enviando.set(true);
    this.errorAccion.set('');
    try {
      await accion();
    } catch (e) {
      this.errorAccion.set(mensajeAccion(e, 'resolver pendientes'));
      this.enviando.set(false);
      return false;
    }
    this.enviando.set(false);
    await this.cargar();
    return true;
  }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    try {
      const r = await this.equipo.pendientes(this.pagina(), TAMANO);
      if (id !== this.peticion) return;
      this.items.set(r.items);
      this.total.set(r.total);
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      this.error.set(e instanceof HttpErrorResponse && e.status === 403
        ? 'No tiene un equipo a cargo para consultar pendientes.'
        : 'No se pudo cargar la bandeja. Intente de nuevo.');
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
