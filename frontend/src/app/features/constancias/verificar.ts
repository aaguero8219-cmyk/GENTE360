import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { ConstanciasPublicoApi, VerificacionPublica } from '@core/api/constancias-publico.api';

/** Pagina PUBLICA (sin sesion) a la que apunta el QR de la constancia: confirma su autenticidad. */
@Component({
  selector: 'g360-verificar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './verificar.html',
  styles: `
    :host { display: block; min-height: 100vh; background: #f4f6fb; padding: 32px 16px; box-sizing: border-box; }
    .caja { max-width: 560px; margin: 0 auto; background: #fff; border-radius: 12px; padding: 28px; box-shadow: 0 2px 12px rgba(0,0,0,.08); }
    h1 { font-size: 20px; margin: 0 0 16px; }
    .sello { padding: 12px 14px; border-radius: 8px; font-weight: 600; margin-bottom: 16px; }
    .ok { background: #e6f6ec; color: #14532d; }
    .mal { background: #fdecec; color: #7f1d1d; }
    .aviso { background: #fff4e0; color: #7c4a03; }
    dl { margin: 0; display: grid; grid-template-columns: 140px 1fr; gap: 8px 12px; }
    dt { color: #64748b; }
    dd { margin: 0; word-break: break-word; }
    .mono { font-family: ui-monospace, monospace; font-size: 12px; }
  `,
})
export class VerificarComponent implements OnInit {
  private readonly ruta = inject(ActivatedRoute);
  private readonly api = inject(ConstanciasPublicoApi);

  protected readonly codigo = signal('');
  protected readonly cargando = signal(true);
  protected readonly error = signal(false);
  protected readonly resultado = signal<VerificacionPublica | null>(null);

  ngOnInit(): void {
    const codigo = this.ruta.snapshot.paramMap.get('codigo') ?? '';
    this.codigo.set(codigo);
    void this.consultar(codigo);
  }

  protected anulada(r: VerificacionPublica): boolean { return r.estado === 'Anulada'; }

  private async consultar(codigo: string): Promise<void> {
    try {
      this.resultado.set(codigo ? await this.api.verificar(codigo) : null);
    } catch {
      this.error.set(true);
    } finally {
      this.cargando.set(false);
    }
  }
}
