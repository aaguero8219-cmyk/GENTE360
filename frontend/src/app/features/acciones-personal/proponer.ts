import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { AccionesPersonalApi, AltaAccion, TipoAccionLista } from '@core/api/acciones-personal.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { PlazaFila, PlazasApi } from '@core/api/plazas.api';
import { ShellService } from '@shared/layout/shell.service';

/** Proponer una acci\u00f3n de personal: persona objetivo, tipo y nombramiento destino. La API valida poblaci\u00f3n y cadena. */
@Component({
  selector: 'g360-proponer-accion',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  templateUrl: './proponer.html',
})
export class ProponerAccionComponent implements OnInit {
  private readonly api = inject(AccionesPersonalApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly plazasApi = inject(PlazasApi);
  private readonly shell = inject(ShellService);

  protected readonly tipos = signal<TipoAccionLista[]>([]);
  protected readonly busqueda = signal('');
  protected readonly resultados = signal<Persona[]>([]);
  protected readonly persona = signal<Persona | null>(null);
  protected readonly vacantes = signal<PlazaFila[]>([]);
  protected readonly plazaId = signal('');
  protected readonly tipoId = signal('');
  protected readonly puesto = signal('');
  protected readonly clase = signal('');
  protected readonly especialidad = signal('');
  protected readonly unidad = signal('');
  protected readonly jornada = signal('');
  protected readonly condicion = signal('');
  protected readonly fechaEfectiva = signal('');
  protected readonly vigenciaHasta = signal('');
  protected readonly numero = signal('');
  protected readonly justificacion = signal('');
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly exito = signal('');
  protected readonly enviando = signal(false);

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Acciones de personal', 'Proponer']);
    void this.cargarTipos();
    void this.cargarVacantes();
  }

  private async cargarTipos(): Promise<void> {
    try { this.tipos.set(await this.api.tiposAccionActivos()); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar los tipos de acci\u00f3n')); }
  }

  private async cargarVacantes(): Promise<void> {
    try { this.vacantes.set(await this.plazasApi.vacantes()); }
    catch (e) { this.error.set(mensajeAccion(e, 'consultar las plazas vacantes')); }
  }

  /** Al elegir la plaza destino se prellenan clase, jornada y unidad (la API exige que calcen). */
  protected elegirPlaza(id: string): void {
    this.plazaId.set(id);
    const p = this.vacantes().find(v => String(v.id) === id);
    if (!p) return;
    this.clase.set(p.clase);
    this.jornada.set(p.jornada);
    this.unidad.set(p.unidadId == null ? '' : String(p.unidadId));
  }

  protected async buscar(): Promise<void> {
    this.error.set('');
    try {
      const r = await this.personasApi.listar({ q: this.busqueda().trim(), estado: 'Activo', pagina: 1, tamano: 10 });
      this.resultados.set(r.items);
    } catch (e) { this.error.set(mensajeAccion(e, 'consultar personas')); }
  }

  protected elegir(p: Persona): void { this.persona.set(p); this.resultados.set([]); }

  protected async proponer(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    this.exito.set('');
    const falta: string[] = [];
    const p = this.persona();
    if (!p) falta.push('Seleccione la persona.');
    if (!this.tipoId()) falta.push('Seleccione el tipo de acci\u00f3n.');
    if (!this.puesto().trim()) falta.push('El puesto es obligatorio.');
    if (!this.clase().trim()) falta.push('La clase es obligatoria.');
    if (!this.jornada().trim()) falta.push('La jornada es obligatoria.');
    if (!this.condicion()) falta.push('La condici\u00f3n es obligatoria.');
    if (!this.fechaEfectiva()) falta.push('La fecha efectiva es obligatoria.');
    const clase = this.tipos().find(t => String(t.id) === this.tipoId())?.clase;
    if (clase === 'Prorroga' && !this.vigenciaHasta()) falta.push('La vigencia hasta (destino) es obligatoria en una pr\u00f3rroga.');
    if (this.vigenciaHasta() && this.fechaEfectiva() && this.vigenciaHasta() <= this.fechaEfectiva())
      falta.push('La vigencia hasta debe ser posterior a la fecha efectiva.');
    const u = this.unidad().trim();
    if (u && (!Number.isInteger(Number(u)) || Number(u) <= 0)) falta.push('La unidad debe ser un n\u00famero entero positivo.');
    this.faltantes.set(falta);
    if (falta.length || !p) return;

    const dto: AltaAccion = {
      personaId: p.id, tipoAccionPersonalId: Number(this.tipoId()), puesto: this.puesto().trim(),
      clase: this.clase().trim(), jornada: this.jornada().trim(), condicion: this.condicion(), fechaEfectiva: this.fechaEfectiva(),
    };
    if (this.plazaId()) dto.plazaIdDestino = Number(this.plazaId());
    if (this.especialidad().trim()) dto.especialidad = this.especialidad().trim();
    if (u) dto.unidadId = Number(u);
    if (this.vigenciaHasta()) dto.vigenciaHastaDestino = this.vigenciaHasta();
    if (this.numero().trim()) dto.numeroAccionPersonal = this.numero().trim();
    if (this.justificacion().trim()) dto.justificacion = this.justificacion().trim();
    this.enviando.set(true);
    try {
      await this.api.proponer(dto);
      this.exito.set('Acci\u00f3n propuesta. Qued\u00f3 en aprobaci\u00f3n; puede darle seguimiento en la pantalla de seguimiento.');
      this.persona.set(null);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'proponer acciones de personal'));
    } finally {
      this.enviando.set(false);
    }
  }
}
