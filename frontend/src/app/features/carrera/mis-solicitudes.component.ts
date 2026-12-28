import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { CarreraService, MiSolicitud } from './carrera.service';
import { fechaCR, numeroCR } from './formato';

const ESTADOS: Record<string, { texto: string; clase: string }> = {
  Recibida: { texto: 'Recibida', clase: 'b-in' }, EnEstudio: { texto: 'En estudio', clase: 'b-in' }, Devuelta: { texto: 'Devuelta para corregir', clase: 'b-av' },
  EnFirma: { texto: 'En firma', clase: 'b-in' }, Resuelta: { texto: 'Aprobada', clase: 'b-ok' }, Denegada: { texto: 'Denegada', clase: 'b-er' },
};

/** Seguimiento de las solicitudes de carrera propias: estado, devoluciones (corregir y reenviar), denegatorias (recurso) y puntos otorgados. */
@Component({
  selector: 'g360-mis-solicitudes-carrera',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  templateUrl: './mis-solicitudes.component.html',
})
export class MisSolicitudesCarreraComponent implements OnInit {
  private readonly api = inject(CarreraService);
  private readonly shell = inject(ShellService);

  protected readonly solicitudes = signal<MiSolicitud[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly fecha = fechaCR;
  protected readonly num = numeroCR;

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis solicitudes de carrera']);
    void this.cargar();
  }

  protected estado(e: string): { texto: string; clase: string } { return ESTADOS[e] ?? { texto: e, clase: 'b-gris' }; }
  /** Atestados que aun no estan verificados: quien estudia no podra aprobar hasta que lo esten. */
  protected porVerificar(s: MiSolicitud): string[] { return s.atestados.filter((a) => a.estadoVerificacion !== 'Verificado').map((a) => a.nombre); }

  private async cargar(): Promise<void> {
    try { this.solicitudes.set(await this.api.misSolicitudes()); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar sus solicitudes')); } finally { this.cargando.set(false); }
  }

  protected async reenviar(s: MiSolicitud): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set('');
    this.aviso.set('');
    try {
      const r = await this.api.reenviar(s.id);
      this.aviso.set(`Solicitud ${s.numero} reenviada. ` + (r.reciboConservado ? 'Conserva su fecha de recibo original.' : `Nueva fecha de recibo: ${fechaCR(r.fechaRecibo)}.`));
      await this.cargar();
    } catch (e) { this.error.set(mensajeAccion(e, 'reenviar la solicitud')); } finally { this.enviando.set(false); }
  }
}
