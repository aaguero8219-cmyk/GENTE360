import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Parametro, PlanillasApi, PropuestaParametro, ResultadoImportacion } from '@core/api/planillas.api';
import { SesionStore } from '@core/auth/sesion.store';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, esPropia, mensajePlanillas, textoEstado, textoValor } from './cifras';
import { PropuestaParametroComponent } from './propuesta-parametro';

/**
 * Normativa nacional de planillas (solo administracion de la plataforma): tasas CCSS, tramos de renta y montos de ley.
 * Doble aprobacion: quien propone no aprueba ni rechaza (la API lo impide con 403; aqui ni se ofrece el boton).
 */
@Component({
  selector: 'g360-planillas-normativa',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, PropuestaParametroComponent],
  templateUrl: './normativa.html',
})
export class NormativaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly sesion = inject(SesionStore);
  private readonly shell = inject(ShellService);

  protected readonly items = signal<Parametro[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly resolviendo = signal<number | null>(null);
  protected readonly filtro = signal('');
  protected readonly textoImportar = signal('');
  protected readonly errorImportar = signal('');
  protected readonly importando = signal(false);
  protected readonly resultado = signal<ResultadoImportacion | null>(null);

  protected readonly visibles = computed(() => {
    const f = this.filtro().trim().toUpperCase();
    return f ? this.items().filter((p) => p.codigo.includes(f)) : this.items();
  });

  protected readonly valor = textoValor;
  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;

  /** Envio del formulario hijo: propone y recarga; los errores los muestra el formulario. */
  protected readonly proponer = async (p: PropuestaParametro): Promise<void> => {
    await this.api.proponerNacional(p);
    await this.cargar();
  };

  ngOnInit(): void {
    this.shell.migas.set(['Plataforma', 'Normativa de planillas']);
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.items.set(await this.api.normativa());
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver la normativa de planillas'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected propia(p: Parametro): boolean { return esPropia(p.propuestoPor, this.sesion.usuario()?.sub); }

  protected async resolver(p: Parametro, aprobar: boolean): Promise<void> {
    this.error.set('');
    this.exito.set('');
    this.resolviendo.set(p.id);
    try {
      await (aprobar ? this.api.aprobarNacional(p.id) : this.api.rechazarNacional(p.id));
      this.exito.set(`${p.codigo}: propuesta ${aprobar ? 'aprobada' : 'rechazada'}.`);
      await this.cargar();
    } catch (e) {
      this.error.set(mensajePlanillas(e, aprobar ? 'aprobar par\u00e1metros' : 'rechazar par\u00e1metros'));
    } finally {
      this.resolviendo.set(null);
    }
  }

  /** Importa una lista JSON de propuestas (todo o nada en la API; las ya existentes se omiten). */
  protected async importar(): Promise<void> {
    this.errorImportar.set('');
    this.resultado.set(null);
    let lista: unknown;
    try {
      lista = JSON.parse(this.textoImportar());
    } catch {
      this.errorImportar.set('El texto no es JSON v\u00e1lido.');
      return;
    }
    if (!Array.isArray(lista) || lista.length === 0) {
      this.errorImportar.set('Pegue una lista JSON con al menos una propuesta.');
      return;
    }
    this.importando.set(true);
    try {
      this.resultado.set(await this.api.importarNacionales(lista as PropuestaParametro[]));
      this.textoImportar.set('');
      await this.cargar();
    } catch (e) {
      this.errorImportar.set(mensajePlanillas(e, 'importar par\u00e1metros'));
    } finally {
      this.importando.set(false);
    }
  }
}
