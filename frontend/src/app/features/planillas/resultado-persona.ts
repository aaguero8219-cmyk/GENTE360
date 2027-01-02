import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { DetalleResultado, PlanillasApi } from '@core/api/planillas.api';
import { ShellService } from '@shared/layout/shell.service';
import { colones, decimalAPorcentaje, mensajePlanillas } from './cifras';

const GRUPOS: Record<string, string> = {
  Pago: 'Pagos', CargaPersona: 'Cargas de la persona', Renta: 'Renta', Rebajo: 'Rebajas', CargaPatronal: 'Cargas patronales',
};

/** Resultado explicado de una persona en una corrida: cada linea con su base, su tasa y la frase que la justifica. */
@Component({
  selector: 'g360-planillas-resultado-persona',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  templateUrl: './resultado-persona.html',
  styles: [`.num{text-align:right;white-space:nowrap}`],
})
export class ResultadoPersonaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly d = signal<DetalleResultado | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');

  protected readonly c = colones;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Prec\u00e1lculo', 'Resultado']);
    void this.cargar();
  }

  protected estadoCorrida(e: string): string {
    const m: Record<string, string> = { Pendiente: 'pendiente', EnProceso: 'en proceso', Terminada: 'terminada', Sustituida: 'sustituida por una corrida posterior', Anulada: 'anulada', Fallida: 'fallida' };
    return m[e] ?? e;
  }

  protected titulo(clase: string): string { return GRUPOS[clase] ?? clase; }

  /** La tasa llega como decimal ("0.0433") y se muestra como porcentaje ("4.33 %"), moviendo el punto sobre el texto. */
  protected tasa(t: string | null): string { return t === null ? '' : `${decimalAPorcentaje(t)} %`; }

  private async cargar(): Promise<void> {
    try {
      const d = await this.api.resultado(Number(this.ruta.snapshot.paramMap.get('id')));
      this.d.set(d);
      this.shell.migas.set(['Planillas', 'Prec\u00e1lculo', d.nombre]);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver el resultado'));
    } finally {
      this.cargando.set(false);
    }
  }
}
