import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { mensajeAccion as mensajeBase, textoDelApi } from '@core/api/errores-api';
import {
  DetalleSeleccion, DocumentoSeleccion, EstadoIngreso, EstadoIntegracion, ReclutamientoApi, Seleccion,
} from '@core/api/reclutamiento.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

/** Como mensajeAccion, pero 404 y 502/503 (fallo de Reclutamiento) muestran el mensaje del servidor. */
function mensajeAccion(e: unknown, accion: string): string {
  if (e instanceof HttpErrorResponse && (e.status === 404 || e.status === 502 || e.status === 503)) {
    return textoDelApi(e) || (e.status === 404 ? mensajeBase(e, accion) : 'No se pudo contactar a Reclutamiento. Intente de nuevo.');
  }
  return mensajeBase(e, accion);
}

/** Bandeja de Reclutamiento: selecciones recibidas, detalle de la persona seleccionada y registro de ingreso. */
@Component({
  selector: 'g360-reclutamiento',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './reclutamiento.html',
})
export class ReclutamientoComponent implements OnInit {
  private readonly api = inject(ReclutamientoApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly estados = [
    { v: '', t: 'Todos' }, { v: 'Pendiente', t: 'Pendiente' }, { v: 'Nombrado', t: 'Nombrado' },
    { v: 'Renuncio', t: 'Renunci\u00f3' }, { v: 'NoSePresento', t: 'No se present\u00f3' },
  ];
  protected readonly estadoIngreso: { v: EstadoIngreso; t: string }[] = [
    { v: 'nombrado', t: 'Nombrado' }, { v: 'renuncio', t: 'Renunci\u00f3' }, { v: 'no_se_presento', t: 'No se present\u00f3' },
  ];

  protected readonly estadoRs = signal<EstadoIntegracion | null>(null);
  protected readonly filtro = signal('');
  protected readonly selecciones = signal<Seleccion[]>([]);
  protected readonly detalle = signal<DetalleSeleccion | null>(null);
  protected readonly ingresoEstado = signal<EstadoIngreso>('nombrado');
  protected readonly fechaIngreso = signal('');
  protected readonly numeroEmpleado = signal('');
  protected readonly observacion = signal('');
  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  protected readonly habilitado = computed(() => this.estadoRs()?.habilitado === true);
  /** Solo oculta controles; la API vuelve a validar. */
  protected readonly esAdmin = computed(() => this.auth.esAdminInstitucion());
  protected readonly puedeSincronizarCatalogos = computed(() => this.habilitado() && this.esAdmin());
  protected readonly puedeIngreso = computed(() => this.detalle()?.seleccion.estado === 'Pendiente' && this.detalle()?.seleccion.resultado !== 'Desierto');

  ngOnInit(): void {
    this.shell.migas.set(['Talento humano', 'Reclutamiento']);
    void this.iniciar();
  }

  private async iniciar(): Promise<void> {
    try {
      const e = await this.api.estado();
      this.estadoRs.set(e);
      if (!e.habilitado) return;
    } catch (e) {
      this.estadoRs.set({ habilitado: true, ok: false });
      this.error.set(mensajeAccion(e, 'consultar el estado de la integraci\u00f3n'));
    }
    await this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.selecciones.set(await this.api.selecciones(this.filtro() || undefined));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver las selecciones'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected cambiarFiltro(v: string): void { this.filtro.set(v); void this.cargar(); }

  protected async abrir(s: Seleccion): Promise<void> {
    this.error.set(''); this.exito.set('');
    try {
      this.mostrar(await this.api.detalle(s.concurso));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'ver el detalle'));
    }
  }

  private mostrar(d: DetalleSeleccion): void {
    this.detalle.set(d);
    this.ingresoEstado.set('nombrado');
    this.fechaIngreso.set(''); this.numeroEmpleado.set(''); this.observacion.set('');
  }

  protected cerrar(): void { this.detalle.set(null); this.error.set(''); this.exito.set(''); }

  protected async resincronizar(): Promise<void> {
    const d = this.detalle();
    if (!d || !this.esAdmin()) return;
    await this.ejecutar('sincronizar la selecci\u00f3n', async () => {
      this.mostrar(await this.api.sincronizar(d.seleccion.concurso));
      this.exito.set('Selecci\u00f3n sincronizada desde Reclutamiento.');
      await this.cargar();
    });
  }

  protected async registrarIngreso(): Promise<void> {
    const d = this.detalle();
    if (!d) return;
    const estado = this.ingresoEstado();
    if (estado === 'nombrado' && !this.fechaIngreso()) { this.error.set('La fecha de ingreso es obligatoria para un nombramiento.'); return; }
    await this.ejecutar('registrar el ingreso', async () => {
      const r = await this.api.registrarIngreso(d.seleccion.concurso, {
        estado,
        fechaIngreso: estado === 'nombrado' ? this.fechaIngreso() : undefined,
        numeroEmpleado: this.numeroEmpleado().trim() || undefined,
        observacion: this.observacion().trim() || undefined,
      });
      this.detalle.set({ ...d, seleccion: r.seleccion });
      this.exito.set(r.yaConfirmado ? 'El ingreso ya estaba confirmado.' : 'Ingreso registrado y confirmado en Reclutamiento.');
      await this.cargar();
    });
  }

  protected async sincronizarCatalogos(): Promise<void> {
    if (!this.puedeSincronizarCatalogos()) return;
    await this.ejecutar('sincronizar los cat\u00e1logos', async () => {
      await this.api.sincronizarCatalogos();
      this.exito.set('Cat\u00e1logos sincronizados con Reclutamiento.');
    });
  }

  protected async descargar(d: DocumentoSeleccion): Promise<void> {
    try { await this.api.descargarDocumento(d); } catch (e) { this.error.set(mensajeAccion(e, 'descargar el documento')); }
  }

  protected tamano(b: number): string { return b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB'; }

  protected textoEstado(e: string): string {
    return e === 'Renuncio' ? 'Renunci\u00f3' : e === 'NoSePresento' ? 'No se present\u00f3' : e;
  }

  private async ejecutar(accion: string, f: () => Promise<void>): Promise<void> {
    this.enviando.set(true); this.error.set(''); this.exito.set('');
    try { await f(); } catch (e) { this.error.set(mensajeAccion(e, accion)); } finally { this.enviando.set(false); }
  }
}
