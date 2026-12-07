import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AsistenciaApi, DiaJornada, DiaSemana, Jornada } from '@core/api/asistencia.api';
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
  protected readonly activo = signal(true);
  protected readonly filas = signal<FilaDia[]>(filasVacias());

  // Asignacion / terminacion
  protected readonly asigPersona = signal('');
  protected readonly asigJornada = signal('');
  protected readonly asigDesde = signal('');
  protected readonly asigHasta = signal('');
  protected readonly termPersona = signal('');
  protected readonly termHasta = signal('');

  protected readonly hhmm = hhmm;

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Jornadas de asistencia']);
    void this.cargar();
  }

  protected actualizarFila(dia: DiaSemana, cambio: Partial<FilaDia>): void {
    this.filas.update(fs => fs.map(f => (f.dia === dia ? { ...f, ...cambio } : f)));
  }

  protected nueva(): void {
    this.limpiarMensajes();
    this.editandoId.set(null);
    this.nombre.set('');
    this.codigo.set('');
    this.tolEntrada.set('0');
    this.tolSalida.set('0');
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
    const falta = this.validar();
    if (falta) { this.error.set(falta); return; }
    const dias: DiaJornada[] = this.filas().map(f => ({
      diaSemana: f.dia, esLaborable: f.laborable, horaEntrada: f.entrada, horaSalida: f.salida,
      inicioAlmuerzo: f.almIni || null, finAlmuerzo: f.almFin || null,
    }));
    const tolerancias = { toleranciaEntradaMinutos: Number(this.tolEntrada()), toleranciaSalidaMinutos: Number(this.tolSalida()) };
    const id = this.editandoId();
    this.enviando.set(true);
    try {
      if (id === null) await this.api.crearJornada({ nombre: this.nombre().trim(), codigo: this.codigo().trim(), ...tolerancias, dias });
      else await this.api.actualizarJornada(id, { nombre: this.nombre().trim(), ...tolerancias, activo: this.activo(), dias });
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
}
