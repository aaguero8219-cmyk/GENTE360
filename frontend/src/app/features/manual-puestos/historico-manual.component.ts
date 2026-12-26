import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { DetalleHistorial, ManualPuestosApi, VersionHistorial } from './manual-puestos.service';

/** Ver hist\u00f3ricos del Manual de Puestos (RQ 08-08): versiones de una clase, detalle de cambios y PDF. */
@Component({
  selector: 'g360-historico-manual',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, DatePipe],
  template: `
    @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div> }

    <div class="row" style="gap:10px;align-items:flex-end;margin-bottom:12px">
      <div class="campo" style="max-width:320px">
        <label for="hm-q">Filtro</label>
        <input class="inp" id="hm-q" type="text" [ngModel]="q()" (ngModelChange)="q.set($event)" />
      </div>
      <button type="button" class="btn" name="filtrar" (click)="cargar()"><span>Filtrar</span></button>
    </div>

    <div class="card">
      <table class="tbl">
        <thead><tr><th>N&uacute;mero</th><th>Modificado</th><th>Modificado por</th><th>Acci&oacute;n</th><th>Acciones</th></tr></thead>
        <tbody>
          @for (v of versiones(); track v.id) {
            <tr>
              <td class="mono">v{{ v.numero }}</td>
              <td>{{ v.fecha | date: 'dd/MM/yyyy HH:mm' }}</td>
              <td>{{ v.usuario }}</td>
              <td>{{ v.accion }}</td>
              <td>
                <span class="row" style="gap:6px">
                  <button type="button" class="btn btn-sec" name="ver-detalle" (click)="verDetalle(v)"><span>Ver</span></button>
                  <button type="button" class="btn btn-sec" name="pdf" (click)="descargar(v)"><span>Descargar PDF</span></button>
                </span>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="5" class="muted">@if (cargando()) { Cargando&hellip; } @else { Sin versiones hist&oacute;ricas. }</td></tr>
          }
        </tbody>
      </table>
    </div>

    @if (detalle(); as d) {
      <div class="card" style="margin-top:16px">
        <div class="card-h"><h3>Cambios de v{{ d.numero }}</h3></div>
        <table class="tbl">
          <thead><tr><th>Campo</th><th>Valor anterior</th><th>Valor nuevo</th></tr></thead>
          <tbody>
            @for (c of d.cambios; track c.campo) {
              <tr><td>{{ c.campo }}</td><td>{{ c.valorAnterior ?? '\u2014' }}</td><td>{{ c.valorNuevo ?? '\u2014' }}</td></tr>
            } @empty {
              <tr><td colspan="3" class="muted">Sin cambios registrados.</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class HistoricoManualComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  readonly claseId = input.required<number>();
  readonly codigoClase = input<string>('');

  protected readonly versiones = signal<VersionHistorial[]>([]);
  protected readonly detalle = signal<DetalleHistorial | null>(null);
  protected readonly q = signal('');
  protected readonly cargando = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void { void this.cargar(); }

  protected async cargar(): Promise<void> {
    this.cargando.set(true); this.error.set(''); this.detalle.set(null);
    try { this.versiones.set((await this.api.historial(this.claseId(), this.q().trim() || undefined)).items); }
    catch (e) { this.error.set(mensajeAccion(e, 'ver los hist\u00f3ricos del manual')); }
    finally { this.cargando.set(false); }
  }

  protected async verDetalle(v: VersionHistorial): Promise<void> {
    this.error.set('');
    try { this.detalle.set(await this.api.detalleHistorial(v.numero, this.claseId())); }
    catch (e) { this.error.set(mensajeAccion(e, 'ver el detalle de la versi\u00f3n')); }
  }

  protected async descargar(v: VersionHistorial): Promise<void> {
    this.error.set('');
    try { await this.api.descargarPdfHistorial(v.numero, this.claseId(), this.codigoClase()); }
    catch (e) { this.error.set(mensajeAccion(e, 'descargar el PDF de la versi\u00f3n')); }
  }
}
