import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CreditoFiscal, MiPlanilla, PlanillasApi } from '@core/api/planillas.api';
import { StepUpCancelado } from '@core/api/errores-api';
import { HttpErrorResponse } from '@angular/common/http';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, fechaCr, mensajePlanillas, textoEstado } from './cifras';

/** Digitos de control del IBAN (modulo 97) sin pasar por number: la API vuelve a validarlo. */
export function ibanCrValido(texto: string): boolean {
  const iban = texto.replace(/[\s-]/g, '').toUpperCase();
  if (!/^CR\d{20}$/.test(iban)) return false;
  let resto = 0;
  for (const d of `${iban.slice(4)}1227${iban.slice(2, 4)}`) resto = (resto * 10 + Number(d)) % 97;
  return resto === 1;
}

/** 403 con {error:'vinculo_no_confirmado'}: el usuario aun no esta ligado a su persona por la custodia. */
function vinculoSinConfirmar(e: unknown): boolean {
  if (!(e instanceof HttpErrorResponse) || e.status !== 403) return false;
  const c = (e.error && typeof e.error === 'object' ? e.error : {}) as Record<string, unknown>;
  return c['error'] === 'vinculo_no_confirmado';
}

/** Autoservicio: la persona registra su cuenta (confirmando su clave) y sus creditos fiscales. Rigen cuando otra persona los aprueba. */
@Component({
  selector: 'g360-mi-planilla',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './mi-planilla.html',
})
export class MiPlanillaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly shell = inject(ShellService);

  protected readonly datos = signal<MiPlanilla | null>(null);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);
  /** La custodia aun no confirma el vinculo usuario-persona: la API responde 403 vinculo_no_confirmado. */
  protected readonly sinConfirmar = signal(false);

  protected readonly iban = signal('');
  protected readonly respaldoCuenta = signal('');
  protected readonly errorCuenta = signal('');

  protected readonly dependiente = signal('');
  protected readonly respaldoCredito = signal('');
  protected readonly desde = signal('');
  protected readonly errorCredito = signal('');

  protected readonly cerrando = signal<number | null>(null);
  protected readonly hasta = signal('');
  protected readonly errorCierre = signal('');

  protected readonly fecha = fechaCr;
  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;
  protected readonly dependientes = computed(() => this.datos()?.dependientes ?? []);

  ngOnInit(): void {
    this.shell.migas.set(['Autoservicio', 'Mi planilla']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.datos.set(await this.api.miPlanilla());
    } catch (e) {
      if (vinculoSinConfirmar(e)) this.sinConfirmar.set(true);
      else this.error.set(mensajePlanillas(e, 'ver sus datos de planilla'));
    }
  }

  protected async registrarCuenta(): Promise<void> {
    if (!ibanCrValido(this.iban())) {
      this.errorCuenta.set('Revise la cuenta: debe iniciar con CR y tener 20 d\u00edgitos.');
      return;
    }
    if (!this.respaldoCuenta().trim()) {
      this.errorCuenta.set('Indique el documento que demuestra que la cuenta es suya.');
      return;
    }
    await this.enviar(this.errorCuenta, 'registrar la cuenta', async () => {
      await this.api.registrarCuenta(this.iban().trim(), this.respaldoCuenta().trim());
      this.iban.set('');
      this.respaldoCuenta.set('');
      return 'Cuenta registrada. Regir\u00e1 cuando otra persona la apruebe.';
    });
  }

  protected async declarar(): Promise<void> {
    const d = this.dependientes()[Number(this.dependiente())];
    if (this.dependiente() === '' || !d || !this.respaldoCredito().trim() || !this.desde()) {
      this.errorCredito.set('Elija el dependiente e indique el documento de respaldo y la fecha.');
      return;
    }
    await this.enviar(this.errorCredito, 'solicitar el cr\u00e9dito', async () => {
      await this.api.declararCredito(d, this.respaldoCredito().trim(), this.desde());
      this.dependiente.set('');
      this.respaldoCredito.set('');
      this.desde.set('');
      return 'Cr\u00e9dito solicitado. Se aplicar\u00e1 cuando otra persona lo apruebe.';
    });
  }

  protected abrirCierre(c: CreditoFiscal): void {
    this.cerrando.set(c.id);
    this.hasta.set('');
    this.errorCierre.set('');
  }

  protected async cerrar(c: CreditoFiscal): Promise<void> {
    if (!this.hasta()) {
      this.errorCierre.set('Indique desde qu\u00e9 fecha deja de aplicarse.');
      return;
    }
    await this.enviar(this.errorCierre, 'terminar el cr\u00e9dito', async () => {
      await this.api.cerrarCredito(c.id, this.hasta());
      this.cerrando.set(null);
      return 'Cr\u00e9dito terminado en la fecha indicada.';
    });
  }

  private async enviar(destino: { set(v: string): void }, accion: string, hacer: () => Promise<string>): Promise<void> {
    destino.set('');
    this.exito.set('');
    this.enviando.set(true);
    try {
      this.exito.set(await hacer());
      await this.cargar();
    } catch (e) {
      // Cancelar la confirmacion de clave no es un error: se conserva lo escrito.
      if (vinculoSinConfirmar(e)) this.sinConfirmar.set(true);
      else if (!(e instanceof StepUpCancelado)) destino.set(mensajePlanillas(e, accion));
    } finally {
      this.enviando.set(false);
    }
  }
}
