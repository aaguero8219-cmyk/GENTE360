import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CatalogosApi, Unidad } from '@core/api/catalogos.api';
import { mensajeAccion } from '@core/api/errores-api';
import {
  AlcanceDelegacion, CadenaResuelta, Delegacion, Hueco, JefaturaUnidad, MotivoDelegacion, NodoArbol, OrganigramaApi, TipoUnidad,
} from '@core/api/organigrama.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { Autorizacion } from '@core/auth/autorizacion';
import { ShellService } from '@shared/layout/shell.service';

type Seccion = 'tipos' | 'unidades' | 'jefaturas' | 'delegaciones' | 'arbol' | 'huecos' | 'cadena';

interface FilaArbol { nodo: NodoArbol; nivel: number }

interface FormTipo { id: number | null; codigo: string; nombre: string; nivelDefault: string; orden: string; activo: boolean }
const TIPO_VACIO: FormTipo = { id: null, codigo: '', nombre: '', nivelDefault: '0', orden: '0', activo: true };

interface FormJefatura { personaId: string; desde: string; hasta: string; observacion: string }
const JEFATURA_VACIA: FormJefatura = { personaId: '', desde: '', hasta: '', observacion: '' };

interface FormDelegacion {
  delegante: string; suplente: string; alcance: AlcanceDelegacion; tipoTramite: string; desde: string; hasta: string;
  motivo: MotivoDelegacion; observacion: string;
}
const DELEGACION_VACIA: FormDelegacion = {
  delegante: '', suplente: '', alcance: 'Todos', tipoTramite: '', desde: '', hasta: '', motivo: 'Vacaciones', observacion: '',
};

interface EdicionUnidad { tipo: string; nivel: string }

