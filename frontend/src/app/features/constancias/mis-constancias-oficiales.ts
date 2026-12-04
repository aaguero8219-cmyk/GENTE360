import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ConstanciasOficialesApi, SolicitudConstanciaOficial } from '@core/api/constancias-oficiales.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { TIPOS_CONSTANCIA } from './mis-constancias';

const ESTADOS: Record<string, string> = {
  Solicitada: 'Solicitada', EnFirma: 'En firma', Firmada: 'Firmada', Rechazada: 'Rechazada',
};

/** Autoservicio de constancias oficiales: solicitar, ver el estado y descargar el PDF firmado. */
@Component({
  selector: 'g360-mis-constancias-oficiales',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './mis-constancias-oficiales.html',
})
export class MisConstanciasOficialesComponent implements OnInit {
  private readonly api = inject(ConstanciasOficialesApi);
  private readonly shell = inject(ShellService);

  protected readonly tipos = TIPOS_CONSTANCIA;
  protected readonly solicitudes = signal<SolicitudConstanciaOficial[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly tipo = signal('Laboral');

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Constancias oficiales']);
    void this.cargar();
  }

  protected textoTipo(t: string): string { return this.tipos.find(x => x.valor === t)?.texto ?? t; }
  protected textoEstado(e: string): string { return ESTADOS[e] ?? e; }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.solicitar(this.tipo());
      this.exito.set('Solicitud enviada. Gesti\u00f3n Humana la emitir\u00e1 y firmar\u00e1 digitalmente.');
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.manejar(e, 'solicitar la constancia');
      this.enviando.set(false);
    }
  }

  protected async descargar(s: SolicitudConstanciaOficial): Promise<void> {
    this.error.set('');
    try {
      await this.api.descargar(s.id, `constancia-oficial-${s.id}.pdf`);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'descargar la constancia'));
    }
  }

  private manejar(e: unknown, accion: string): void {
    if (e instanceof HttpErrorResponse && e.status === 409 && !(e.error?.error)) this.sinPersona.set(true);
    else this.error.set(mensajeAccion(e, accion));
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.solicitudes.set(await this.api.mias());
      this.sinPersona.set(false);
    } catch (e) {
      this.manejar(e, 'consultar sus constancias');
    } finally {
      this.cargando.set(false);
    }
  }
}
