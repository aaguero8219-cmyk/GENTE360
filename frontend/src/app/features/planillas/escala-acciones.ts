import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { textoClaseMovimiento, textoEstadoAccion, textoResultadoSalario } from '@core/api/acciones-personal.api';
import { AccionesEscala, NoGeneradaEscala, PlanillasApi, textoMotivoNoGenerada } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { colonesTexto, fechaCr, mensajePlanillas } from './cifras';

/**
 * Pestana "Acciones de personal" de una escala aprobada (Inc 38): avance, una fila por persona con su salario anterior y
 * nuevo, y las personas a las que no se les pudo generar la accion. Generar exige planilla.calcular (la API autoriza).
 * Los montos solo se muestran tal como llegan de la API; no se guardan en ningun otro lado.
 */
@Component({
  selector: 'g360-escala-acciones',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './escala-acciones.html',
})
export class EscalaAccionesComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);

  readonly escalaId = input.required<number>();

  protected readonly datos = signal<AccionesEscala | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly ocupado = signal(false);
  /**
   * Personas cuya accion rechazo la base en la ultima generacion (error_al_generar). Solo las informa la respuesta de "Generar
   * acciones": al recargar, la pestana las vuelve a ver como generables, asi que el aviso se conserva hasta el proximo intento.
   */
  protected readonly fallidas = signal<NoGeneradaEscala[]>([]);
  protected readonly motivo = textoMotivoNoGenerada;

  protected readonly clase = textoClaseMovimiento;
  protected readonly estado = textoEstadoAccion;
  protected readonly resultado = textoResultadoSalario;
  protected readonly colones = colonesTexto;
  protected readonly fecha = fechaCr;
  protected readonly cifras = [
    { k: 'generadas', t: 'Generadas' }, { k: 'pendientesEnviar', t: 'Pendientes de enviar' }, { k: 'enFirma', t: 'En firma' },
    { k: 'pendientesAplicar', t: 'Pendientes de aplicar' }, { k: 'aplicadas', t: 'Aplicadas' }, { k: 'anuladas', t: 'Anuladas' },
  ] as const;

  ngOnInit(): void { void this.cargar(); }

  protected puedeGenerar(): boolean { return !!this.datos()?.generable && this.auth.tienePermiso('planilla.calcular'); }

  protected async generar(): Promise<void> {
    if (!this.puedeGenerar() || this.ocupado()) return;
    this.error.set('');
    this.exito.set('');
    this.fallidas.set([]);
    this.ocupado.set(true);
    try {
      const r = await this.api.generarAccionesEscala(this.escalaId());
      this.exito.set(r.generadas === 1 ? 'Se gener\u00f3 1 acci\u00f3n.' : `Se generaron ${r.generadas} acciones.`);
      this.fallidas.set(r.personasFallidas ?? []);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'generar las acciones de la escala'));
      this.ocupado.set(false);
      return;
    }
    this.ocupado.set(false);
    await this.cargar();
    if (this.error()) this.exito.set('');
  }

  protected async cargar(): Promise<void> {
    this.error.set('');
    this.cargando.set(true);
    try {
      this.datos.set(await this.api.accionesEscala(this.escalaId()));
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las acciones de la escala'));
    } finally {
      this.cargando.set(false);
    }
  }
}
