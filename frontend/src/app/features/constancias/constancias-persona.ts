import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ConstanciaMeta } from '@core/api/autoservicio.api';
import { ConstanciasApi } from '@core/api/constancias.api';
import { mensajeAccion } from '@core/api/errores-api';
import { Autorizacion } from '@core/auth/autorizacion';
import { MotivoFormComponent } from '@features/atestados/motivo-form';
import { TIPOS_CONSTANCIA } from './mis-constancias';

/** Constancias de una persona emitidas por RH: listar, emitir por tipo, descargar y anular (con motivo). */
@Component({
  selector: 'g360-constancias-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, MotivoFormComponent],
  templateUrl: './constancias-persona.html',
})
export class ConstanciasPersonaComponent implements OnInit {
  private readonly api = inject(ConstanciasApi);
  protected readonly auth = inject(Autorizacion);

  readonly personaId = input.required<number>();

  protected readonly tipos = TIPOS_CONSTANCIA;
  protected readonly constancias = signal<ConstanciaMeta[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  protected readonly tipo = signal('Laboral');
  protected readonly anulando = signal<ConstanciaMeta | null>(null);

  ngOnInit(): void {
    if (this.auth.tienePermiso('constancias.emitir')) void this.cargar();
  }

  protected textoTipo(t: string): string { return this.tipos.find(x => x.valor === t)?.texto ?? t; }

  protected async emitir(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      const c = await this.api.emitir(this.personaId(), this.tipo());
      this.exito.set(`Constancia ${c.numero} emitida. C\u00f3digo de verificaci\u00f3n: ${c.codigo}.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'emitir la constancia'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async descargar(c: ConstanciaMeta): Promise<void> {
    this.error.set('');
    try {
      await this.api.descargar(this.personaId(), c.id, `constancia-${c.numero}.pdf`);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'descargar la constancia'));
    }
  }

  protected async confirmarAnulacion(motivo: string): Promise<void> {
    const c = this.anulando();
    if (!c || this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.anular(this.personaId(), c.id, motivo);
      this.anulando.set(null);
      this.exito.set(`Constancia ${c.numero} anulada.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'anular la constancia'));
    } finally {
      this.enviando.set(false);
    }
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.constancias.set(await this.api.listar(this.personaId()));
    } catch (e) {
      this.error.set(mensajeAccion(e, 'consultar las constancias'));
    } finally {
      this.cargando.set(false);
    }
  }
}
