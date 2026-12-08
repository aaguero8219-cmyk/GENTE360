import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { mensajeAccion } from '@core/api/errores-api';
import { DetalleHE, HorasExtraApi } from '@core/api/horas-extra.api';
import { Persona, PersonasApi } from '@core/api/personas.api';
import { ShellService } from '@shared/layout/shell.service';
import { LineaForm, estimar, etiquetaTipo, horasValidas, totalHoras } from './estimacion';

/** Solicitar horas extra para un funcionario de su población. La API valida población, calcula tipo, costo y tope. */
@Component({
  selector: 'g360-solicitar-horas-extra',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, DecimalPipe],
  templateUrl: './solicitar.html',
})
export class SolicitarHorasExtraComponent implements OnInit {
  private readonly api = inject(HorasExtraApi);
  private readonly personasApi = inject(PersonasApi);
  private readonly shell = inject(ShellService);

  protected readonly busqueda = signal('');
  protected readonly resultados = signal<Persona[]>([]);
  protected readonly persona = signal<Persona | null>(null);
  protected readonly justificacion = signal('');
  protected readonly lineas = signal<LineaForm[]>([{ fecha: '', horas: '' }]);
  protected readonly faltantes = signal<string[]>([]);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  /** Resultado definitivo calculado por el backend al crear. */
  protected readonly creada = signal<DetalleHE | null>(null);

  /** Estimación en vivo (solo horas y tipo probable; el costo y el tope los confirma el backend). */
  protected readonly estimadas = computed(() => estimar(this.lineas()));
  protected readonly total = computed(() => totalHoras(this.lineas()));
  protected readonly etiqueta = etiquetaTipo;

  ngOnInit(): void {
    this.shell.migas.set(['Gesti\u00f3n Humana', 'Horas extra', 'Solicitar']);
  }

  protected async buscar(): Promise<void> {
    this.error.set('');
    try {
      const r = await this.personasApi.listar({ q: this.busqueda().trim(), estado: 'Activo', pagina: 1, tamano: 10 });
      this.resultados.set(r.items);
    } catch (e) { this.error.set(mensajeAccion(e, 'consultar personas')); }
  }

  protected elegir(p: Persona): void { this.persona.set(p); this.resultados.set([]); }

  protected agregarLinea(): void { this.lineas.update(l => [...l, { fecha: '', horas: '' }]); }
  protected quitarLinea(i: number): void { this.lineas.update(l => (l.length > 1 ? l.filter((_, k) => k !== i) : l)); }
  protected cambiarLinea(i: number, campo: keyof LineaForm, valor: string): void {
    this.lineas.update(l => l.map((x, k) => (k === i ? { ...x, [campo]: valor } : x)));
  }

  protected nueva(): void {
    this.creada.set(null);
    this.persona.set(null);
    this.justificacion.set('');
    this.lineas.set([{ fecha: '', horas: '' }]);
    this.faltantes.set([]);
  }

  protected async solicitar(): Promise<void> {
    if (this.enviando()) return;
    this.error.set('');
    const falta: string[] = [];
    const p = this.persona();
    if (!p) falta.push('Seleccione el funcionario.');
    const just = this.justificacion().trim();
    if (!just) falta.push('La justificaci\u00f3n es obligatoria.');
    else if (just.length > 1000) falta.push('La justificaci\u00f3n admite 1000 caracteres como m\u00e1ximo.');
    const ls = this.lineas();
    if (ls.some(l => !l.fecha)) falta.push('Cada l\u00ednea necesita una fecha.');
    if (ls.some(l => horasValidas(l.horas) === null)) falta.push('Las horas de cada l\u00ednea deben ser mayores que 0, hasta 24 y con m\u00e1ximo 2 decimales.');
    const fechas = ls.map(l => l.fecha).filter(Boolean);
    if (new Set(fechas).size !== fechas.length) falta.push('No puede repetirse una fecha en las l\u00edneas.');
    this.faltantes.set(falta);
    if (falta.length || !p) return;

    this.enviando.set(true);
    try {
      const det = await this.api.solicitar({
        personaId: p.id, justificacion: just,
        lineas: ls.map(l => ({ fecha: l.fecha, horas: horasValidas(l.horas)! })),
      });
      this.creada.set(det);
    } catch (e) {
      this.error.set(mensajeAccion(e, 'solicitar horas extra'));
    } finally {
      this.enviando.set(false);
    }
  }
}
