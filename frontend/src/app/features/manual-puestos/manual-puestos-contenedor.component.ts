import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClaseClasificacion, ClasificacionApi } from '@core/api/clasificacion.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { EstructuraClaseComponent } from './estructura-clase.component';
import { EstructuraOrganizacionalComponent } from './estructura-organizacional';
import { HistoricoManualComponent } from './historico-manual.component';
import { EstructuraSalarialLegalComponent } from './estructura-salarial-legal';
import { PuestosEspecificosComponent } from './puestos-especificos';

interface Pestana { id: string; texto: string; activa: boolean }

/** Manual de Puestos: contenedor con la clase elegida y 5 pestanas, todas activas. */
@Component({
  selector: 'g360-manual-puestos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, EstructuraClaseComponent, EstructuraOrganizacionalComponent, EstructuraSalarialLegalComponent, PuestosEspecificosComponent, HistoricoManualComponent],
  template: `
    <div class="ph">
      <div>
        <h1>Manual de Puestos</h1>
        <div class="sub">Descripci&oacute;n de las clases de puesto de la instituci&oacute;n</div>
      </div>
    </div>

    @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div> }

    <div class="campo" style="max-width:520px;margin-bottom:16px">
      <label for="mp-clase">Clase de puesto</label>
      <select class="inp" id="mp-clase" [ngModel]="claseId()" (ngModelChange)="claseId.set($event)">
        <option value="">&mdash; Seleccione una clase &mdash;</option>
        @for (c of clases(); track c.id) { <option [value]="c.id">{{ c.codigo }} &middot; {{ c.nombre }}</option> }
      </select>
    </div>

    <div class="tabs" role="tablist">
      @for (p of pestanas; track p.id) {
        <button type="button" class="tab" role="tab" [class.on]="pestana() === p.id" [attr.aria-selected]="pestana() === p.id"
                [disabled]="!p.activa" [attr.title]="p.activa ? null : 'Pr\u00f3ximamente'" (click)="pestana.set(p.id)">
          <span>{{ p.texto }}</span>@if (!p.activa) { <span class="tag"> pr&oacute;ximamente</span> }
        </button>
      }
    </div>

    @if (claseId()) {
      @if (pestana() === 'estructura') { <g360-estructura-clase [claseId]="+claseId()" /> }
      @else if (pestana() === 'organizacional') { <g360-estructura-organizacional [claseId]="+claseId()" /> }
      @else if (pestana() === 'salarial') { <g360-estructura-salarial-legal [claseId]="+claseId()" /> }
      @else if (pestana() === 'especificos') { <g360-puestos-especificos [claseId]="+claseId()" /> }
      @else if (pestana() === 'historicos') { <g360-historico-manual [claseId]="+claseId()" [codigoClase]="codigoClase()" /> }
    } @else {
      <div class="muted">Seleccione una clase de puesto para ver o editar su descripci&oacute;n.</div>
    }
  `,
})
export class ManualPuestosContenedorComponent implements OnInit {
  private readonly clasifApi = inject(ClasificacionApi);
  private readonly shell = inject(ShellService);

  protected readonly pestanas: Pestana[] = [
    { id: 'estructura', texto: 'Estructura de la clase del puesto', activa: true },
    { id: 'organizacional', texto: 'Estructura organizacional', activa: true },
    { id: 'salarial', texto: 'Estructura salarial legal', activa: true },
    { id: 'especificos', texto: 'Puestos espec\u00edficos', activa: true },
    { id: 'historicos', texto: 'Ver hist\u00f3ricos', activa: true },
  ];
  protected readonly pestana = signal('estructura');
  protected readonly clases = signal<ClaseClasificacion[]>([]);
  protected readonly claseId = signal('');
  protected readonly error = signal('');
  protected readonly codigoClase = computed(() => this.clases().find((c) => String(c.id) === String(this.claseId()))?.codigo ?? '');

  ngOnInit(): void {
    this.shell.migas.set(['Talento humano', 'Manual de Puestos']);
    void this.clasifApi.clases().then(
      (c) => this.clases.set(c.filter((x) => x.activo)),
      (e) => this.error.set(mensajeAccion(e, 'ver las clases de puesto')),
    );
  }
}
