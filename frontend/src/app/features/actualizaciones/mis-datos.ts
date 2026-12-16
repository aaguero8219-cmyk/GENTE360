import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActualizacionesApi, Beneficiario, CambiosDatos, ContactoEmergencia, SolicitudActualizacion } from '@core/api/actualizaciones.api';
import { mensajeAccion, textoDelApi } from '@core/api/errores-api';
import { Dependiente } from '@core/api/expediente.api';
import { AutoservicioApi } from '@core/api/autoservicio.api';
import { ESTADOS_CIVILES, PARENTESCOS, SEXOS } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';
import { FilaDiff, filasDiff } from './diff-actualizacion';

const TIPOS_ID = ['Cedula', 'Dimex', 'Pasaporte'];

export interface BorradorDatos {
  nombre: string; primerApellido: string; segundoApellido: string; fechaNacimiento: string;
  tipoIdentificacion: string; numeroIdentificacion: string;
  estadoCivil: string; nacionalidad: string; sexo: string;
  contactos: ContactoEmergencia[]; beneficiarios: Beneficiario[];
  /** null = el editor no se toco (sin cambio); una lista (aun vacia) reemplaza a la vigente. */
  dependientes: Dependiente[] | null;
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
    if (!TIPOS_ID.includes(b.tipoIdentificacion)) return { error: 'El tipo de identificaci\u00f3n debe ser C\u00e9dula, DIMEX o Pasaporte.' };
    c.tipoIdentificacion = b.tipoIdentificacion;
  }
  if (t(b.numeroIdentificacion)) c.numeroIdentificacion = t(b.numeroIdentificacion);
  if (b.estadoCivil) {
    if (!ESTADOS_CIVILES.some(x => x.valor === b.estadoCivil)) return { error: 'El estado civil no es v\u00e1lido.' };
    c.estadoCivil = b.estadoCivil;
  }
  if (t(b.nacionalidad)) c.nacionalidad = t(b.nacionalidad);
  if (b.sexo) {
    if (!SEXOS.some(x => x.valor === b.sexo)) return { error: 'El sexo no es v\u00e1lido.' };
    c.sexo = b.sexo;
  }
  if (b.contactos.length) {
    if (b.contactos.some(x => !t(x.nombre) || !t(x.parentesco) || !t(x.telefono))) return { error: 'Cada contacto de emergencia requiere nombre, parentesco y tel\u00e9fono.' };
    c.contactosEmergencia = b.contactos.map(x => ({ nombre: t(x.nombre), parentesco: t(x.parentesco), telefono: t(x.telefono) }));
  }
  if (b.beneficiarios.length) {
    if (b.beneficiarios.some(x => !t(x.nombre) || !t(x.identificacion) || !t(x.parentesco))) return { error: 'Cada beneficiario requiere nombre, identificaci\u00f3n y parentesco.' };
    if (b.beneficiarios.some(x => !(Number(x.porcentaje) >= 0 && Number(x.porcentaje) <= 100))) return { error: 'El porcentaje de cada beneficiario debe estar entre 0 y 100.' };
    if (b.beneficiarios.reduce((s, x) => s + Number(x.porcentaje), 0) > 100) return { error: 'La suma de los porcentajes de los beneficiarios no puede superar 100%.' };
    c.beneficiarios = b.beneficiarios.map(x => ({ nombre: t(x.nombre), identificacion: t(x.identificacion), parentesco: t(x.parentesco), porcentaje: Number(x.porcentaje) }));
  }
  if (b.dependientes) {
    if (b.dependientes.some(x => !t(x.nombre) || !t(x.numeroIdentificacion) || !x.tipoIdentificacion || !x.parentesco)) return { error: 'Cada dependiente requiere nombre, tipo e identificaci\u00f3n y parentesco.' };
    c.dependientes = b.dependientes.map(x => ({
      nombre: t(x.nombre), tipoIdentificacion: x.tipoIdentificacion, numeroIdentificacion: t(x.numeroIdentificacion), parentesco: x.parentesco,
      fechaNacimiento: x.fechaNacimiento || null, esCargaFamiliar: !!x.esCargaFamiliar, tieneDiscapacidad: !!x.tieneDiscapacidad,
    }));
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
  private readonly auto = inject(AutoservicioApi);
  private readonly shell = inject(ShellService);

  protected readonly estadosCiviles = ESTADOS_CIVILES;
  protected readonly sexos = SEXOS;
  protected readonly parentescos = Object.entries(PARENTESCOS);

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
  protected readonly estadoCivil = signal('');
  protected readonly nacionalidad = signal('');
  protected readonly sexo = signal('');
  /** null = sin tocar; se precarga con los vigentes al editar. */
  protected readonly dependientes = signal<Dependiente[] | null>(null);
  protected readonly dependientesVigentes = signal<Dependiente[]>([]);
  /** false si la carga de los vigentes fallo: no se permite editar (enviar [] borraria los reales). */
  protected readonly dependientesCargados = signal(false);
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

  protected editarDependientes(): void {
    if (!this.dependientesCargados()) return;
    this.dependientes.set(this.dependientesVigentes().map(d => ({ ...d, fechaNacimiento: d.fechaNacimiento?.slice(0, 10) ?? null }))); }
  protected descartarDependientes(): void { this.dependientes.set(null); }
  protected agregarDependiente(): void {
    this.dependientes.update(l => [...(l ?? []), { nombre: '', tipoIdentificacion: 'Cedula', numeroIdentificacion: '', parentesco: '', fechaNacimiento: null, esCargaFamiliar: false, tieneDiscapacidad: false }]);
  }
  protected quitarDependiente(i: number): void { this.dependientes.update(l => (l ?? []).filter((_, j) => j !== i)); }
  protected editarDependiente(i: number, campo: keyof Dependiente, v: string | boolean | null): void {
    this.dependientes.update(l => (l ?? []).map((x, j) => (j === i ? { ...x, [campo]: v } : x)));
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
      numeroIdentificacion: this.numeroIdentificacion(), estadoCivil: this.estadoCivil(), nacionalidad: this.nacionalidad(),
      sexo: this.sexo(), contactos: this.contactos(), beneficiarios: this.beneficiarios(), dependientes: this.dependientes(),
    });
    if (!r.cambios) { this.error.set(r.error!); return; }
    this.enviando.set(true);
    try {
      await this.api.solicitar(r.cambios, this.justificacion().trim() || undefined);
      for (const s of [this.nombre, this.primerApellido, this.segundoApellido, this.fechaNacimiento, this.tipoIdentificacion, this.numeroIdentificacion, this.estadoCivil, this.nacionalidad, this.sexo, this.justificacion]) s.set('');
      this.dependientes.set(null);
      this.contactos.set([]);
      this.beneficiarios.set([]);
      this.exito.set('Su solicitud fue registrada y qued\u00f3 pendiente de aprobaci\u00f3n de Gesti\u00f3n Humana.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(this.mensaje(e, 'solicitar la actualizaci\u00f3n'));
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
      return textoDelApi(e) || 'Los datos no son v\u00e1lidos. Revise el formulario.';
    }
    if (e instanceof HttpErrorResponse && e.status === 409) {
      return textoDelApi(e) || 'Ya tiene una solicitud de actualizaci\u00f3n pendiente.';
    }
    return mensajeAccion(e, accion);
  }

  private async cargarDependientes(): Promise<void> {
    try { this.dependientesVigentes.set(await this.auto.misDependientes()); this.dependientesCargados.set(true); }
    catch { this.dependientesCargados.set(false); }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.historial.set(await this.api.misActualizaciones());
      this.sinPersona.set(false);
      void this.cargarDependientes();
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus solicitudes'));
    } finally {
      this.cargando.set(false);
    }
  }
}
