import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { AccesoPorConfirmar, AccesoRegistrado, AccesosReservadosApi, VinculoPorConfirmar } from '@core/api/accesos-reservados.api';
import { StepUpCancelado } from '@core/api/errores-api';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { esPropia, mensajePlanillas } from './cifras';

const RECURSO = 'planilla';

/**
 * Accesos de planilla por confirmar, confirmados y suspendidos. Solo la persona custodia los ve (la API responde 403 a
 * cualquier otra, incluida la administracion). Confirmar exige reautenticacion; nadie confirma su propio acceso.
 */
@Component({
  selector: 'g360-planillas-accesos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './accesos.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class AccesosPlanillaComponent implements OnInit {
  private readonly api = inject(AccesosReservadosApi);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);

  protected readonly pendientes = signal<AccesoPorConfirmar[]>([]);
  protected readonly registrados = signal<AccesoRegistrado[]>([]);
  protected readonly vinculos = signal<VinculoPorConfirmar[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinCustodia = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly trabajando = signal(false);

  /** Acceso que se esta confirmando (pide declarar que se verifico con la persona). */
  protected readonly confirmando = signal<AccesoPorConfirmar | null>(null);
  protected readonly verificado = signal(false);
  protected readonly errorVerificado = signal('');

  /** Vinculo usuario-persona que se esta confirmando (tambien exige declarar la verificacion). */
  protected readonly confirmandoVinculo = signal<VinculoPorConfirmar | null>(null);
  protected readonly verificadoVinculo = signal(false);
  protected readonly errorVinculo = signal('');

  /** Acceso que se esta suspendiendo (pide el motivo). */
  protected readonly suspendiendo = signal<AccesoRegistrado | null>(null);
  protected readonly motivo = signal('');
  protected readonly errorMotivo = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Accesos']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const r = await this.api.listar(RECURSO);
      this.pendientes.set(r?.pendientes ?? []);
      this.registrados.set(r?.registrados ?? []);
      this.sinCustodia.set(false);
      try {
        this.vinculos.set((await this.api.vinculos(RECURSO)) ?? []);
      } catch (ev) {
        this.error.set(mensajePlanillas(ev, 'ver los v\u00ednculos por confirmar'));
      }
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403) this.sinCustodia.set(true);
      else this.error.set(mensajePlanillas(e, 'ver los accesos de planilla'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected propio(usuarioId: number): boolean { return esPropia(usuarioId, this.sesion.usuario()?.sub); }

  /** Motivo por el que un acceso pendiente aun no se puede confirmar (texto vacio = se puede). */
  protected bloqueo(a: AccesoPorConfirmar): string {
    if (this.propio(a.usuarioId)) return 'Acceso propio: lo confirma otra persona custodia.';
    if (a.claveTemporal) return 'La persona a\u00fan usa una clave temporal: debe cambiarla antes de confirmar el acceso.';
    if (a.esCustodio) return 'La persona es custodia del recurso: su acceso no se confirma aqu\u00ed.';
    return '';
  }

  protected pedirConfirmacion(a: AccesoPorConfirmar): void {
    if (this.bloqueo(a)) return;
    this.confirmando.set(a);
    this.verificado.set(false);
    this.errorVerificado.set('');
    this.exito.set('');
  }

  protected cancelarConfirmacion(): void { this.confirmando.set(null); }

  protected marcarVerificado(ev: Event): void {
    this.verificado.set((ev.target as HTMLInputElement).checked);
    this.errorVerificado.set('');
  }

  protected async confirmar(): Promise<void> {
    const a = this.confirmando();
    if (!a || this.trabajando()) return;
    if (!this.verificado()) {
      this.errorVerificado.set('Verif\u00edquelo con la persona y marque la casilla antes de confirmar.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      await this.api.confirmar(RECURSO, a.usuarioId, a.accion);
      this.exito.set(`Acceso \u00ab${a.accion}\u00bb de ${a.nombre} confirmado.`);
      this.confirmando.set(null);
      await this.cargar();
    } catch (e) {
      if (!(e instanceof StepUpCancelado)) this.error.set(mensajePlanillas(e, 'confirmar accesos'));
    } finally {
      this.trabajando.set(false);
    }
  }

  /** Motivo por el que un vinculo pendiente aun no se puede confirmar (texto vacio = se puede). */
  protected bloqueoVinculo(v: VinculoPorConfirmar): string {
    if (this.propio(v.usuarioId)) return 'V\u00ednculo propio: lo confirma otra persona custodia.';
    if (v.claveTemporal) return 'La persona a\u00fan usa una clave temporal: debe cambiarla antes de confirmar el v\u00ednculo.';
    return '';
  }

  protected pedirVinculo(v: VinculoPorConfirmar): void {
    if (this.bloqueoVinculo(v)) return;
    this.confirmandoVinculo.set(v);
    this.verificadoVinculo.set(false);
    this.errorVinculo.set('');
    this.exito.set('');
  }

  protected cancelarVinculo(): void { this.confirmandoVinculo.set(null); }

  protected marcarVinculo(ev: Event): void {
    this.verificadoVinculo.set((ev.target as HTMLInputElement).checked);
    this.errorVinculo.set('');
  }

  protected async confirmarVinculo(): Promise<void> {
    const v = this.confirmandoVinculo();
    if (!v || this.trabajando()) return;
    if (!this.verificadoVinculo()) {
      this.errorVinculo.set('Verif\u00edquelo con la persona y marque la casilla antes de confirmar.');
      return;
    }
    this.error.set('');
    this.exito.set('');
    this.trabajando.set(true);
    try {
      await this.api.confirmarVinculo(RECURSO, v.usuarioId);
      this.exito.set(`V\u00ednculo de ${v.nombre} con ${v.persona} confirmado.`);
      this.confirmandoVinculo.set(null);
      await this.cargar();
    } catch (e) {
      if (!(e instanceof StepUpCancelado)) this.error.set(mensajePlanillas(e, 'confirmar v\u00ednculos'));
    } finally {
      this.trabajando.set(false);
    }
  }

  protected pedirSuspension(a: AccesoRegistrado): void {
    this.suspendiendo.set(a);
    this.motivo.set('');
    this.errorMotivo.set('');
    this.exito.set('');
  }

  protected cancelarSuspension(): void { this.suspendiendo.set(null); }

  protected async suspender(): Promise<void> {
    const a = this.suspendiendo();
    if (!a) return;
    const motivo = this.motivo().trim();
    if (!motivo) {
      this.errorMotivo.set('Indique el motivo de la suspensi\u00f3n.');
      return;
    }
    this.errorMotivo.set('');
    this.error.set('');
    this.trabajando.set(true);
    try {
      await this.api.revocar(RECURSO, a.usuarioId, a.accion, motivo);
      this.exito.set(`Acceso \u00ab${a.accion}\u00bb de ${a.nombre} suspendido.`);
      this.suspendiendo.set(null);
      await this.cargar();
    } catch (e) {
      this.errorMotivo.set(mensajePlanillas(e, 'suspender accesos'));
    } finally {
      this.trabajando.set(false);
    }
  }
}
