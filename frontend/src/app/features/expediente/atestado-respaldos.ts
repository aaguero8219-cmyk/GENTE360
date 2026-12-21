import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { DocumentoMeta, ExpedienteApi, tipoPlural } from '@core/api/expediente.api';
import { DocumentoCargaComponent } from './documento-carga';

/** Respaldos (documentos) amarrados a una fila de atestado, con carga de uno nuevo. */
@Component({
  selector: 'g360-atestado-respaldos',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DocumentoCargaComponent],
  templateUrl: './atestado-respaldos.html',
})
export class AtestadoRespaldosComponent implements OnInit {
  private readonly api = inject(ExpedienteApi);

  readonly personaId = input.required<number>();
  /** Tipo del atestado (singular o plural; se normaliza a plural). */
  readonly tipo = input.required<string>();
  readonly atestadoId = input.required<number>();

  protected readonly docs = signal<DocumentoMeta[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly adjuntando = signal(false);

  protected tipoEntidad(): string { return tipoPlural(this.tipo()); }

  ngOnInit(): void { void this.cargar(); }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try {
      this.docs.set(await this.api.documentosDeEntidad(this.personaId(), this.tipoEntidad(), this.atestadoId()));
    } catch {
      this.error.set('No se pudieron cargar los respaldos.');
    } finally {
      this.cargando.set(false);
    }
  }

  protected alSubir(): void {
    this.adjuntando.set(false);
    void this.cargar();
  }
}
