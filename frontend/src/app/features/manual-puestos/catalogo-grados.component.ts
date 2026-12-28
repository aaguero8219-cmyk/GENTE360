import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { GradoAcademico, ManualPuestosApi } from './manual-puestos.service';

/** Mantenimiento del cat\u00e1logo de grados acad\u00e9micos de la instituci\u00f3n (RQ 08-02). La baja es l\u00f3gica (Activo). */
@Component({
  selector: 'g360-catalogo-grados',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    <div class="ph">
      <div>
        <h1>Grados acad&eacute;micos</h1>
        <div class="sub">Cat&aacute;logo de la instituci&oacute;n; de &eacute;l se deriva la categor&iacute;a del puesto</div>
      </div>
      @if (puedeEditar()) {
        <button type="button" class="btn" name="nuevo" (click)="nuevo()"><span>Nuevo grado</span></button>
      }
    </div>

    @if (error()) { <div class="nota n-er" role="alert" style="margin-bottom:14px">{{ error() }}</div> }
    @if (mensaje()) { <div class="nota n-ok" role="status" style="margin-bottom:14px">{{ mensaje() }}</div> }
    @if (!puedeEditar()) {
      <div class="nota n-in" style="margin-bottom:14px">Consulta solamente: editar el cat&aacute;logo requiere el permiso &laquo;catalogos.editar&raquo;.</div>
    }

    @if (formAbierto()) {
      <div class="card card-pad" style="margin-bottom:16px">
        <div class="campo">
          <label for="gr-nombre">Nombre</label>
          <input class="inp" id="gr-nombre" name="nombre" maxlength="200" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" />
        </div>
        <div class="campo">
          <label for="gr-tipo">Tipo de categor&iacute;a</label>
          <select class="inp" id="gr-tipo" name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)">
            <option value="">&mdash; Seleccione &mdash;</option>
            <option value="Profesional">Profesional</option>
            <option value="NoProfesional">No profesional</option>
          </select>
        </div>
        <div class="row" style="gap:10px">
          <button type="button" class="btn" name="guardar" [disabled]="!valido() || guardando()" (click)="guardar()"><span>Guardar</span></button>
          <button type="button" class="btn btn-sec" name="cancelar" (click)="formAbierto.set(false)"><span>Cancelar</span></button>
        </div>
      </div>
    }

    <div class="card">
      <table class="tbl">
        <thead><tr><th>Nombre</th><th>Tipo de categor&iacute;a</th><th>Estado</th>@if (puedeEditar()) { <th></th> }</tr></thead>
        <tbody>
          @for (g of grados(); track g.id) {
            <tr>
              <td>{{ g.nombre }}</td>
              <td>{{ g.tipoCategoria === 'Profesional' ? 'Profesional' : 'No profesional' }}</td>
              <td>{{ g.activo ? 'Activo' : 'Inactivo' }}</td>
              @if (puedeEditar()) {
                <td class="row" style="gap:8px">
                  <button type="button" class="btn btn-sec" [attr.name]="'editar-' + g.id" (click)="editar(g)"><span>Editar</span></button>
                  @if (g.activo) {
                    <button type="button" class="btn btn-sec" [attr.name]="'inactivar-' + g.id" (click)="cambiarEstado(g, false)"><span>Inactivar</span></button>
                  } @else {
                    <button type="button" class="btn btn-sec" [attr.name]="'activar-' + g.id" (click)="cambiarEstado(g, true)"><span>Activar</span></button>
                  }
                </td>
              }
            </tr>
          } @empty {
            <tr><td [attr.colspan]="puedeEditar() ? 4 : 3" class="muted">Sin grados acad&eacute;micos registrados.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class CatalogoGradosComponent implements OnInit {
  private readonly api = inject(ManualPuestosApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly puedeEditar = computed(() => this.auth.tienePermiso('catalogos.editar'));
  protected readonly grados = signal<GradoAcademico[]>([]);
  protected readonly formAbierto = signal(false);
  protected readonly editando = signal<GradoAcademico | null>(null);
  protected readonly nombre = signal('');
  protected readonly tipo = signal('');
  protected readonly guardando = signal(false);
  protected readonly error = signal('');
  protected readonly mensaje = signal('');
  protected readonly valido = computed(() => this.nombre().trim().length > 0 && this.tipo() !== '');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Manual de puestos', 'Grados acad\u00e9micos']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try { this.grados.set(await this.api.grados()); }
    catch (e) { this.error.set(mensajeAccion(e, 'ver los grados acad\u00e9micos')); }
  }

  protected nuevo(): void {
    this.error.set(''); this.mensaje.set('');
    this.editando.set(null); this.nombre.set(''); this.tipo.set(''); this.formAbierto.set(true);
  }

  protected editar(g: GradoAcademico): void {
    this.error.set(''); this.mensaje.set('');
    this.editando.set(g); this.nombre.set(g.nombre); this.tipo.set(g.tipoCategoria); this.formAbierto.set(true);
  }

  protected async guardar(): Promise<void> {
    if (!this.valido() || this.guardando() || !this.puedeEditar()) return;
    this.guardando.set(true); this.error.set('');
    const ed = this.editando();
    const cuerpo = { nombre: this.nombre().trim(), tipoCategoria: this.tipo(), activo: ed ? ed.activo : true };
    try {
      if (ed) await this.api.actualizarGrado(ed.id, cuerpo); else await this.api.crearGrado(cuerpo);
      this.formAbierto.set(false);
      this.mensaje.set('El grado acad\u00e9mico ha sido guardado correctamente.');
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'guardar el grado acad\u00e9mico')); }
    finally { this.guardando.set(false); }
  }

  protected async cambiarEstado(g: GradoAcademico, activo: boolean): Promise<void> {
    if (!this.puedeEditar()) return;
    this.error.set(''); this.mensaje.set('');
    try {
      await this.api.actualizarGrado(g.id, { nombre: g.nombre, tipoCategoria: g.tipoCategoria, activo });
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'cambiar el estado del grado acad\u00e9mico')); }
  }
}
