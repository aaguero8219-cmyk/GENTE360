import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AutoservicioApi, ConstanciaMeta } from '@core/api/autoservicio.api';
import { mensajeAccion } from '@core/api/errores-api';
import { ShellService } from '@shared/layout/shell.service';

export const TIPOS_CONSTANCIA: { valor: string; texto: string }[] = [
  { valor: 'Laboral', texto: 'Laboral' },
  { valor: 'Salarial', texto: 'Salarial' },
  { valor: 'TiempoLaborado', texto: 'Tiempo laborado' },
];

/** Autoservicio de constancias: emitir por tipo, listar las propias y descargar el PDF. */
@Component({
  selector: 'g360-mis-constancias',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './mis-constancias.html',
})
export class MisConstanciasComponent implements OnInit {
  private readonly api = inject(AutoservicioApi);
  private readonly shell = inject(ShellService);

  protected readonly tipos = TIPOS_CONSTANCIA;
  protected readonly constancias = signal<ConstanciaMeta[]>([]);
  protected readonly cargando = signal(true);
  protected readonly sinPersona = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly tipo = signal('Laboral');

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mis constancias']);
    void this.cargar();
  }

  protected textoTipo(t: string): string { return this.tipos.find(x => x.valor === t)?.texto ?? t; }

  protected async emitir(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const c = await this.api.emitirConstancia(this.tipo());
      this.exito.set(`Constancia ${c.numero} emitida. C\u00f3digo de verificaci\u00f3n: ${c.codigo}.`);
      this.enviando.set(false);
      await this.cargar();
    } catch (e) {
      this.manejar(e, 'emitir la constancia');
      this.enviando.set(false);
    }
  }

  protected async descargar(c: ConstanciaMeta): Promise<void> {
    this.error.set('');
    try {
      await this.api.descargarConstancia(c.id, `constancia-${c.numero}.pdf`);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'descargar la constancia'));
    }
  }

  private manejar(e: unknown, accion: string): void {
    if (e instanceof HttpErrorResponse && e.status === 409) this.sinPersona.set(true);
    else this.error.set(mensajeAccion(e, accion));
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.constancias.set(await this.api.misConstancias());
      this.sinPersona.set(false);
    } catch (e) {
      this.manejar(e, 'consultar sus constancias');
    } finally {
      this.cargando.set(false);
    }
  }
}
