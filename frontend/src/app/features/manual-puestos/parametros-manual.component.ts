import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi } from '@core/api/catalogos.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { ManualPuestosApi } from './manual-puestos.service';

const nombreCompleto = (p: Persona) => [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ');

/** Par\u00e1metros del Manual de Puestos (RQ 08-01): persona aprobadora de la instituci\u00f3n. */
@Component({
  selector: 'g360-parametros-manual',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    <div class="ph">
      <div>
        <h1>Par&aacute;metros del Manual de Puestos</h1>
        <div class="sub">Aprobador de las versiones del manual</div>
      </div>
    </div>

    @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div> }
    @if (mensaje()) { <div class="nota n-ok" role="status" style="margin-bottom:14px">{{ mensaje() }}</div> }

    <div class="card card-pad">
      <div class="campo">
        <label>Aprobador del Manual de Puestos</label>
        <div class="row" style="gap:10px;align-items:center">
          <strong>{{ aprobadorActual() }}</strong>
          @if (puedeGestionar()) {
            <button type="button" class="btn btn-sec" name="seleccionar-aprobador" (click)="abrirModal()"><span>Seleccionar colaborador</span></button>
          }
        </div>
        @if (!puedeGestionar()) {
          <div class="nota n-in" style="margin-top:10px">Consulta solamente: asignar el aprobador requiere el permiso &laquo;manual-puestos.gestionar&raquo;.</div>
        }
      </div>
    </div>

    @if (modal()) {
      <div class="card" style="margin-top:16px">
        <div class="card-h"><h3>Seleccione el colaborador aprobador</h3></div>
        <table class="tbl">
          <thead><tr><th></th><th>ID</th><th>Nombre completo</th><th>Puesto</th><th>Unidad</th></tr></thead>
          <tbody>
            @for (p of personas(); track p.id) {
              <tr>
                <td><input type="radio" name="aprobador" [value]="p.id" [checked]="seleccionado() === p.id" (click)="seleccionado.set(p.id)" [attr.aria-label]="'Seleccionar ' + nombre(p)" /></td>
                <td class="mono">{{ p.numeroIdentificacion }}</td>
                <td>{{ nombre(p) }}</td>
                <td>&mdash;</td>
                <td>{{ unidad(p) }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">Sin colaboradores activos.</td></tr>
            }
          </tbody>
        </table>
        <div class="card-pad row" style="gap:10px">
          <button type="button" class="btn" name="guardar" [disabled]="seleccionado() === null || guardando()" (click)="guardar()"><span>Guardar</span></button>
          <button type="button" class="btn btn-sec" name="cancelar" (click)="modal.set(false)"><span>Cancelar</span></button>
        </div>
      </div>
    }
  `,
})
export class ParametrosManualComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly catalogos = inject(CatalogosApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly puedeGestionar = computed(() => this.auth.tienePermiso('manual-puestos.gestionar'));
  protected readonly actual = signal<Persona | null>(null);
  protected readonly personas = signal<Persona[]>([]);
  private readonly unidades = signal<Map<number, string>>(new Map());
  protected readonly modal = signal(false);
  protected readonly seleccionado = signal<number | null>(null);
  protected readonly guardando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly aprobadorActual = computed(() => {
    const p = this.actual();
    return p ? nombreCompleto(p) : 'Sin aprobador asignado';
  });

  protected nombre = nombreCompleto;
  protected unidad(p: Persona): string { return (p.unidadId != null && this.unidades().get(p.unidadId)) || '\u2014'; }

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Manual de puestos', 'Par\u00e1metros']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const p = await this.api.parametros();
      this.actual.set(p.personaAprobadoraId ? await this.personasApi.obtener(p.personaAprobadoraId) : null);
    } catch (e) { this.error.set(mensajeAccion(e, 'ver los par\u00e1metros del manual')); }
  }

  protected async abrirModal(): Promise<void> {
    this.error.set(''); this.mensaje.set('');
    this.seleccionado.set(this.actual()?.id ?? null);
    this.modal.set(true);
    try {
      const [pag, uns] = await Promise.all([this.personasApi.listar({ estado: 'Activo', tamano: 200 }), this.catalogos.unidades()]);
      this.personas.set(pag.items);
      this.unidades.set(new Map(uns.map((u) => [u.id, u.nombre])));
    } catch (e) { this.error.set(mensajeAccion(e, 'ver los colaboradores')); }
  }

  protected async guardar(): Promise<void> {
    const id = this.seleccionado();
    if (id === null || this.guardando() || !this.puedeGestionar()) return;
    this.guardando.set(true); this.error.set('');
    try {
      await this.api.guardarParametros(id);
      this.actual.set(this.personas().find((p) => p.id === id) ?? null);
      this.modal.set(false);
      this.mensaje.set('El aprobador del Manual de Puestos ha sido asignado correctamente.');
    } catch (e) { this.error.set(mensajeAccion(e, 'asignar el aprobador')); }
    finally { this.guardando.set(false); }
  }
}
