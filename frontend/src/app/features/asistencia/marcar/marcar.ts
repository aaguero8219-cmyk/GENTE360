import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, input, signal } from '@angular/core';
import { AsistenciaApi, Marca, OrigenMarca, ResultadoDia, TipoMarca, UbicacionMarca } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { claseEstado, etiquetaEstado, hhmm, hoyCR } from '../asistencia-util';

/**
 * Marcar entrada/salida. Autocontenido y sin dependencia del cascaron de escritorio (solo AsistenciaApi), de modo que la
 * app movil lo reutilice tal cual: el origen de la marca se recibe como entrada (Web por defecto, Movil en la app).
 */
@Component({
  selector: 'g360-marcar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './marcar.html',
  styleUrl: './marcar.scss',
})
export class MarcarComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly destroyRef = inject(DestroyRef);

  readonly origen = input<OrigenMarca>('Web');
  /** Tope de espera de la ubicacion: si el navegador no responde (p. ej. permiso sin contestar) se marca sin ella. */
  readonly tiempoUbicacionMs = input(10000);

  protected readonly dia = signal<ResultadoDia | null>(null);
  protected readonly marcas = signal<Marca[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly ahora = signal(new Date());
  private readonly ubicacionMarca = signal<boolean | null | undefined>(undefined);

  protected readonly reloj = computed(() => this.ahora().toLocaleTimeString('es-CR', { hour12: false, timeZone: 'America/Costa_Rica' }));
  protected readonly fechaLarga = computed(() => this.ahora().toLocaleDateString('es-CR',
    { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric', timeZone: 'America/Costa_Rica' }));
  protected readonly estado = computed(() => (this.dia() ? etiquetaEstado(this.dia()!.estado) : ''));
  protected readonly clase = computed(() => (this.dia() ? claseEstado(this.dia()!.estado) : 'n-in'));
  protected readonly horario = computed(() => {
    const d = this.dia();
    return d?.entradaEsperada && d.salidaEsperada ? `${hhmm(d.entradaEsperada)} - ${hhmm(d.salidaEsperada)}` : '';
  });
  protected readonly tolerancia = computed(() => {
    const d = this.dia();
    const e = d?.toleranciaEntradaMinutos, s = d?.toleranciaSalidaMinutos;
    if (e == null && s == null) return '';
    return e === s || s == null ? `${e} min` : e == null ? `${s} min` : `entrada ${e} min, salida ${s} min`;
  });
  /** Marcas confirmadas por el servidor en esta sesion: mantienen el boton bloqueado aunque falle la recarga posterior. */
  private readonly recienMarcadas = signal<TipoMarca[]>([]);
  protected readonly entradaMarcada = computed(() => this.recienMarcadas().includes('Entrada') || this.marcas().some(m => m.tipo === 'Entrada'));
  protected readonly salidaMarcada = computed(() => this.recienMarcadas().includes('Salida') || this.marcas().some(m => m.tipo === 'Salida'));
  protected readonly puedeEntrada = computed(() => !this.sinPersona() && !this.enviando() && !this.entradaMarcada());
  protected readonly puedeSalida = computed(() => !this.sinPersona() && !this.enviando() && !this.salidaMarcada());
  /** Resultado de la geocerca de la ultima marca del dia: dentro / fuera / sin ubicacion. */
  protected readonly ubicacion = computed(() => {
    const v = this.ubicacionMarca();
    if (v === true) return { clase: 'dentro', texto: 'Ubicaci\u00f3n: dentro del sitio de trabajo' };
    if (v === false) return { clase: 'fuera', texto: 'Ubicaci\u00f3n: fuera del sitio de trabajo' };
    return { clase: 'sin', texto: 'Sin ubicaci\u00f3n registrada' };
  });

  ngOnInit(): void {
    const t = setInterval(() => this.ahora.set(new Date()), 1000);
    this.destroyRef.onDestroy(() => clearInterval(t));
    void this.cargar();
  }

  protected hora(m: Marca): string {
    return new Date(m.momento).toLocaleTimeString('es-CR', { hour: '2-digit', minute: '2-digit', timeZone: 'America/Costa_Rica' });
  }

  protected async marcar(tipo: TipoMarca): Promise<void> {
    if (this.enviando() || this.sinPersona()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const m = await this.api.marcar(tipo, this.origen(), await this.obtenerUbicacion());
      this.ubicacionMarca.set(m?.dentroDelSitio);
      this.recienMarcadas.update(l => [...l, tipo]);
      this.exito.set(`Marca registrada: ${tipo === 'Entrada' ? 'entrada' : 'salida'}.`);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar la marca'));
      this.enviando.set(false);
    }
  }

  /** Ubicacion opcional y acotada en el tiempo: si se niega, falla o no responde, se marca sin ella (sin error). */
  private async obtenerUbicacion(): Promise<UbicacionMarca | undefined> {
    if (typeof navigator === 'undefined' || !navigator.geolocation) return undefined;
    let temporizador: ReturnType<typeof setTimeout> | undefined;
    const lectura = new Promise<UbicacionMarca | undefined>(resolve => {
      navigator.geolocation.getCurrentPosition(
        p => resolve({ latitud: p.coords.latitude, longitud: p.coords.longitude, exactitudMetros: Math.round(p.coords.accuracy) }),
        () => resolve(undefined),
        { enableHighAccuracy: true, timeout: 8000, maximumAge: 30000 });
    });
    const limite = new Promise<undefined>(resolve => { temporizador = setTimeout(() => resolve(undefined), this.tiempoUbicacionMs()); });
    try { return await Promise.race([lectura, limite]); } finally { clearTimeout(temporizador); }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const hoy = hoyCR();
      const r = await this.api.miAsistencia(hoy, hoy);
      this.dia.set(r.dias[0] ?? null);
      this.marcas.set(r.marcas);
      this.sinPersona.set(false);
      this.ubicacionMarca.set(r.marcas.length ? r.marcas[r.marcas.length - 1].dentroDelSitio : undefined);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar su asistencia'));
    } finally {
      this.cargando.set(false);
    }
  }
}
