import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, RecursoPresentado } from './carrera.service';
import { fechaCR } from './formato';

const hoyIso = (): string => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

/**
 * Recurso en linea contra una denegatoria de carrera (HU-CAR, plazo de 3 dias habiles). La solicitud y el plazo llegan por la notificacion
 * (?solicitud=&plazo=); el servidor es la autoridad: registra el recurso y, si el plazo ya vencio, lo marca extemporaneo (no podra acogerse).
 */
@Component({
  selector: 'g360-recurso-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './recurso-carrera.component.html',
})
export class RecursoCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly solicitud = signal('');
  protected readonly plazo = signal<string | null>(null);
  protected readonly tipo = signal('Revocatoria');
  protected readonly motivo = signal('');
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly presentado = signal<RecursoPresentado | null>(null);
  protected readonly fecha = fechaCR;

  /** El plazo conocido ya paso (comparacion de fechas ISO). */
  protected readonly vencido = computed(() => { const p = this.plazo(); return !!p && hoyIso() > p; });
  protected readonly solicitudId = computed(() => { const n = Number(this.solicitud()); return Number.isInteger(n) && n > 0 ? n : null; });
  protected readonly puedeEnviar = computed(() => this.solicitudId() !== null && this.motivo().trim().length > 0 && !this.enviando());

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi expediente', 'Recurso de carrera profesional']);
    const q = this.ruta.snapshot.queryParamMap;
    this.solicitud.set(q.get('solicitud') ?? '');
    this.plazo.set(q.get('plazo'));
  }

  protected async enviar(): Promise<void> {
    const id = this.solicitudId();
    if (id === null || !this.puedeEnviar()) return;
    this.enviando.set(true);
    this.error.set('');
    try { this.presentado.set(await this.api.presentarRecurso(id, this.tipo(), this.motivo().trim())); }
    catch (e) { this.error.set(mensajeAccion(e, 'presentar el recurso')); } finally { this.enviando.set(false); }
  }
}