/** Administracion del organigrama funcional: tipos de unidad, tipo/nivel de cada unidad, jefaturas con vigencia y delegaciones. */
@Component({
  selector: 'g360-organigrama',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './organigrama.html',
})
export class OrganigramaComponent implements OnInit {
  private readonly api = inject(OrganigramaApi);
  private readonly catalogos = inject(CatalogosApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly auth = inject(Autorizacion);
  private readonly shell = inject(ShellService);

  protected readonly secciones: { id: Seccion; texto: string }[] = [
    { id: 'tipos', texto: 'Tipos de unidad' },
    { id: 'unidades', texto: 'Unidades' },
    { id: 'jefaturas', texto: 'Jefaturas' },
    { id: 'delegaciones', texto: 'Delegaciones' },
    { id: 'arbol', texto: 'Organigrama' },
    { id: 'huecos', texto: 'Huecos' },
    { id: 'cadena', texto: 'Cadena de aprobadores' },
  ];
  protected readonly motivos: MotivoDelegacion[] = ['Vacaciones', 'Incapacidad', 'Permiso', 'Recargo', 'Permanente'];

  protected readonly seccion = signal<Seccion>('tipos');
  protected readonly tipos = signal<TipoUnidad[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly personas = signal<Persona[]>([]);
  protected readonly jefaturas = signal<JefaturaUnidad[]>([]);
  protected readonly delegaciones = signal<Delegacion[]>([]);
  protected readonly tramitesSugeridos = ['vacaciones', 'permisos', 'horas-extra', 'acciones'];
  protected readonly arbol = signal<NodoArbol[]>([]);
  protected readonly huecos = signal<Hueco[]>([]);
  protected readonly cadena = signal<CadenaResuelta | null>(null);
  protected readonly cadenaTramite = signal('vacaciones');
  protected readonly cadenaSolicitante = signal('');
  protected readonly cadenaFecha = signal('');
  protected readonly consultando = signal(false);
  protected readonly unidadElegida = signal('');
  protected readonly ediciones = signal<Record<number, EdicionUnidad>>({});

  protected readonly formTipo = signal<FormTipo | null>(null);
  protected readonly formJefatura = signal<FormJefatura>({ ...JEFATURA_VACIA });
  protected readonly formDelegacion = signal<FormDelegacion | null>(null);

  protected readonly cargando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  private peticion = 0;

  /** Solo oculta controles; la API vuelve a validar el permiso. */
  protected puedeGestionar(): boolean { return this.auth.tienePermiso('organigrama.gestionar'); }

  /** El PUT de unidad cuelga de /catalogos: exige catalogos.editar, no organigrama.gestionar. */
  protected readonly puedeEditarUnidades = computed(() => this.auth.tienePermiso('catalogos.editar'));

  protected readonly unidadesActivas = computed(() => this.unidades().filter((u) => u.activo).sort((a, b) => a.codigo.localeCompare(b.codigo)));
  /** Arbol aplanado en preorden con su nivel de sangria. */
  protected readonly filasArbol = computed(() => {
    const filas: FilaArbol[] = [];
    const rec = (ns: NodoArbol[], nivel: number) => { for (const n of ns) { filas.push({ nodo: n, nivel }); rec(n.hijos ?? [], nivel + 1); } };
    rec(this.arbol(), 0);
    return filas;
  });
  protected readonly huecosSinJefatura = computed(() => this.huecos().filter((h) => h.tipo === 'SinJefatura'));
  protected readonly huecosSinTipo = computed(() => this.huecos().filter((h) => h.tipo === 'SinTipo'));
  protected readonly tiposActivos = computed(() => this.tipos().filter((t) => t.activo));

  ngOnInit(): void {
    this.shell.migas.set(['Administraci\u00f3n', 'Organigrama']);
    void this.cargar();
  }

  protected elegir(s: Seccion): void {
    this.seccion.set(s);
    this.formTipo.set(null);
    this.formDelegacion.set(null);
    this.cadena.set(null);
    this.error.set('');
    this.exito.set('');
    void this.cargar();
  }

  protected nombrePersona(id: number | null): string {
    if (id === null) return '\u2014';
    const p = this.personas().find((x) => x.id === id);
    return p ? [p.nombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(' ') : `Persona #${id}`;
  }

  protected nombreTipo(id: number | null | undefined): string {
    return id == null ? '\u2014' : (this.tipos().find((t) => t.id === id)?.nombre ?? '\u2014');
  }

  private async cargarPersonas(): Promise<void> {
    if (this.personas().length) return;
    this.personas.set((await this.personasApi.listar({ tamano: 100 })).items);
  }

  private async cargar(): Promise<void> {
    const id = ++this.peticion;
    this.cargando.set(true);
    try {
      switch (this.seccion()) {
        case 'tipos': { const r = await this.api.tiposUnidad(); if (id === this.peticion) this.tipos.set(r); break; }
        case 'unidades': {
          const [t, u] = await Promise.all([this.api.tiposUnidad(), this.catalogos.unidades()]);
          if (id === this.peticion) { this.tipos.set(t); this.unidades.set(u); this.ediciones.set({}); }
          break;
        }
        case 'jefaturas': {
          const [u] = await Promise.all([this.catalogos.unidades(), this.cargarPersonas()]);
          if (id === this.peticion) this.unidades.set(u);
          if (this.unidadElegida()) await this.cargarJefaturas(id);
          break;
        }
        case 'arbol': { const r = await this.api.arbol(); if (id === this.peticion) this.arbol.set(r); break; }
        case 'huecos': { const r = await this.api.huecos(); if (id === this.peticion) this.huecos.set(r); break; }
        case 'cadena': {
          const [u] = await Promise.all([this.catalogos.unidades(), this.cargarPersonas()]);
          if (id === this.peticion) this.unidades.set(u);
          break;
        }
        case 'delegaciones': {
          const [d] = await Promise.all([this.api.delegaciones(), this.cargarPersonas()]);
          if (id === this.peticion) this.delegaciones.set(d);
          break;
        }
      }
    } catch (e) {
      if (id === this.peticion) this.error.set(mensajeAccion(e, 'ver el organigrama'));
    } finally {
      if (id === this.peticion) this.cargando.set(false);
    }
  }

  private async cargarJefaturas(id = this.peticion): Promise<void> {
    const r = await this.api.jefaturas(Number(this.unidadElegida()));
    if (id === this.peticion) this.jefaturas.set(r);
  }

  // ---- Visor de cadena ----
  protected async consultarCadena(): Promise<void> {
    const tramite = this.cadenaTramite().trim();
    if (!tramite || !this.cadenaSolicitante()) { this.error.set('Indique el tr\u00e1mite y el solicitante.'); return; }
    this.error.set(''); this.exito.set('');
    this.consultando.set(true);
    try {
      this.cadena.set(await this.api.cadenaAprobadores(tramite, Number(this.cadenaSolicitante()), this.cadenaFecha() || undefined));
    } catch (e) {
      this.cadena.set(null);
      this.error.set(mensajeAccion(e, 'resolver la cadena de aprobadores'));
    } finally {
      this.consultando.set(false);
    }
  }

  protected nombreUnidad(id: number | null): string {
    if (id === null) return '\u2014';
    const u = this.unidades().find((x) => x.id === id);
    return u ? `${u.codigo} \u00b7 ${u.nombre}` : `Unidad #${id}`;
  }

  // ---- Tipos de unidad ----
  protected nuevoTipo(): void {
    if (!this.puedeGestionar()) return;
    this.error.set(''); this.exito.set('');
    this.formTipo.set({ ...TIPO_VACIO });
  }

  protected editarTipo(t: TipoUnidad): void {
    if (!this.puedeGestionar()) return;
    this.error.set(''); this.exito.set('');
    this.formTipo.set({ id: t.id, codigo: t.codigo, nombre: t.nombre, nivelDefault: String(t.nivelDefault), orden: String(t.orden), activo: t.activo });
  }

  protected cambiarTipo<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]): void {
    this.formTipo.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected async guardarTipo(): Promise<void> {
    const f = this.formTipo();
    if (!f || !this.puedeGestionar()) return;
    const codigo = f.codigo.trim();
    const nombre = f.nombre.trim();
    if (!codigo || !nombre) { this.error.set('El c\u00f3digo y el nombre son obligatorios.'); return; }
    this.error.set(''); this.exito.set('');
    this.enviando.set(true);
    try {
      const a = { codigo, nombre, nivelDefault: Number(f.nivelDefault) || 0, orden: Number(f.orden) || 0, activo: f.activo };
      await (f.id === null ? this.api.crearTipo(a) : this.api.actualizarTipo(f.id, a));
      this.formTipo.set(null);
      this.exito.set('Cambios guardados.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'guardar el tipo de unidad'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async desactivarTipo(t: TipoUnidad): Promise<void> {
    if (!this.puedeGestionar() || !confirm(`\u00bfDesactivar \u00ab${t.nombre}\u00bb?`)) return;
    this.error.set(''); this.exito.set('');
    try {
      await this.api.desactivarTipo(t.id);
      this.exito.set('Tipo desactivado.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'desactivar el tipo de unidad'));
    }
  }

  // ---- Tipo y nivel de cada unidad ----
  protected edicion(u: Unidad): EdicionUnidad {
    return this.ediciones()[u.id] ?? { tipo: u.tipoUnidadId == null ? '' : String(u.tipoUnidadId), nivel: String(u.nivelJerarquico ?? 0) };
  }

  protected cambiarUnidad(u: Unidad, campo: keyof EdicionUnidad, valor: string): void {
    this.ediciones.update((m) => ({ ...m, [u.id]: { ...this.edicion(u), [campo]: valor } }));
  }

  protected async guardarUnidad(u: Unidad): Promise<void> {
    if (!this.puedeEditarUnidades()) return;
    const e = this.edicion(u);
    this.error.set(''); this.exito.set('');
    try {
      await this.catalogos.actualizarUnidad(u.id, {
        codigo: u.codigo, nombre: u.nombre, activo: u.activo, padreId: u.padreId,
        tipoUnidadId: e.tipo ? Number(e.tipo) : null, nivelJerarquico: Number(e.nivel) || 0,
      });
      this.exito.set('Unidad actualizada.');
      await this.cargar();
    } catch (err) {
      this.error.set(mensajeAccion(err, 'actualizar la unidad'));
    }
  }

  // ---- Jefaturas ----
  protected async elegirUnidad(valor: string): Promise<void> {
    this.unidadElegida.set(valor);
    this.jefaturas.set([]);
    this.error.set(''); this.exito.set('');
    if (!valor) return;
    try { await this.cargarJefaturas(); } catch (e) { this.error.set(mensajeAccion(e, 'ver las jefaturas')); }
  }

  protected cambiarJefatura<K extends keyof FormJefatura>(campo: K, valor: FormJefatura[K]): void {
    this.formJefatura.update((f) => ({ ...f, [campo]: valor }));
  }

  protected async asignarJefatura(): Promise<void> {
    if (!this.puedeGestionar() || !this.unidadElegida()) return;
    const f = this.formJefatura();
    if (!f.personaId || !f.desde) { this.error.set('Indique la persona y la fecha de inicio.'); return; }
    this.error.set(''); this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.asignarJefatura(Number(this.unidadElegida()), {
        personaId: Number(f.personaId), desde: f.desde, hasta: f.hasta || null, observacion: f.observacion.trim() || null,
      });
      this.formJefatura.set({ ...JEFATURA_VACIA });
      this.exito.set('Jefatura asignada.');
      await this.cargarJefaturas();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'asignar la jefatura'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async cerrarJefatura(j: JefaturaUnidad): Promise<void> {
    if (!this.puedeGestionar() || !confirm('\u00bfCerrar esta jefatura con fecha de hoy?')) return;
    this.error.set(''); this.exito.set('');
    try {
      await this.api.cerrarJefatura(j.id);
      this.exito.set('Jefatura cerrada.');
      await this.cargarJefaturas();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'cerrar la jefatura'));
    }
  }

  // ---- Delegaciones ----
  protected nuevaDelegacion(): void {
    if (!this.puedeGestionar()) return;
    this.error.set(''); this.exito.set('');
    this.formDelegacion.set({ ...DELEGACION_VACIA });
  }

  protected cambiarDelegacion<K extends keyof FormDelegacion>(campo: K, valor: FormDelegacion[K]): void {
    this.formDelegacion.update((f) => (f ? { ...f, [campo]: valor } : f));
  }

  protected async guardarDelegacion(): Promise<void> {
    const f = this.formDelegacion();
    if (!f || !this.puedeGestionar()) return;
    if (!f.delegante || !f.suplente || !f.desde) { this.error.set('Indique delegante, suplente y fecha de inicio.'); return; }
    if (f.alcance === 'PorTramite' && !f.tipoTramite.trim()) { this.error.set('Indique el tr\u00e1mite al que aplica la delegaci\u00f3n.'); return; }
    this.error.set(''); this.exito.set('');
    this.enviando.set(true);
    try {
      await this.api.crearDelegacion({
        delegante: Number(f.delegante), suplente: Number(f.suplente), alcance: f.alcance,
        tipoTramite: f.alcance === 'PorTramite' ? f.tipoTramite.trim() : null,
        desde: f.desde, hasta: f.hasta || null, motivo: f.motivo, observacion: f.observacion.trim() || null,
      });
      this.formDelegacion.set(null);
      this.exito.set('Delegaci\u00f3n registrada.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'registrar la delegaci\u00f3n'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async eliminarDelegacion(d: Delegacion): Promise<void> {
    if (!this.puedeGestionar() || !confirm('\u00bfEliminar esta delegaci\u00f3n?')) return;
    this.error.set(''); this.exito.set('');
    try {
      await this.api.eliminarDelegacion(d.id);
      this.exito.set('Delegaci\u00f3n eliminada.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeAccion(e, 'eliminar la delegaci\u00f3n'));
    }
  }
}
