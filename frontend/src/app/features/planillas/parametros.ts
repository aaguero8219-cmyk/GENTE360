import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ParametroInstitucion, ParametroVigente, PlanillasApi, PropuestaParametro } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, esPropia, mensajePlanillas, textoEstado, textoValor } from './cifras';
import { PropuestaParametroComponent } from './propuesta-parametro';

/**
 * Parametros de planilla de la institucion: excepciones a los valores nacionales. Proponer exige planilla.configurar y
 * aprobar o rechazar planilla.revisar (y ser otra persona que quien propuso). Donde no hay excepcion aprobada vigente,
 * rige el valor nacional.
 */
@Component({
  selector: 'g360-planillas-parametros',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, PropuestaParametroComponent],
  templateUrl: './parametros.html',
})
export class ParametrosComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<ParametroInstitucion[]>([]);
  /** Valores que rigen en la fecha consultada (vacia = hoy), con su origen. */
  protected readonly vigentes = signal<ParametroVigente[]>([]);
  protected readonly fecha = signal('');
  protected readonly errorVigentes = signal('');
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly resolviendo = signal<number | null>(null);

  protected readonly valor = textoValor;
  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;

  protected readonly proponer = async (p: PropuestaParametro): Promise<void> => {
    await this.api.proponerExcepcion(p);
    await this.cargar();
  };

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Par\u00e1metros']);
    void this.cargar();
  }

  protected puedeConfigurar(): boolean { return this.auth.tienePermiso('planilla.configurar'); }
  protected puedeRevisar(): boolean { return this.auth.tienePermiso('planilla.revisar'); }
  protected propia(p: ParametroInstitucion): boolean { return esPropia(p.propuestoPor, this.sesion.usuario()?.sub); }

  protected origen(o: string): string { return o === 'Institucion' ? 'Instituci\u00f3n' : 'Nacional'; }

  /** Excepciones y valores vigentes en paralelo; cada lista informa su propio error. */
  private async cargar(): Promise<void> {
    await Promise.all([this.cargarExcepciones(), this.cargarVigentes()]);
  }

  private async cargarExcepciones(): Promise<void> {
    try {
      this.items.set(await this.api.excepciones());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver los par\u00e1metros de planilla'));
    } finally {
      this.cargando.set(false);
    }
  }

  /** Relee los valores vigentes en la fecha elegida (sin fecha: hoy). */
  protected async cargarVigentes(): Promise<void> {
    this.errorVigentes.set('');
    try {
      this.vigentes.set(await this.api.vigentes(this.fecha() || undefined));
    } catch (e) {
      this.errorVigentes.set(mensajePlanillas(e, 'ver los valores vigentes'));
    }
  }

  protected async resolver(p: ParametroInstitucion, aprobar: boolean): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.resolviendo.set(p.id);
    try {
      await (aprobar ? this.api.aprobarExcepcion(p.id) : this.api.rechazarExcepcion(p.id));
      this.exito.set(`${p.codigo}: propuesta ${aprobar ? 'aprobada' : 'rechazada'}.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajePlanillas(e, aprobar ? 'aprobar par\u00e1metros' : 'rechazar par\u00e1metros'));
    } finally {
      this.resolviendo.set(null);
    }
  }
}
