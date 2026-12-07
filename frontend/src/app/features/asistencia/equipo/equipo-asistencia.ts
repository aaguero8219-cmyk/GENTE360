import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AsistenciaApi, EquipoAsistenciaPagina, ResumenAsistencia } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, etiquetaEstado, hoyCR } from '../asistencia-util';

const TAMANO = 20;

/** Fecha yyyy-MM-dd desplazada `dias` (aritmetica en UTC para no depender de la zona del navegador). */
function sumarDias(iso: string, dias: number): string {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + dias);
  return d.toISOString().slice(0, 10);
}

/** Asistencia del equipo (jefatura) o de la institucion (RH): grilla persona x dia del rango y resumen por persona/unidad. */
@Component({
  selector: 'g360-equipo-asistencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './equipo-asistencia.html',
})
export class EquipoAsistenciaComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);
  private peticion = 0;

  private readonly hoy = hoyCR();
  protected readonly desde = signal(sumarDias(this.hoy, -6));
  protected readonly hasta = signal(this.hoy);
  protected readonly unidad = signal('');
  protected readonly pagina = signal(1);

  protected readonly equipo = signal<EquipoAsistenciaPagina | null>(null);
  protected readonly resumen = signal<ResumenAsistencia | null>(null);
  protected readonly cargando = signal(true);
  protected readonly sinPermiso = signal(false);
  protected readonly error = signal('');

  /** Columnas: las fechas del rango, tomadas de la primera persona (todas comparten el rango). */
  protected readonly fechas = computed(() => this.equipo()?.items[0]?.dias.map(d => d.fecha) ?? []);
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => { const e = this.equipo(); return !!e && e.pagina * e.tamano < e.total; });

  protected readonly etiqueta = etiquetaEstado;
  protected readonly clase = claseEstado;
  protected readonly dd = (f: string) => f.slice(8, 10) + '/' + f.slice(5, 7);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Asistencia del equipo']);
    void this.cargar();
  }

  protected consultar(): void {
    if (!this.desde() || !this.hasta()) { this.error.set('Indique el rango de fechas.'); return; }
    if (this.hasta() < this.desde()) { this.error.set('La fecha final no puede ser anterior a la inicial.'); return; }
    this.pagina.set(1);
    void this.cargar();
  }

  protected ir(delta: number): void { this.pagina.update(p => p + delta); void this.cargar(delta); }

  private async cargar(deltaPagina = 0): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    this.error.set('');
    const unidad = Number(this.unidad()) || null;
    try {
      const [e, r] = await Promise.all([
        this.api.equipo(this.desde(), this.hasta(), unidad, this.pagina(), TAMANO),
        this.api.resumen(this.desde(), this.hasta(), unidad),
      ]);
      if (id !== this.peticion) return;
      this.equipo.set(e);
      this.resumen.set(r);
      this.sinPermiso.set(false);
    } catch (e) {
      if (id !== this.peticion) return;
      if (deltaPagina) this.pagina.update(p => p - deltaPagina);
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
      else this.error.set(mensajeAccion(e, 'consultar la asistencia del equipo'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }
}
