import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ComponentePlus, EsquemaSalarial, PersonaPlanilla, PersonaPlanillaDetalle, PlanillasApi, Plus } from '@core/api/planillas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';
import { claseEstado, fechaCr, mensajePlanillas, montoValido, textoEstado } from './cifras';

const TAMANO = 50;

/** Personas de planilla (HU-PLA-08): que tiene cada una y propuesta de su esquema salarial (planilla.calcular). */
@Component({
  selector: 'g360-planillas-personas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  templateUrl: './personas.html',
  styles: [`.err{color:var(--error);font-size:11.5px;margin-top:6px}`],
})
export class PersonasPlanillaComponent implements OnInit {
  private readonly api = inject(PlanillasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly personas = signal<PersonaPlanilla[]>([]);
  protected readonly total = signal(0);
  protected readonly pagina = signal(1);
  protected readonly busqueda = signal('');
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly hayMas = computed(() => this.pagina() * TAMANO < this.total());

  private pedido = 0;
  protected readonly detalle = signal<PersonaPlanillaDetalle | null>(null);
  protected readonly pendiente = computed(() => this.detalle()?.perfiles.some((p) => p.estado === 'Propuesto') ?? false);
  protected readonly esquema = signal('');
  protected readonly respaldo = signal('');
  protected readonly desde = signal('');
  protected readonly errorForm = signal('');
  protected readonly enviando = signal(false);

  // Pluses reconocidos (se cargan aparte, al abrir el detalle).
  protected readonly componentes = signal<ComponentePlus[]>([]);
  protected readonly errorComponentes = signal('');
  protected readonly formPlus = signal(false);
  protected readonly pluses = signal<Plus[]>([]);
  protected readonly coPlus = signal('');
  protected readonly coCantidad = signal('');
  protected readonly coMonto = signal('');
  protected readonly coDesde = signal('');
  protected readonly coRespaldo = signal('');
  protected readonly erroresPlus = signal<Record<string, string>>({});
  protected readonly errorPlus = signal('');
  protected readonly cierreId = signal<number | null>(null);
  protected readonly cierreHasta = signal('');
  protected readonly errorCierre = signal('');

  protected readonly fecha = fechaCr;
  protected readonly estado = textoEstado;
  protected readonly clase = claseEstado;

  ngOnInit(): void {
    this.shell.migas.set(['Planillas', 'Personas de planilla']);
    void this.cargar(1);
    const persona = Number(this.ruta.snapshot?.queryParamMap.get('persona'));
    if (persona > 0) void this.abrir(persona); // enlace desde Datos faltantes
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
      this.pedido = id;
      const d = await this.api.persona(id);
      if (this.pedido !== id) return; // llego tarde: se abrio otra persona
      this.detalle.set(d);
      this.esquema.set(d.esquemaSugerido ?? '');
      this.respaldo.set('');
      this.desde.set('');
      this.formPlus.set(false);
      this.cierreId.set(null);
      await this.cargarComponentes(id);
      if (this.pedido !== id) return;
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

  protected err(k: string): string { return this.erroresPlus()[k] ?? ''; }
  protected monto(c: ComponentePlus): string { return c.monto ? '\u20a1' + c.monto : '\u2014'; }

  private async cargarComponentes(id: number): Promise<void> {
    this.errorComponentes.set('');
    try {
      const lista = await this.api.componentes(id);
      if (this.detalle()?.id === id) this.componentes.set(lista); // descarta respuestas de otra persona
    } catch (e) {
      if (this.detalle()?.id !== id) return;
      this.componentes.set([]);
      this.errorComponentes.set(mensajePlanillas(e, 'ver los pluses reconocidos'));
    }
  }

  protected async abrirFormPlus(): Promise<void> {
    this.formPlus.set(true);
    this.cierreId.set(null);
    this.coPlus.set('');
    this.coCantidad.set('');
    this.coMonto.set('');
    this.coDesde.set('');
    this.coRespaldo.set('');
    this.erroresPlus.set({});
    this.errorPlus.set('');
    this.exito.set('');
    try {
      this.pluses.set((await this.api.pluses()).filter((p) => p.activo && p.estadoPago === 'Listo' && p.tipo !== 'Puntos'));
    } catch (e) {
      this.errorPlus.set(mensajePlanillas(e, 'ver los pluses'));
    }
  }

  protected async proponerPlus(): Promise<void> {
    const d = this.detalle();
    if (!d || !this.puedeProponer() || this.enviando()) return;
    const e: Record<string, string> = {};
    if (!this.coPlus()) e['plus'] = 'Elija el plus.';
    const cantidad = this.coCantidad().trim();
    if (!montoValido(cantidad)) e['cantidad'] = 'La cantidad lleva punto decimal y hasta dos decimales.';
    const monto = this.coMonto().trim();
    if (monto && !montoValido(monto)) e['monto'] = 'El monto lleva punto decimal y hasta dos decimales; d\u00e9jelo vac\u00edo si lo calcula la estructura salarial.';
    if (!this.coRespaldo().trim()) e['respaldo'] = 'Indique el respaldo del reconocimiento.';
    if (!this.coDesde()) e['desde'] = 'Indique desde cu\u00e1ndo rige.';
    this.erroresPlus.set(e);
    this.errorPlus.set('');
    if (Object.keys(e).length > 0) return;
    this.enviando.set(true);
    try {
      await this.api.proponerComponente(d.id, { plusId: Number(this.coPlus()), cantidad, monto: monto || null, respaldo: this.coRespaldo().trim(), vigenteDesde: this.coDesde() });
      this.formPlus.set(false);
      this.exito.set('Plus propuesto. Otra persona debe aprobarlo en \u00abPor revisar\u00bb.');
      await Promise.all([this.cargarComponentes(d.id), this.cargar(this.pagina())]);
    } catch (ex) {
      this.errorPlus.set(mensajePlanillas(ex, 'proponer el plus'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirCierre(c: ComponentePlus): void {
    this.cierreId.set(c.id);
    this.cierreHasta.set('');
    this.errorCierre.set('');
    this.formPlus.set(false);
  }

  protected async cerrarPlus(c: ComponentePlus): Promise<void> {
    const d = this.detalle();
    if (!d || this.enviando()) return;
    if (!this.cierreHasta()) { this.errorCierre.set('Indique la fecha de cierre.'); return; }
    this.errorCierre.set('');
    this.enviando.set(true);
    try {
      await this.api.cerrarComponente(c.id, this.cierreHasta());
      this.cierreId.set(null);
      this.exito.set(`Plus ${c.codigoPlus} cerrado.`);
      await this.cargarComponentes(d.id);
    } catch (ex) {
      this.errorCierre.set(mensajePlanillas(ex, 'cerrar el plus'));
    } finally {
      this.enviando.set(false);
    }
  }
}
