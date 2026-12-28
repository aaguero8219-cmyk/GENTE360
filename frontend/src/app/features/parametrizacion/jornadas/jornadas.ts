import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { porcentajeJornada } from '@core/api/expediente.api';
import { AsistenciaApi, DiaJornada, DiaSemana, Jornada, SitioTrabajo } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { hhmm } from '@features/asistencia/asistencia-util';

interface FilaDia { dia: DiaSemana; nombre: string; laborable: boolean; entrada: string; salida: string; almIni: string; almFin: string }

const DIAS: { dia: DiaSemana; nombre: string }[] = [
  { dia: 'Lunes', nombre: 'Lunes' }, { dia: 'Martes', nombre: 'Martes' }, { dia: 'Miercoles', nombre: 'Mi\u00e9rcoles' },
  { dia: 'Jueves', nombre: 'Jueves' }, { dia: 'Viernes', nombre: 'Viernes' }, { dia: 'Sabado', nombre: 'S\u00e1bado' },
  { dia: 'Domingo', nombre: 'Domingo' },
];

const filasVacias = (): FilaDia[] => DIAS.map(d => ({ ...d, laborable: false, entrada: '08:00', salida: '17:00', almIni: '', almFin: '' }));

/** Jornadas de asistencia (RH): catalogo con horario por dia, y asignacion/terminacion de la jornada vigente de una persona. */
@Component({
  selector: 'g360-jornadas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './jornadas.html',
})
export class JornadasComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);

  protected readonly jornadas = signal<Jornada[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPermiso = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  // Editor de jornada (editandoId === null => alta)
  protected readonly editandoId = signal<number | null>(null);
  protected readonly nombre = signal('');
  protected readonly codigo = signal('');
  protected readonly tolEntrada = signal('0');
  protected readonly tolSalida = signal('0');
  /** Porcentaje de tiempo completo; vacio = sin confirmar. */
  protected readonly porcentaje = signal('');
  protected readonly activo = signal(true);
  protected readonly filas = signal<FilaDia[]>(filasVacias());

  // Asignacion / terminacion
  protected readonly asigPersona = signal('');
  protected readonly asigJornada = signal('');
  protected readonly asigDesde = signal('');
  protected readonly asigHasta = signal('');
  protected readonly termPersona = signal('');
  protected readonly termHasta = signal('');

  // Sitios de trabajo (editandoSitioId === null => alta)
  protected readonly sitios = signal<SitioTrabajo[]>([]);
  protected readonly editandoSitioId = signal<number | null>(null);
  protected readonly sitioNombre = signal('');
  protected readonly sitioLat = signal('');
  protected readonly sitioLon = signal('');
  protected readonly sitioRadio = signal('100');
  protected readonly sitioActivo = signal(true);
  protected readonly sitioAsigSitio = signal('');
  protected readonly sitioAsigDestino = signal<'Unidad' | 'Persona'>('Unidad');
  protected readonly sitioAsigId = signal('');
  protected readonly sitioAsigDesde = signal('');
  protected readonly sitioAsigHasta = signal('');

  protected readonly hhmm = hhmm;
  protected readonly pct = porcentajeJornada;

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Jornadas y sitios']);
    void this.cargar();
    void this.cargarSitios();
  }

  protected actualizarFila(dia: DiaSemana, cambio: Partial<FilaDia>): void {
    this.filas.update(fs => fs.map(f => (f.dia === dia ? { ...f, ...cambio } : f)));
  }

  /** Copia el horario (laborable, entrada, salida y almuerzo) de un dia a los demas dias habiles (lunes a viernes). */
  protected aplicarLV(origen: DiaSemana): void {
    const o = this.filas().find(f => f.dia === origen);
    if (!o) return;
    const habiles: DiaSemana[] = ['Lunes', 'Martes', 'Miercoles', 'Jueves', 'Viernes'];
    this.filas.update(fs => fs.map(f => habiles.includes(f.dia) && f.dia !== origen
      ? { ...f, laborable: o.laborable, entrada: o.entrada, salida: o.salida, almIni: o.almIni, almFin: o.almFin } : f));
  }

  /** Quita el almuerzo de todos los dias (jornada corrida). */
  protected sinAlmuerzo(): void {
    this.filas.update(fs => fs.map(f => ({ ...f, almIni: '', almFin: '' })));
  }

  protected nueva(): void {
    this.limpiarMensajes();
    this.editandoId.set(null);
    this.nombre.set('');
    this.codigo.set('');
    this.tolEntrada.set('0');
    this.tolSalida.set('0');
    this.porcentaje.set('');
    this.activo.set(true);
    this.filas.set(filasVacias());
  }

  protected editar(j: Jornada): void {
    this.limpiarMensajes();
    this.editandoId.set(j.id);
    this.nombre.set(j.nombre);
    this.codigo.set(j.codigo);
    this.tolEntrada.set(String(j.toleranciaEntradaMinutos));
    this.tolSalida.set(String(j.toleranciaSalidaMinutos));
    this.porcentaje.set(j.proporcion == null ? '' : String(porcentajeJornada(j.proporcion)));
    this.activo.set(j.activo);
    const base = filasVacias();
    this.filas.set(base.map(f => {
      const d = j.dias.find(x => x.diaSemana === f.dia);
      return d ? { ...f, laborable: d.esLaborable, entrada: hhmm(d.horaEntrada), salida: hhmm(d.horaSalida), almIni: hhmm(d.inicioAlmuerzo), almFin: hhmm(d.finAlmuerzo) } : f;
    }));
  }

  protected async guardar(): Promise<void> {
    if (this.enviando()) return;
    this.limpiarMensajes();
    const pct = Number(this.porcentaje());
    const falta = this.validar() || (!this.porcentaje().trim() || !(pct > 0 && pct <= 100) ? 'Indique qu\u00e9 porcentaje de tiempo completo es la jornada (100 = tiempo completo, 50 = medio tiempo).' : '');
    if (falta) { this.error.set(falta); return; }
    const dias: DiaJornada[] = this.filas().map(f => ({
      diaSemana: f.dia, esLaborable: f.laborable, horaEntrada: f.entrada, horaSalida: f.salida,
      inicioAlmuerzo: f.almIni || null, finAlmuerzo: f.almFin || null,
    }));
    const tolerancias = { toleranciaEntradaMinutos: Number(this.tolEntrada()), toleranciaSalidaMinutos: Number(this.tolSalida()) };
    const proporcion = Math.round(Number(this.porcentaje()) * 10) / 1000;
    const id = this.editandoId();
    this.enviando.set(true);
    try {
      if (id === null) await this.api.crearJornada({ nombre: this.nombre().trim(), codigo: this.codigo().trim(), ...tolerancias, dias, proporcion });
      else await this.api.actualizarJornada(id, { nombre: this.nombre().trim(), ...tolerancias, activo: this.activo(), dias, proporcion });
      this.exito.set(id === null ? 'La jornada fue creada.' : 'La jornada fue actualizada.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.fallo(e, 'guardar la jornada');
    }
  }

  protected async asignar(): Promise<void> {
    if (this.enviando()) return;
    this.limpiarMensajes();
    const persona = Number(this.asigPersona()), jornada = Number(this.asigJornada());
    if (!persona || !jornada || !this.asigDesde()) { this.error.set('Indique la persona, la jornada y el inicio de la vigencia.'); return; }
    if (this.asigHasta() && this.asigHasta() <= this.asigDesde()) { this.error.set('El fin de la vigencia debe ser posterior al inicio.'); return; }
    this.enviando.set(true);
    try {
      await this.api.asignarJornada(persona, { jornadaId: jornada, vigenciaDesde: this.asigDesde(), vigenciaHasta: this.asigHasta() || null });
      this.exito.set('La jornada fue asignada.');
      this.enviando.set(false);
    } catch (e) {
      this.fallo(e, 'asignar la jornada');
    }
  }

  protected async terminar(): Promise<void> {
    if (this.enviando()) return;
    this.limpiarMensajes();
    const persona = Number(this.termPersona());
    if (!persona || !this.termHasta()) { this.error.set('Indique la persona y la fecha de fin.'); return; }
    this.enviando.set(true);
    try {
      await this.api.terminarJornada(persona, this.termHasta());
      this.exito.set('La asignaci\u00f3n vigente fue terminada.');
      this.enviando.set(false);
    } catch (e) {
      this.fallo(e, 'terminar la asignaci\u00f3n');
    }
  }

  protected nuevoSitio(limpiar = true): void {
    if (limpiar) this.limpiarMensajes();
    this.editandoSitioId.set(null);
    this.sitioNombre.set('');
    this.sitioLat.set('');
    this.sitioLon.set('');
    this.sitioRadio.set('100');
    this.sitioActivo.set(true);
  }

  protected editarSitio(s: SitioTrabajo): void {
    this.limpiarMensajes();
    this.editandoSitioId.set(s.id);
    this.sitioNombre.set(s.nombre);
    this.sitioLat.set(String(s.latitud));
    this.sitioLon.set(String(s.longitud));
    this.sitioRadio.set(String(s.radioMetros));
    this.sitioActivo.set(s.activo);
  }

  protected async guardarSitio(): Promise<void> {
    if (this.enviando()) return;
    this.limpiarMensajes();
    const lat = String(this.sitioLat()).trim() === '' ? NaN : Number(this.sitioLat());
    const lon = String(this.sitioLon()).trim() === '' ? NaN : Number(this.sitioLon());
    const radio = Number(this.sitioRadio());
    if (!this.sitioNombre().trim()) { this.error.set('El nombre del sitio es obligatorio.'); return; }
    if (!Number.isFinite(lat) || lat < -90 || lat > 90) { this.error.set('La latitud debe estar entre -90 y 90.'); return; }
    if (!Number.isFinite(lon) || lon < -180 || lon > 180) { this.error.set('La longitud debe estar entre -180 y 180.'); return; }
    if (!Number.isInteger(radio) || radio <= 0) { this.error.set('El radio debe ser un n\u00famero entero de metros mayor que cero.'); return; }
    const cuerpo = { nombre: this.sitioNombre().trim(), latitud: lat, longitud: lon, radioMetros: radio };
    const id = this.editandoSitioId();
    this.enviando.set(true);
    try {
      if (id === null) await this.api.crearSitio(cuerpo);
      else await this.api.actualizarSitio(id, { ...cuerpo, activo: this.sitioActivo() });
      this.exito.set(id === null ? 'El sitio fue creado.' : 'El sitio fue actualizado.');
      this.enviando.set(false);
      this.nuevoSitio(false);
      await this.cargarSitios();
    } catch (e) {
      this.fallo(e, 'guardar el sitio');
    }
  }

  protected async asignarSitio(): Promise<void> {
    if (this.enviando()) return;
    this.limpiarMensajes();
    const sitio = Number(this.sitioAsigSitio()), destino = Number(this.sitioAsigId());
    if (!sitio || !destino || !this.sitioAsigDesde()) { this.error.set('Indique el sitio, la unidad o persona y el inicio de la vigencia.'); return; }
    if (this.sitioAsigHasta() && this.sitioAsigHasta() <= this.sitioAsigDesde()) { this.error.set('El fin de la vigencia debe ser posterior al inicio.'); return; }
    const esUnidad = this.sitioAsigDestino() === 'Unidad';
    this.enviando.set(true);
    try {
      await this.api.asignarSitio(sitio, {
        unidadId: esUnidad ? destino : null, personaId: esUnidad ? null : destino,
        vigenciaDesde: this.sitioAsigDesde(), vigenciaHasta: this.sitioAsigHasta() || null,
      });
      this.exito.set('El sitio fue asignado.');
      this.enviando.set(false);
    } catch (e) {
      this.fallo(e, 'asignar el sitio');
    }
  }

  /** Validacion de cliente (el servidor revalida): nombre/codigo, al menos un dia laborable y horas coherentes. */
  private validar(): string {
    if (!this.nombre().trim()) return 'El nombre es obligatorio.';
    if (this.editandoId() === null && !this.codigo().trim()) return 'El c\u00f3digo es obligatorio.';
    if (Number(this.tolEntrada()) < 0 || Number(this.tolSalida()) < 0) return 'Las tolerancias no pueden ser negativas.';
    const lab = this.filas().filter(f => f.laborable);
    if (lab.length === 0) return 'Marque al menos un d\u00eda laborable.';
    for (const f of lab) {
      if (!f.entrada || !f.salida || f.salida <= f.entrada) return `${f.nombre}: la salida debe ser posterior a la entrada.`;
      if (!!f.almIni !== !!f.almFin) return `${f.nombre}: indique inicio y fin del almuerzo, o ninguno.`;
      if (f.almIni && (f.almFin <= f.almIni || f.almIni < f.entrada || f.almFin > f.salida)) return `${f.nombre}: el almuerzo debe quedar dentro del horario.`;
    }
    return '';
  }

  private fallo(e: unknown, accion: string): void {
    if (e instanceof HttpErrorResponse && e.status === 403) this.sinPermiso.set(true);
    else this.error.set(mensajeAccion(e, accion));
    this.enviando.set(false);
  }

  private limpiarMensajes(): void { this.error.set(''); this.exito.set(''); }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.jornadas.set(await this.api.jornadas());
    } catch (e) {
      this.fallo(e, 'consultar las jornadas');
    } finally {
      this.cargando.set(false);
    }
  }

  private async cargarSitios(): Promise<void> {
    try {
      this.sitios.set(await this.api.sitios());
    } catch (e) {
      this.fallo(e, 'consultar los sitios');
    }
  }
}
