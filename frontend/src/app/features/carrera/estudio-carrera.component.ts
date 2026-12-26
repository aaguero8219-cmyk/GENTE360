import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, Estudio, FilaBandeja, ItemEstudio, Juicio } from './carrera.service';
import { colonesCR, fechaCR, numeroCR } from './formato';
import { ResolucionCarreraComponent } from './resolucion-carrera.component';

interface Captura { afin: boolean | null; fundamento: string }

/** Bandeja y estudio de solicitudes de carrera (carrera.gestionar): semaforo por requisito, fundamento de afinidad, calculo, devolucion y resolucion. */
@Component({
  selector: 'g360-estudio-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ResolucionCarreraComponent],
  templateUrl: './estudio-carrera.component.html',
  styleUrl: './estudio-carrera.component.scss',
})
export class EstudioCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly filas = signal<FilaBandeja[]>([]);
  protected readonly estudio = signal<Estudio | null>(null);
  protected readonly capturas = signal<Record<string, Captura>>({});
  protected readonly cargando = signal(true);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly motivoDevolucion = signal('');
  protected readonly plazoDias = signal<number | null>(null);
  protected readonly mensaje = signal('');
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;
  protected readonly colones = colonesCR;

  /** Juicios de afinidad capturados (solo los que el analista toco). */
  protected readonly juicios = computed<Juicio[]>(() => Object.entries(this.capturas())
    .filter(([, c]) => c.afin !== null || c.fundamento.trim() !== '')
    .map(([k, c]) => { const [tipo, id] = k.split('-'); return { tipo, id: Number(id), afin: c.afin, fundamento: c.fundamento.trim() || null }; }));

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Solicitudes de carrera']);
    void this.cargarBandeja();
  }

  protected clave(i: ItemEstudio): string { return `${i.atestadoTipo}-${i.atestadoId}`; }
  protected captura(i: ItemEstudio): Captura { return this.capturas()[this.clave(i)] ?? { afin: null, fundamento: '' }; }
  protected cambiar(i: ItemEstudio, parcial: Partial<Captura>): void {
    this.capturas.update((c) => ({ ...c, [this.clave(i)]: { ...this.captura(i), ...parcial } }));
  }

  private async cargarBandeja(): Promise<void> {
    this.cargando.set(true);
    try { this.filas.set(await this.api.bandeja()); } catch (e) { this.error.set(mensajeAccion(e, 'consultar las solicitudes')); } finally { this.cargando.set(false); }
  }

  protected async estudiar(id: number): Promise<void> {
    await this.correr(async () => { this.capturas.set({}); this.estudio.set(await this.api.estudio(id)); }, 'consultar el estudio');
  }

  protected async calcular(): Promise<void> {
    const e = this.estudio();
    if (!e) return;
    await this.correr(async () => this.estudio.set(await this.api.calcular(e.solicitudId, { juicios: this.juicios(), requisitoAMano: null })), 'calcular el estudio');
  }

  protected async devolver(): Promise<void> {
    const e = this.estudio();
    const m = this.motivoDevolucion().trim();
    if (!e || !m) return;
    await this.correr(async () => {
      const r = await this.api.devolver(e.solicitudId, m, this.plazoDias());
      this.mensaje.set(`Solicitud devuelta al solicitante. Plazo para subsanar: ${fechaCR(r.plazo)}.`);
      this.estudio.set(null);
      await this.cargarBandeja();
    }, 'devolver la solicitud');
  }

  protected async tras(): Promise<void> {
    const e = this.estudio();
    await this.cargarBandeja();
    if (e) await this.estudiar(e.solicitudId);
  }

  protected volver(): void { this.estudio.set(null); this.mensaje.set(''); }

  private async correr(f: () => Promise<void>, verbo: string): Promise<void> {
    this.error.set('');
    this.ocupado.set(true);
    try { await f(); } catch (e) { this.error.set(mensajeAccion(e, verbo)); } finally { this.ocupado.set(false); }
  }
}
