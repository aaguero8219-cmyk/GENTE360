import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EsquemaSalarial, PersonaPlanilla, PersonaPlanillaDetalle, PlanillasApi } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, fechaCr, mensajePlanillas, textoEstado } from './cifras';

const TAMANO = 50;

/** Personas de planilla (HU-PLA-08): que tiene cada una y propuesta de su esquema salarial (planilla.calcular). */
@Component({
  selector: 'g360-planillas-personas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './personas.html',
})
export class PersonasPlanillaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly personas = signal<PersonaPlanilla[]>([]);
  protected readonly total = signal(0);
  protected readonly pagina = signal(1);
  protected readonly busqueda = signal('');
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly hayMas = computed(() => this.pagina() * TAMANO < this.total());

  protected readonly detalle = signal<PersonaPlanillaDetalle | null>(null);
  protected readonly pendiente = computed(() => this.detalle()?.perfiles.some((p) => p.estado === 'Propuesto') ?? false);
  protected readonly esquema = signal('');
  protected readonly respaldo = signal('');
  protected readonly desde = signal('');
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  protected readonly fecha = fechaCr;
  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Personas de planilla']);
    void this.cargar(1);
  }

  protected puedeProponer(): boolean { return this.auth.tienePermiso('planilla.calcular'); }

  protected async cargar(pagina: number): Promise<void> {
    this.error.set('');
    this.cargando.set(true);
    try {
      const r = await this.api.personas(this.busqueda().trim(), pagina);
      this.personas.set(r.personas);
      this.total.set(r.total);
      this.pagina.set(r.pagina);
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver las personas de planilla'));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async abrir(id: number, conservarAviso = false): Promise<void> {
    this.error.set('');
    if (!conservarAviso) this.exito.set('');
    this.errorForm.set('');
    try {
      const d = await this.api.persona(id);
      this.detalle.set(d);
      this.esquema.set(d.esquemaSugerido ?? '');
      this.respaldo.set('');
      this.desde.set('');
      window.scrollTo?.({ top: 0 }); // el detalle abre sobre la lista
    } catch (e) {
      this.error.set(mensajePlanillas(e, 'ver los datos de planilla de la persona'));
    }
  }

  protected async proponer(): Promise<void> {
    const d = this.detalle();
    if (!d || !this.puedeProponer()) return;
    this.errorForm.set('');
    if (!this.esquema() || !this.respaldo().trim() || !this.desde()) {
      this.errorForm.set('Elija el esquema e indique el documento de respaldo y la fecha de rige.');
      return;
    }
    this.enviando.set(true);
    try {
      await this.api.proponerPerfil(d.id, this.esquema() as EsquemaSalarial, this.respaldo().trim(), this.desde());
      this.exito.set('Esquema propuesto. Otra persona debe aprobarlo.');
      await Promise.all([this.abrir(d.id, true), this.cargar(this.pagina())]);
    } catch (e) {
      this.errorForm.set(mensajePlanillas(e, 'proponer el esquema salarial'));
    } finally {
      this.enviando.set(false);
    }
  }
}
