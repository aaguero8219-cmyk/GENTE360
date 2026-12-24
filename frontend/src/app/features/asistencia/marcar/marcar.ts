import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { AsistenciaApi, Marca, OrigenMarca, ResultadoDia, TipoMarca, UbicacionMarca } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { claseEstado, etiquetaEstado, hoyCR } from '../asistencia-util';

/**
 * Marcar entrada/salida. Autocontenido y sin dependencia del cascaron de escritorio (solo AsistenciaApi), de modo que la
 * app movil lo reutilice tal cual: el origen de la marca se recibe como entrada (Web por defecto, Movil en la app).
 */
@Component({
  selector: 'g360-marcar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './marcar.html',
})
export class MarcarComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);

  readonly origen = input<OrigenMarca>('Web');

  protected readonly dia = signal<ResultadoDia | null>(null);
  protected readonly marcas = signal<Marca[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  protected readonly estado = computed(() => (this.dia() ? etiquetaEstado(this.dia()!.estado) : ''));
  protected readonly clase = computed(() => (this.dia() ? claseEstado(this.dia()!.estado) : 'n-in'));

  ngOnInit(): void { void this.cargar(); }

  protected hora(m: Marca): string {
    return new Date(m.momento).toLocaleTimeString('es-CR', { hour: '2-digit', minute: '2-digit', timeZone: 'America/Costa_Rica' });
  }

  protected async marcar(tipo: TipoMarca): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.marcar(tipo, this.origen(), await this.ubicacion());
      this.exito.set(`Marca registrada: ${tipo === 'Entrada' ? 'entrada' : 'salida'}.`);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar la marca'));
      this.enviando.set(false);
    }
  }

  /** Ubicacion opcional: si el usuario la niega o falla, se marca sin ella (sin error). */
  private ubicacion(): Promise<UbicacionMarca | undefined> {
    if (typeof navigator === 'undefined' || !navigator.geolocation) return Promise.resolve(undefined);
    return new Promise(resolve => {
      navigator.geolocation.getCurrentPosition(
        p => resolve({ latitud: p.coords.latitude, longitud: p.coords.longitude, exactitudMetros: Math.round(p.coords.accuracy) }),
        () => resolve(undefined),
        { enableHighAccuracy: true, timeout: 8000, maximumAge: 30000 });
    });
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const hoy = hoyCR();
      const r = await this.api.miAsistencia(hoy, hoy);
      this.dia.set(r.dias[0] ?? null);
      this.marcas.set(r.marcas);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar su asistencia'));
    } finally {
      this.cargando.set(false);
    }
  }
}
