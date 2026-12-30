import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EventoResolucion, ManualPuestosApi, PlusRef } from './manual-puestos.service';
import { ModalFocoDirective } from './modal-foco.directive';
import { mensajeEstructura } from './mensaje-estructura';

interface CambioPlan { plusId: number; codigo: string; nombre: string; asignar: boolean }

/** Resolucion legal de un puesto: modo "editar" (marcar pluses, observacion por cada cambio, un solo PUT) o "historial". */
@Component({
  selector: 'g360-resolucion-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ModalFocoDirective],
  template: `
    <div class="mp-fondo" g360ModalFoco (keydown.escape)="cerrar.emit()">
      <div class="mp-caja" role="dialog" aria-modal="true" aria-labelledby="res-titulo">
        <h3 id="res-titulo">{{ modo() === 'editar' ? 'Resoluci\u00f3n legal' : 'Historial de resoluciones' }} &middot; {{ puesto() }}</h3>
        @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:12px">{{ error() }}</div> }
        @if (cargando()) { <div class="muted" role="status">Cargando&hellip;</div> }
        @else if (modo() === 'historial') {
          @if (historial().length === 0) { <div class="muted">Este puesto no tiene movimientos de pluses.</div> }
          @else {
            <table class="tbl">
              <thead><tr><th>Plus</th><th>Acci&oacute;n</th><th>Fecha</th><th>Usuario</th><th>Observaci&oacute;n</th></tr></thead>
              <tbody>
                @for (h of historial(); track $index) {
                  <tr><td>{{ h.codigo }} &middot; {{ h.nombre }}</td><td>{{ h.accion === 'retirado' ? 'Retirado' : 'Asignado' }}</td><td>{{ h.fecha.slice(0, 10) }}</td><td>{{ h.usuarioId ?? '' }}</td><td>{{ h.observacion ?? '' }}</td></tr>
                }
              </tbody>
            </table>
          }
        } @else if (!confirmando()) {
          <p class="muted">Marque los pluses que aplican al puesto; desmarque los que deben retirarse.</p>
          @for (p of opciones(); track p.plusId) {
            <div class="campo">
              <label><input type="checkbox" [id]="'plus-' + p.plusId" [checked]="marcados().includes(p.plusId)" (change)="alternar(p.plusId)"> {{ p.codigo }} &middot; {{ p.nombre }}</label>
            </div>
          }
          @if (opciones().length === 0) { <div class="muted">No hay pluses disponibles.</div> }
        } @else {
          <p class="muted">Indique la observaci&oacute;n de cada cambio.</p>
          @for (c of cambios(); track c.plusId) {
            <div class="campo">
              <label [for]="'obs-' + c.plusId">{{ c.asignar ? 'Asignar' : 'Quitar' }} {{ c.codigo }} &middot; {{ c.nombre }}</label>
              <input class="inp" [id]="'obs-' + c.plusId" maxlength="1000" [ngModel]="obs()[c.plusId] ?? ''" (ngModelChange)="poner(c.plusId, $event)" [name]="'obs' + c.plusId">
            </div>
          }
        }
        <div class="mp-acc">
          @if (modo() === 'editar' && !cargando()) {
            @if (!confirmando()) {
              <button type="button" class="btn btn-sec" (click)="cerrar.emit()"><span>Cancelar</span></button>
              <button type="button" class="btn" (click)="continuar()"><span>Continuar</span></button>
            } @else {
              <button type="button" class="btn btn-sec" (click)="confirmando.set(false)"><span>Atr&aacute;s</span></button>
              <button type="button" class="btn" [disabled]="enviando()" (click)="confirmar()"><span>Confirmar</span></button>
            }
          } @else {
            <button type="button" class="btn btn-sec" (click)="cerrar.emit()"><span>Cerrar</span></button>
          }
        </div>
      </div>
    </div>
  `,
})
export class ResolucionModalComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  readonly plazaId = input.required<number>();
  readonly puesto = input.required<string>();
  readonly modo = input<'editar' | 'historial'>('editar');
  readonly cerrar = output<void>();
  readonly guardado = output<void>();

  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly confirmando = signal(false);
  protected readonly error = signal('');
  protected readonly historial = signal<EventoResolucion[]>([]);
  protected readonly opciones = signal<PlusRef[]>([]);
  private readonly vigentes = signal<number[]>([]);
  protected readonly marcados = signal<number[]>([]);
  protected readonly obs = signal<Record<number, string>>({});

  /** Diferencia entre lo vigente y lo marcado: lo marcado nuevo se asigna, lo desmarcado vigente se quita. */
  protected readonly cambios = computed<CambioPlan[]>(() =>
    this.opciones().flatMap((p) => {
      const vig = this.vigentes().includes(p.plusId);
      const mar = this.marcados().includes(p.plusId);
      return vig === mar ? [] : [{ plusId: p.plusId, codigo: p.codigo, nombre: p.nombre, asignar: mar }];
    }));

  ngOnInit(): void {
    this.api.resoluciones(this.plazaId()).then(
      (r) => {
        this.historial.set(r.historial);
        this.opciones.set([...r.vigentes.map((v) => ({ plusId: v.plusId, codigo: v.codigo, nombre: v.nombre })), ...r.disponibles]);
        this.vigentes.set(r.vigentes.map((v) => v.plusId));
        this.marcados.set(r.vigentes.map((v) => v.plusId));
        this.cargando.set(false);
      },
      (e) => { this.error.set(mensajeEstructura(e, 'ver la resoluci\u00f3n legal')); this.cargando.set(false); },
    );
  }

  protected alternar(id: number): void {
    this.marcados.update((m) => (m.includes(id) ? m.filter((x) => x !== id) : [...m, id]));
  }
  protected poner(id: number, v: string): void { this.obs.update((o) => ({ ...o, [id]: v })); }

  protected continuar(): void {
    this.error.set('');
    if (this.cambios().length === 0) { this.error.set('No hay cambios que guardar.'); return; }
    this.confirmando.set(true);
  }

  protected async confirmar(): Promise<void> {
    if (this.enviando()) return;
    const faltan = this.cambios().some((c) => !(this.obs()[c.plusId] ?? '').trim());
    if (faltan) { this.error.set('Cada cambio requiere una observaci\u00f3n.'); return; }
    const arma = (asignar: boolean) => this.cambios().filter((c) => c.asignar === asignar).map((c) => ({ plusId: c.plusId, observacion: this.obs()[c.plusId].trim() }));
    this.enviando.set(true);
    this.error.set('');
    try {
      await this.api.guardarResoluciones(this.plazaId(), { asignar: arma(true), quitar: arma(false) });
      this.guardado.emit();
    } catch (e) {
      this.error.set(mensajeEstructura(e, 'guardar la resoluci\u00f3n legal'));
    } finally {
      this.enviando.set(false);
    }
  }
}
