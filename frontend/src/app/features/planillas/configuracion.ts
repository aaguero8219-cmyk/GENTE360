import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CambioConfiguracion, ConfiguracionPlanilla, FrecuenciaPago, PendientePlanilla, PlanillasApi, RevisorPlanilla, TipoInstitucionPublica,
} from '@core/api/planillas.api';
import { ShellService } from '@shared/layout/shell.service';
import { mensajePlanillas } from './cifras';

const VACIA: ConfiguracionPlanilla = {
  tipoInstitucion: null, aguinaldoMesInicio: null, aguinaldoValidado: false, frecuenciaPago: null, redondeoDecimales: null,
  adelantoQuincenal: false, responsableCreditosId: null, responsableCreditos: null,
};

/**
 * Configuracion de planilla de la institucion (tipo, periodo del aguinaldo, frecuencia de pago, adelanto, redondeo, responsable de creditos) y lista de lo
 * que falta para operar. La ruta exige planilla.configurar. Se envia solo lo que cambio: lo enviado queda validado.
 */
@Component({
  selector: 'g360-planillas-configuracion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './configuracion.html',
})
export class ConfiguracionPlanillaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly shell = inject(ShellService);

  protected readonly tipos: { v: TipoInstitucionPublica; t: string }[] = [
    { v: 'GobiernoCentral', t: 'Gobierno central' }, { v: 'Autonoma', t: 'Instituci\u00f3n aut\u00f3noma' },
    { v: 'Semiautonoma', t: 'Instituci\u00f3n semiaut\u00f3noma' }, { v: 'Municipalidad', t: 'Municipalidad' },
  ];
  protected readonly frecuencias: { v: FrecuenciaPago; t: string }[] = [
    { v: 'Semanal', t: 'Semanal' }, { v: 'Bisemanal', t: 'Bisemanal' }, { v: 'Quincenal', t: 'Quincenal' }, { v: 'Mensual', t: 'Mensual' },
  ];
  protected readonly meses = ['Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio', 'Julio', 'Agosto', 'Setiembre', 'Octubre',
    'Noviembre', 'Diciembre'].map((t, i) => ({ v: String(i + 1), t }));

  /** Lo guardado (para enviar solo los cambios). */
  private readonly guardada = signal<ConfiguracionPlanilla>(VACIA);
  protected readonly validado = signal(false);
  protected readonly tipo = signal('');
  protected readonly mes = signal('');
  protected readonly frecuencia = signal('');
  protected readonly redondeo = signal('');
  protected readonly adelanto = signal('no');
  protected readonly responsable = signal('');
  protected readonly revisores = signal<RevisorPlanilla[]>([]);

  protected readonly pendientes = signal<PendientePlanilla[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Configuraci\u00f3n']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const [c, p, r] = await Promise.all([this.api.configuracion(), this.api.pendientes(), this.api.revisores()]);
      this.revisores.set(r ?? []);
      this.aplicar(c ?? VACIA);
      this.pendientes.set(p ?? []);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver la configuraci\u00f3n de planilla'));
    } finally {
      this.cargando.set(false);
    }
  }

  private aplicar(c: ConfiguracionPlanilla): void {
    this.guardada.set(c);
    this.validado.set(c.aguinaldoValidado);
    this.tipo.set(c.tipoInstitucion ?? '');
    this.mes.set(c.aguinaldoMesInicio === null ? '' : String(c.aguinaldoMesInicio));
    this.frecuencia.set(c.frecuenciaPago ?? '');
    this.adelanto.set(c.adelantoQuincenal ? 'si' : 'no');
    this.responsable.set(c.responsableCreditosId === null ? '' : String(c.responsableCreditosId));
    this.redondeo.set(c.redondeoDecimales === null ? '' : String(c.redondeoDecimales));
  }

  /** Solo los campos que cambiaron respecto de lo guardado (null = sin cambio en la API). */
  private cambios(): CambioConfiguracion {
    const g = this.guardada();
    const c: CambioConfiguracion = {};
    if (this.tipo() && this.tipo() !== (g.tipoInstitucion ?? '')) c.tipoInstitucion = this.tipo() as TipoInstitucionPublica;
    if (this.mes() && this.mes() !== String(g.aguinaldoMesInicio ?? '')) c.aguinaldoMesInicio = Number(this.mes());
    if (this.frecuencia() && this.frecuencia() !== (g.frecuenciaPago ?? '')) c.frecuenciaPago = this.frecuencia() as FrecuenciaPago;
    if (this.redondeo() !== '' && this.redondeo() !== String(g.redondeoDecimales ?? '')) c.redondeoDecimales = Number(this.redondeo());
    if (this.frecuencia() === 'Mensual' && (this.adelanto() === 'si') !== g.adelantoQuincenal) c.adelantoQuincenal = this.adelanto() === 'si';
    if (this.responsable() && this.responsable() !== String(g.responsableCreditosId ?? '')) c.responsableCreditosId = Number(this.responsable());
    return c;
  }

  /** La designada que ya no puede revisar no esta en la lista: se muestra igual para que se note. */
  protected responsableAusente(): { id: number; nombre: string } | null {
    const g = this.guardada();
    return g.responsableCreditosId !== null && !this.revisores().some((r) => r.id === g.responsableCreditosId) 
      ? { id: g.responsableCreditosId, nombre: g.responsableCreditos ?? 'Usuario anterior' } : null;
  }

  protected guardar(): Promise<void> {
    const c = this.cambios();
    if (Object.keys(c).length === 0) {
      this.error.set('');
      this.exito.set('No hay cambios por guardar.');
      return Promise.resolve();
    }
    return this.enviar(c, 'Configuraci\u00f3n guardada.');
  }

  /** Confirma el periodo de aguinaldo que propuso el paquete institucional. */
  protected validarPeriodo(): Promise<void> {
    return this.enviar({ aguinaldoMesInicio: Number(this.mes()) }, 'Periodo del aguinaldo validado.');
  }

  private async enviar(c: CambioConfiguracion, ok: string): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      this.aplicar(await this.api.guardarConfiguracion(c));
      this.exito.set(ok);
    } catch (e) {
      // Se conserva lo elegido en el formulario; solo se informa el motivo.
      this.error.set(mensajePlanillas(e, 'configurar la planilla'));
      return;
    } finally {
      this.enviando.set(false);
    }
    try {
      this.pendientes.set(await this.api.pendientes());
    } catch { /* lo guardado ya quedo; la lista se refresca al volver a entrar */ }
  }
}
