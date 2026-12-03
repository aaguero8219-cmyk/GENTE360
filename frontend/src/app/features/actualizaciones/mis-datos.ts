import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActualizacionesApi, Beneficiario, CambiosDatos, ContactoEmergencia, SolicitudActualizacion } from '@core/api/actualizaciones.api';
import { mensajeAccion, textoDelApi } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { FilaDiff, filasDiff } from './diff-actualizacion';

const TIPOS_ID = ['Cedula', 'Dimex', 'Pasaporte'];

export interface BorradorDatos {
  nombre: string; primerApellido: string; segundoApellido: string; fechaNacimiento: string;
  tipoIdentificacion: string; numeroIdentificacion: string;
  contactos: ContactoEmergencia[]; beneficiarios: Beneficiario[];
}

/** Arma los cambios a proponer: solo lo llenado. Devuelve el primer error de validacion si lo hay. */
export function construirCambios(b: BorradorDatos): { cambios?: CambiosDatos; error?: string } {
  const c: CambiosDatos = {};
  const t = (v: string) => v.trim();
  if (t(b.nombre)) c.nombre = t(b.nombre);
  if (t(b.primerApellido)) c.primerApellido = t(b.primerApellido);
  if (t(b.segundoApellido)) c.segundoApellido = t(b.segundoApellido);
  if (b.fechaNacimiento) c.fechaNacimiento = b.fechaNacimiento;
  if (b.tipoIdentificacion) {
    if (!TIPOS_ID.includes(b.tipoIdentificacion)) return { error: 'El tipo de identificaci\u00c3\u00b3n debe ser C\u00c3\u00a9dula, DIMEX o Pasaporte.' };
    c.tipoIdentificacion = b.tipoIdentificacion;
  }
  if (t(b.numeroIdentificacion)) c.numeroIdentificacion = t(b.numeroIdentificacion);
  if (b.contactos.length) {
    if (b.contactos.some(x => !t(x.nombre) || !t(x.parentesco) || !t(x.telefono))) return { error: 'Cada contacto de emergencia requiere nombre, parentesco y tel\u00c3\u00a9fono.' };
    c.contactosEmergencia = b.contactos.map(x => ({ nombre: t(x.nombre), parentesco: t(x.parentesco), telefono: t(x.telefono) }));
  }
  if (b.beneficiarios.length) {
    if (b.beneficiarios.some(x => !t(x.nombre) || !t(x.identificacion) || !t(x.parentesco))) return { error: 'Cada beneficiario requiere nombre, identificaci\u00c3\u00b3n y parentesco.' };
    if (b.beneficiarios.some(x => !(Number(x.porcentaje) >= 0 && Number(x.porcentaje) <= 100))) return { error: 'El porcentaje de cada beneficiario debe estar entre 0 y 100.' };
    if (b.beneficiarios.reduce((s, x) => s + Number(x.porcentaje), 0) > 100) return { error: 'La suma de los porcentajes de los beneficiarios no puede superar 100%.' };
    c.beneficiarios = b.beneficiarios.map(x => ({ nombre: t(x.nombre), identificacion: t(x.identificacion), parentesco: t(x.parentesco), porcentaje: Number(x.porcentaje) }));
  }
  if (Object.keys(c).length === 0) return { error: 'Indique al menos un dato a modificar.' };
  return { cambios: c };
}

/** Autoservicio: solicitud de cambio de datos sensibles (requiere aprobacion de Gestion Humana). */
@Component({
  selector: 'g360-mis-datos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './mis-datos.html',
})
export class MisDatosComponent implements OnInit {
  private readonly api = inject(ActualizacionesApi);
  private readonly shell = inject(ShellService);

