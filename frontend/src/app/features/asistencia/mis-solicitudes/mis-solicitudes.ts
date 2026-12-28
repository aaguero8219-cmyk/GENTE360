import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { AltaSolicitudAsistencia, AsistenciaApi, MotivoAsistenciaFuncionario, SolicitudAsistencia, TipoSolicitudAsistencia } from '@core/api/asistencia.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { hhmm } from '../asistencia-util';

const NOMBRES_TIPO: Record<TipoSolicitudAsistencia, string> = {
  CorreccionMarca: 'Correcci\u00f3n de marca',
  JustificacionTardia: 'Justificaci\u00f3n de tard\u00eda',
  JustificacionSalidaTemprana: 'Justificaci\u00f3n de salida temprana',
  JustificacionAusencia: 'Justificaci\u00f3n de ausencia',
};

/** Mis solicitudes de asistencia: correccion de marcas y justificacion de ausencias, con seguimiento y cancelacion. */
@Component({
  selector: 'g360-mis-solicitudes-asistencia',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './mis-solicitudes.html',
})
export class MisSolicitudesAsistenciaComponent implements OnInit {
  private readonly api = inject(AsistenciaApi);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute, { optional: true });

  protected readonly solicitudes = signal<SolicitudAsistencia[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  protected readonly tipo = signal<TipoSolicitudAsistencia>('CorreccionMarca');
  protected readonly fecha = signal('');
  protected readonly horaEntrada = signal('');
  protected readonly horaSalida = signal('');
  protected readonly motivo = signal('');
  protected readonly motivoId = signal<number | null>(null);
  protected readonly archivo = signal<File | null>(null);
  protected readonly catalogoMotivos = signal<MotivoAsistenciaFuncionario[]>([]);
  /** Motivos del catalogo que aplican al tipo elegido. */
  protected readonly motivosDelTipo = computed(() => this.catalogoMotivos().filter(m => m.aplicaA.includes(this.tipo())));
  protected readonly esCorreccion = computed(() => this.tipo() === 'CorreccionMarca');

  protected readonly hhmm = hhmm;
  protected readonly nombreTipo = (t: TipoSolicitudAsistencia) => NOMBRES_TIPO[t] ?? t;

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis solicitudes de asistencia']);
    // Atajo desde "Mi asistencia": ?tipo=...&fecha=yyyy-MM-dd preseleccionan el formulario (valores ajenos se ignoran).
    const q = this.ruta?.snapshot.queryParamMap;
    const tipo = q?.get('tipo') as TipoSolicitudAsistencia | null;
    if (tipo && tipo in NOMBRES_TIPO) this.cambiarTipo(tipo);
    const fecha = q?.get('fecha');
    if (fecha && /^\d{4}-\d{2}-\d{2}$/.test(fecha)) this.fecha.set(fecha);
    void this.cargar();
    void this.cargarMotivos();
  }

  protected cambiarTipo(t: TipoSolicitudAsistencia): void {
    this.tipo.set(t);
    this.motivoId.set(null);
  }

  protected elegirArchivo(ev: Event): void {
    this.archivo.set((ev.target as HTMLInputElement).files?.[0] ?? null);
  }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const alta: AltaSolicitudAsistencia = { tipo: this.tipo(), fecha: this.fecha() };
    const texto = this.motivo().trim();
    if (!alta.fecha) { this.error.set('Indique la fecha.'); return; }
    if (texto) alta.motivo = texto;
    if (alta.tipo !== 'CorreccionMarca') {
      if (this.motivoId() === null) { this.error.set('Seleccione el motivo de la justificaci\u00f3n.'); return; }
      alta.motivoId = this.motivoId()!;
    } else if (!texto) { this.error.set('El motivo es obligatorio.'); return; }
    if (alta.tipo === 'CorreccionMarca') {
      if (!this.horaEntrada() && !this.horaSalida()) { this.error.set('Indique al menos una hora propuesta (entrada o salida).'); return; }
      if (this.horaEntrada() && this.horaSalida() && this.horaSalida() <= this.horaEntrada()) {
        this.error.set('La hora de salida debe ser posterior a la de entrada.');
        return;
      }
      if (this.horaEntrada()) alta.horaEntradaPropuesta = this.horaEntrada();
      if (this.horaSalida()) alta.horaSalidaPropuesta = this.horaSalida();
    }
    this.enviando.set(true);
    try {
      const creada = await this.api.crearSolicitud(alta);
      const adjunto = this.archivo();
      let aviso = '';
      if (adjunto) {
        try {
          const datos = new FormData();
          datos.append('archivo', adjunto, adjunto.name);
          await this.api.subirAdjunto(creada.id, datos);
        } catch (e) {
          aviso = ' ' + mensajeAccion(e, 'adjuntar el archivo') + ' La solicitud s\u00ed se registr\u00f3.';
        }
      }
      for (const s of [this.fecha, this.horaEntrada, this.horaSalida, this.motivo]) s.set('');
      this.motivoId.set(null);
      this.archivo.set(null);
      this.exito.set('Su solicitud fue registrada y qued\u00f3 pendiente de resoluci\u00f3n.' + aviso);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar la solicitud'));
      this.enviando.set(false);
    }
  }

  protected async cancelar(s: SolicitudAsistencia): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.cancelarSolicitud(s.id);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cancelar la solicitud'));
      this.enviando.set(false);
    }
  }

  private async cargarMotivos(): Promise<void> {
    try {
      this.catalogoMotivos.set(await this.api.motivos());
    } catch {
      // Sin catalogo no se pueden justificar, pero la correccion de marca sigue disponible.
      this.catalogoMotivos.set([]);
    }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.solicitudes.set(await this.api.misSolicitudes());
      this.sinPersona.set(false);
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
      else this.error.set(mensajeAccion(e, 'consultar sus solicitudes'));
    } finally {
      this.cargando.set(false);
    }
  }
}
