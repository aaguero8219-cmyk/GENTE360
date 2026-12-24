import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  AsistenciaApi, DiaEquipo, EquipoAsistenciaPagina, EquipoPersonaAsistencia, EstadoDia, MarcaEquipo, ResumenAsistencia, UbicacionDia,
} from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, etiquetaEstado, hhmm, hoyCR } from '../asistencia-util';

const TAMANO = 20;
const MAX_COLUMNAS = 31;

/** Estados de la leyenda de colores, en el orden en que se explican a la persona usuaria. */
const ESTADOS_LEYENDA: EstadoDia[] = [
  'Completo', 'Tardia', 'SalidaTemprana', 'TardiaYSalidaTemprana', 'MarcaIncompleta',
  'AusenteJustificado', 'AusenteInjustificado', 'EnCurso', 'NoLaborable', 'Feriado',
];

const DIAS_CORTO = ['Dom', 'Lun', 'Mar', 'Mi\u00e9', 'Jue', 'Vie', 'S\u00e1b'];
const DIAS_LARGO = ['domingo', 'lunes', 'martes', 'mi\u00e9rcoles', 'jueves', 'viernes', 's\u00e1bado'];
const UBICACION: Record<UbicacionDia, string> = {
  Dentro: 'Dentro del sitio de trabajo', Fuera: 'Fuera del sitio de trabajo', Sin: 'Sin dato de ubicaci\u00f3n',
};

/** Fecha yyyy-MM-dd desplazada `dias` (aritmetica en UTC para no depender de la zona del navegador). */
function sumarDias(iso: string, dias: number): string {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + dias);
  return d.toISOString().slice(0, 10);
}

/** Dia de la semana (0 = domingo) de una fecha yyyy-MM-dd, sin depender de la zona del navegador. */
const diaDeSemana = (iso: string): number => new Date(`${iso}T00:00:00Z`).getUTCDay();

/** Dia seleccionado para el detalle (drill-down). */
interface DetalleDia { persona: EquipoPersonaAsistencia; dia: DiaEquipo }

/**
 * Asistencia del equipo (jefatura) o de la institucion (RH): grilla persona x dia del rango con dia de la semana, leyenda de
 * colores, totales por persona y detalle del dia (marcas, ubicacion, estado y justificacion) al pulsar una celda.
 */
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
  /** Rango efectivamente consultado (las columnas no cambian hasta que llega la respuesta). */
  private readonly rango = signal<{ desde: string; hasta: string }>({ desde: this.desde(), hasta: this.hasta() });

  protected readonly equipo = signal<EquipoAsistenciaPagina | null>(null);
  protected readonly resumen = signal<ResumenAsistencia | null>(null);
  protected readonly cargando = signal(true);
  protected readonly sinPermiso = signal(false);
  protected readonly error = signal('');
  protected readonly detalle = signal<DetalleDia | null>(null);

  /** Columnas: todas las fechas del rango consultado (los dias sin snapshot se muestran vacios). */
  protected readonly fechas = computed(() => {
    const { desde, hasta } = this.rango();
    const r: string[] = [];
    for (let f = desde; f <= hasta && r.length < MAX_COLUMNAS; f = sumarDias(f, 1)) r.push(f);
    return r;
  });
  protected readonly hayAnterior = computed(() => this.pagina() > 1);
  protected readonly haySiguiente = computed(() => { const e = this.equipo(); return !!e && e.pagina * e.tamano < e.total; });
  protected readonly sinPersonas = computed(() => (this.equipo()?.items.length ?? 0) === 0);
  /** Hay personas pero ninguna tiene una sola jornada procesada en el rango: estado vacio guia. */
  protected readonly sinJornadas = computed(() => {
    const items = this.equipo()?.items ?? [];
    return items.length > 0 && items.every(p => p.dias.length === 0);
  });

  protected readonly leyenda = ESTADOS_LEYENDA;
  protected readonly etiqueta = etiquetaEstado;
  protected readonly clase = claseEstado;
  protected readonly hora = hhmm;
  protected readonly dd = (f: string) => f.slice(8, 10) + '/' + f.slice(5, 7);
  protected readonly diaCorto = (f: string) => DIAS_CORTO[diaDeSemana(f)];
  protected readonly diaLargo = (f: string) => DIAS_LARGO[diaDeSemana(f)];
  protected readonly textoUbicacion = (u: UbicacionDia) => UBICACION[u];
  protected readonly esFinDeSemana = (f: string) => [0, 6].includes(diaDeSemana(f));

  /** El dia de la persona en esa fecha, o undefined si no tiene snapshot (dia no procesado o fuera de jornada). */
  protected celda(p: EquipoPersonaAsistencia, fecha: string): DiaEquipo | undefined {
    return p.dias.find(d => d.fecha === fecha);
  }

  /** Hora local de Costa Rica (HH:mm) de una marca. */
  protected horaMarca(m: MarcaEquipo): string {
    return new Date(m.momento).toLocaleTimeString('es-CR', { timeZone: 'America/Costa_Rica', hour: '2-digit', minute: '2-digit', hour12: false });
  }

  protected abrirDetalle(persona: EquipoPersonaAsistencia, dia: DiaEquipo): void { this.detalle.set({ persona, dia }); }
  protected cerrarDetalle(): void { this.detalle.set(null); }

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
    const rango = { desde: this.desde(), hasta: this.hasta() };
    try {
      const [e, r] = await Promise.all([
        this.api.equipo(rango.desde, rango.hasta, unidad, this.pagina(), TAMANO),
        this.api.resumen(rango.desde, rango.hasta, unidad),
      ]);
      if (id !== this.peticion) return;
      this.equipo.set(e);
      this.resumen.set(r);
      this.rango.set(rango);
      this.detalle.set(null);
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