  protected readonly historial = signal<SolicitudActualizacion[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected readonly nombre = signal('');
  protected readonly primerApellido = signal('');
  protected readonly segundoApellido = signal('');
  protected readonly fechaNacimiento = signal('');
  protected readonly tipoIdentificacion = signal('');
  protected readonly numeroIdentificacion = signal('');
  protected readonly justificacion = signal('');
  protected readonly contactos = signal<ContactoEmergencia[]>([]);
  protected readonly beneficiarios = signal<Beneficiario[]>([]);

  protected readonly pendiente = computed(() => this.historial().find(s => s.estado === 'Solicitada') ?? null);
  protected readonly filasPendiente = computed<FilaDiff[]>(() => { const p = this.pendiente(); return p ? filasDiff(p.cambios, p.valoresAnteriores) : []; });
  protected readonly sumaPorcentajes = computed(() => this.beneficiarios().reduce((s, b) => s + (Number(b.porcentaje) || 0), 0));
  protected readonly excede = computed(() => this.sumaPorcentajes() > 100);
  protected readonly resumen = (s: SolicitudActualizacion) => filasDiff(s.cambios, s.valoresAnteriores).map(f => f.campo).join(', ');

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis datos']);
    void this.cargar();
  }

  protected agregarContacto(): void { this.contactos.update(l => [...l, { nombre: '', parentesco: '', telefono: '' }]); }
  protected quitarContacto(i: number): void { this.contactos.update(l => l.filter((_, j) => j !== i)); }
  protected editarContacto(i: number, campo: keyof ContactoEmergencia, v: string): void {
    this.contactos.update(l => l.map((x, j) => (j === i ? { ...x, [campo]: v } : x)));
  }
  protected agregarBeneficiario(): void { this.beneficiarios.update(l => [...l, { nombre: '', identificacion: '', parentesco: '', porcentaje: 0 }]); }
  protected quitarBeneficiario(i: number): void { this.beneficiarios.update(l => l.filter((_, j) => j !== i)); }
  protected editarBeneficiario(i: number, campo: keyof Beneficiario, v: string): void {
    this.beneficiarios.update(l => l.map((x, j) => (j === i ? { ...x, [campo]: campo === 'porcentaje' ? Number(v) : v } : x)));
  }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const r = construirCambios({
      nombre: this.nombre(), primerApellido: this.primerApellido(), segundoApellido: this.segundoApellido(),
      fechaNacimiento: this.fechaNacimiento(), tipoIdentificacion: this.tipoIdentificacion(),
      numeroIdentificacion: this.numeroIdentificacion(), contactos: this.contactos(), beneficiarios: this.beneficiarios(),
    });
    if (!r.cambios) { this.error.set(r.error!); return; }
    this.enviando.set(true);
    try {
      await this.api.solicitar(r.cambios, this.justificacion().trim() || undefined);
      for (const s of [this.nombre, this.primerApellido, this.segundoApellido, this.fechaNacimiento, this.tipoIdentificacion, this.numeroIdentificacion, this.justificacion]) s.set('');
      this.contactos.set([]);
      this.beneficiarios.set([]);
      this.exito.set('Su solicitud fue registrada y qued\u00c3\u00b3 pendiente de aprobaci\u00c3\u00b3n de Gesti\u00c3\u00b3n Humana.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(this.mensaje(e, 'solicitar la actualizaci\u00c3\u00b3n'));
      this.enviando.set(false);
    }
  }

  protected async cancelar(s: SolicitudActualizacion): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.cancelar(s.id);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(this.mensaje(e, 'cancelar la solicitud'));
      this.enviando.set(false);
    }
  }

  private mensaje(e: unknown, accion: string): string {
    if (e instanceof HttpErrorResponse && e.status === 422) {
      return textoDelApi(e) || 'Los datos no son v\u00c3\u00a1lidos. Revise el formulario.';
    }
    if (e instanceof HttpErrorResponse && e.status === 409) {
      return textoDelApi(e) || 'Ya tiene una solicitud de actualizaci\u00c3\u00b3n pendiente.';
    }
    return mensajeAccion(e, accion);
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.historial.set(await this.api.misActualizaciones());
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus solicitudes'));
    } finally {
      this.cargando.set(false);
    }
  }
}
