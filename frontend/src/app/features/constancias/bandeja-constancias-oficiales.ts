import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ConstanciasOficialesApi, SolicitudConstanciaOficial } from '@core/api/constancias-oficiales.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';
import { TIPOS_CONSTANCIA } from './mis-constancias';

/** Bandeja de RH: solicitudes de constancia oficial pendientes; emitir y firmar (abre RUBRICA) o rechazar. */
@Component({
  selector: 'g360-bandeja-constancias-oficiales',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './bandeja-constancias-oficiales.html',
})
export class BandejaConstanciasOficialesComponent implements OnInit {
  private readonly api = inject(ConstanciasOficialesApi);
  private readonly shell = inject(ShellService);

  protected readonly filas = signal<SolicitudConstanciaOficial[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly rechazando = signal<number | null>(null);
  protected readonly motivo = signal('');
  /** Se llena si el navegador bloque\u00f3 la ventana de R\u00daBRICA: se ofrece la urlFirma como enlace. */
  protected readonly enlaceFirma = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Constancias oficiales']);
    void this.cargar();
  }

  protected textoTipo(t: string): string { return TIPOS_CONSTANCIA.find(x => x.valor === t)?.texto ?? t; }

  protected async emitir(s: SolicitudConstanciaOficial): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enlaceFirma.set('');
    this.enviando.set(true);
    try {
      const r = await this.api.emitir(s.id);
      this.filas.update(fs => fs.map(f => (f.id === s.id ? { ...f, estado: 'EnFirma' } : f)));
      // window.open con 'noopener' devuelve null aunque abra bien: se abre sin el feature y se corta el opener a mano.
      const w = window.open(r.urlFirma, '_blank');
      if (w) {
        w.opener = null;
        this.exito.set('Se abri\u00f3 R\u00daBRICA para firmar la constancia. Al terminar, el PDF quedar\u00e1 disponible para el funcionario.');
      } else {
        this.enlaceFirma.set(r.urlFirma);
      }
    } catch (e) {
      this.error.set(mensajeAccion(e, 'emitir la constancia'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirRechazo(s: SolicitudConstanciaOficial): void {
    this.rechazando.set(s.id);
    this.motivo.set('');
  }

  protected cancelarRechazo(): void { this.rechazando.set(null); }

  protected async confirmarRechazo(): Promise<void> {
    const id = this.rechazando();
    if (id === null || this.enviando()) return;
    if (!this.motivo().trim()) { this.error.set('El motivo del rechazo es obligatorio.'); return; }
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.rechazar(id, this.motivo().trim());
      this.filas.update(fs => fs.filter(f => f.id !== id));
      this.rechazando.set(null);
      this.exito.set('Solicitud rechazada.');
    } catch (e) {
      this.error.set(mensajeAccion(e, 'rechazar la solicitud'));
    } finally {
      this.enviando.set(false);
    }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.filas.set(await this.api.bandeja());
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar la bandeja'));
    } finally {
      this.cargando.set(false);
    }
  }
}
