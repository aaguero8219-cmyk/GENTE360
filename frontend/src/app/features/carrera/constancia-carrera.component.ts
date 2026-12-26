import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { AutoservicioApi } from '@core/api/autoservicio.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, LineaTiempo } from './carrera.service';
import { fechaCR, numeroCR } from './formato';

interface Emitida { id: number; numero: string; codigo: string }

/** Constancia de puntos de carrera (HU-CAR-28): vista previa separada pre/post Ley 9635, emision y codigo de verificacion publica. Sin montos. */
@Component({
  selector: 'g360-constancia-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './constancia-carrera.component.html',
})
export class ConstanciaCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly auto = inject(AutoservicioApi);
  private readonly shell = inject(ShellService);

  protected readonly lineas = signal<LineaTiempo[]>([]);
  protected readonly corte = signal('2018-12-04');
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly emitiendo = signal(false);
  protected readonly error = signal('');
  protected readonly emitida = signal<Emitida | null>(null);
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;

  /** Como la constancia del servidor: sin anulados; Rige anterior al corte = pre, igual o posterior = post. */
  private readonly validas = computed(() => this.lineas().filter((l) => l.estado !== 'Anulado'));
  protected readonly pre = computed(() => this.bloque(this.validas().filter((l) => l.rige < this.corte())));
  protected readonly post = computed(() => this.bloque(this.validas().filter((l) => l.rige >= this.corte())));
  protected readonly urlVerificacion = computed(() => { const e = this.emitida(); return e ? `/verificar/${encodeURIComponent(e.codigo)}` : ''; });

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi expediente', 'Constancia de carrera profesional']);
    void this.cargar();
  }

  private bloque(lineas: LineaTiempo[]) { return { lineas, total: lineas.reduce((s, l) => s + l.puntos, 0) }; }

  private async cargar(): Promise<void> {
    try {
      const [mi, p] = await Promise.all([this.api.miCarrera(), this.api.parametros().catch(() => null)]);
      this.lineas.set(mi.lineaTiempo);
      if (p?.fechaCorteLey9635) this.corte.set(p.fechaCorteLey9635.slice(0, 10));
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar su carrera profesional'));
    } finally { this.cargando.set(false); }
  }

  protected async emitir(): Promise<void> {
    if (this.emitiendo()) return;
    this.emitiendo.set(true);
    this.error.set('');
    try { const r = await this.auto.emitirConstancia('CarreraProfesional'); this.emitida.set({ id: r.id, numero: r.numero, codigo: r.codigo }); }
    catch (e) { this.error.set(mensajeAccion(e, 'emitir la constancia')); } finally { this.emitiendo.set(false); }
  }

  protected descargar(): void {
    const e = this.emitida();
    if (e) void this.auto.descargarConstancia(e.id, e.numero + '.pdf').catch((err) => this.error.set(mensajeAccion(err, 'descargar la constancia')));
  }
}
